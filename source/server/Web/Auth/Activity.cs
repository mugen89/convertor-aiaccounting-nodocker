using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Npgsql;
using NpgsqlTypes;

namespace SchetiSalesConvertor.Web.Auth
{
    public static class ActivityKinds
    {
        public const string Login = "login";
        public const string LoginFailed = "login_failed";
        public const string Logout = "logout";
        public const string Register = "register";
        public const string LinkLogin = "link_login";
        public const string Open = "open";
        public const string Import = "import";
        public const string Output = "output";
        public const string Settings = "settings";
        public const string Denied = "denied";
        public const string Admin = "admin";
        public const string Api = "api";
        public const string Password = "password";
        public const string Error = "error";
        public const string Feedback = "feedback";

        public static readonly string[] All =
            { Login, LoginFailed, Logout, Register, LinkLogin, Open, Import, Output, Settings, Denied, Admin, Api, Password, Error, Feedback };

        public static string Label(string kind)
        {
            switch (kind)
            {
                case Login: return "Вход";
                case LoginFailed: return "Неуспешен вход";
                case Logout: return "Изход";
                case Register: return "Регистрация";
                case LinkLogin: return "Вход с връзка (AI Accounting)";
                case Open: return "Отворен модул";
                case Import: return "Импорт";
                case Output: return "Генериран файл";
                case Settings: return "Настройки";
                case Denied: return "Отказан достъп";
                case Admin: return "Администрация";
                case Api: return "API (AI Accounting)";
                case Password: return "Смяна на парола";
                case Error: return "Грешка";
                case Feedback: return "Съобщение от сайта";
                default: return kind ?? "";
            }
        }
    }

    public sealed class ActivityRow
    {
        public long Id;
        public DateTime At;          // UTC
        public long? UserId;
        public string Username;
        public string Kind;
        public string Module;
        public string Action;
        public string Detail;
        public int Status;
        public int DurationMs;
        public string Ip;
    }

    // What an endpoint produced, for the activity line of its request: the
    // middleware opens one per request, Reply.Ok fills in the file names it
    // returns. One object per request, mutated in place, so the middleware sees
    // what the endpoint wrote across the await.
    public sealed class ActivityNote
    {
        private static readonly AsyncLocal<ActivityNote> Slot = new AsyncLocal<ActivityNote>();

        public bool WantFiles;
        public readonly List<string> Files = new List<string>();

        // generate / convert / split: the files themselves, for the user's
        // „Моите конвертирания" (Account/ConversionArchive)
        public bool WantContent;
        public readonly List<SchetiSalesConvertor.Web.Account.ConversionArchive.FilePayload> Payloads =
            new List<SchetiSalesConvertor.Web.Account.ConversionArchive.FilePayload>();

        public static ActivityNote Current => Slot.Value;

        public static ActivityNote Begin()
        {
            var n = new ActivityNote();
            Slot.Value = n;
            return n;
        }

        // Finds "fileName" properties in a reply (the FilePayload shape every
        // download uses), a couple of levels deep.
        public static void CollectFiles(object data)
        {
            var note = Slot.Value;
            if (note == null || !note.WantFiles || data == null) return;
            Collect(data, note, 0);
        }

        private static void Collect(object o, ActivityNote note, int depth)
        {
            var into = note.Files;
            if (o == null || depth > 3 || into.Count >= 10) return;
            var t = o.GetType();
            if (o is string || t.IsPrimitive || t.IsEnum || o is decimal || o is DateTime) return;

            // one object's own fileName / mime / base64 (the FilePayload shape)
            string name = null, mime = null, b64 = null;
            var children = new List<object>();
            if (o is IDictionary dict)
            {
                foreach (DictionaryEntry e in dict)
                {
                    string k = e.Key as string;
                    if (k != null && k.Equals("fileName", StringComparison.OrdinalIgnoreCase)) name = e.Value as string;
                    else if (k != null && k.Equals("mime", StringComparison.OrdinalIgnoreCase)) mime = e.Value as string;
                    else if (k != null && k.Equals("base64", StringComparison.OrdinalIgnoreCase)) b64 = e.Value as string;
                    else if (e.Value != null && !(e.Value is string)) children.Add(e.Value);
                }
            }
            else if (o is IEnumerable seq)
            {
                int n = 0;
                foreach (var item in seq)
                {
                    if (++n > 10) break;
                    Collect(item, note, depth + 1);
                }
                return;
            }
            else
            {
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (p.GetIndexParameters().Length > 0) continue;
                    object v;
                    try { v = p.GetValue(o); } catch { continue; }
                    if (v == null) continue;
                    if (p.Name.Equals("fileName", StringComparison.OrdinalIgnoreCase)) name = v as string;
                    else if (p.Name.Equals("mime", StringComparison.OrdinalIgnoreCase)) mime = v as string;
                    else if (p.Name.Equals("base64", StringComparison.OrdinalIgnoreCase)) b64 = v as string;
                    else if (!(v is string) && !p.PropertyType.IsPrimitive && !(v is byte[])) children.Add(v);
                }
            }

            if (!string.IsNullOrEmpty(name))
            {
                into.Add(name);
                if (note.WantContent && !string.IsNullOrEmpty(b64))
                {
                    try
                    {
                        note.Payloads.Add(new SchetiSalesConvertor.Web.Account.ConversionArchive.FilePayload
                        {
                            FileName = name,
                            Mime = mime ?? "",
                            Content = Convert.FromBase64String(b64),
                        });
                    }
                    catch (FormatException) { /* not a file after all */ }
                }
            }
            foreach (var c in children) Collect(c, note, depth + 1);
        }
    }

    public static class Activity
    {
        private const string Zone = "Europe/Sofia";

        public static void Log(string kind, UserRecord user, string module = "", string action = "", string detail = "",
                               int status = 0, int durationMs = 0, string ip = "")
        {
            Log(kind, user?.Id, user?.Username ?? "", module, action, detail, status, durationMs, ip);
        }

        public static void Log(string kind, long? userId, string username, string module, string action, string detail,
                               int status, int durationMs, string ip)
        {
            try
            {
                using (var conn = CoreDb.Open())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "INSERT INTO activity (user_id, username, kind, module, action, detail, status, duration_ms, ip) " +
                                      "VALUES (@u, @n, @k, @m, @a, @d, @s, @t, @ip);";
                    cmd.Parameters.Add(new NpgsqlParameter("@u", NpgsqlDbType.Bigint) { Value = (object)userId ?? DBNull.Value });
                    cmd.Parameters.AddWithValue("@n", Cut(username, 80));
                    cmd.Parameters.AddWithValue("@k", kind ?? "");
                    cmd.Parameters.AddWithValue("@m", Cut(module, 40));
                    cmd.Parameters.AddWithValue("@a", Cut(action, 200));
                    cmd.Parameters.AddWithValue("@d", Cut(detail, 600));
                    cmd.Parameters.AddWithValue("@s", status);
                    cmd.Parameters.AddWithValue("@t", durationMs);
                    cmd.Parameters.AddWithValue("@ip", Cut(ip, 60));
                    cmd.ExecuteNonQuery();
                }
            }
            catch
            {
                // The log must never break the request it describes.
            }
        }

        private static string Cut(string s, int max)
        {
            s = s ?? "";
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        // ===== the admin's log view =====

        public static List<ActivityRow> Query(DateTime fromDate, DateTime toDate, long? userId, string kind, string module,
                                              string search, int limit)
        {
            var sql = new StringBuilder(
                "SELECT id, at, user_id, username, kind, module, action, detail, status, duration_ms, ip FROM activity " +
                "WHERE at >= @from AND at < @to");
            var list = new List<ActivityRow>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.Parameters.AddWithValue("@from", LocalDayStartUtc(fromDate));
                cmd.Parameters.AddWithValue("@to", LocalDayStartUtc(toDate.AddDays(1)));
                if (userId.HasValue) { sql.Append(" AND user_id = @uid"); cmd.Parameters.AddWithValue("@uid", userId.Value); }
                if (!string.IsNullOrWhiteSpace(kind)) { sql.Append(" AND kind = @kind"); cmd.Parameters.AddWithValue("@kind", kind); }
                if (!string.IsNullOrWhiteSpace(module)) { sql.Append(" AND module = @mod"); cmd.Parameters.AddWithValue("@mod", module); }
                if (!string.IsNullOrWhiteSpace(search))
                {
                    sql.Append(" AND (username ILIKE @q OR action ILIKE @q OR detail ILIKE @q OR ip ILIKE @q)");
                    cmd.Parameters.AddWithValue("@q", "%" + search.Trim().Replace("%", "\\%").Replace("_", "\\_") + "%");
                }
                sql.Append(" ORDER BY at DESC, id DESC LIMIT @lim;");
                cmd.Parameters.AddWithValue("@lim", Math.Max(1, Math.Min(limit, 20000)));
                cmd.CommandText = sql.ToString();
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(Read(r));
            }
            return list;
        }

        private static ActivityRow Read(NpgsqlDataReader r)
        {
            return new ActivityRow
            {
                Id = r.GetInt64(0),
                At = CoreDb.Utc(r, 1).Value,
                UserId = r.IsDBNull(2) ? (long?)null : r.GetInt64(2),
                Username = r.GetString(3),
                Kind = r.GetString(4),
                Module = r.GetString(5),
                Action = r.GetString(6),
                Detail = r.GetString(7),
                Status = r.GetInt32(8),
                DurationMs = r.GetInt32(9),
                Ip = r.GetString(10),
            };
        }

        private static DateTime LocalDayStartUtc(DateTime localDate)
        {
            return DateTime.SpecifyKind(localDate.Date, DateTimeKind.Local).ToUniversalTime();
        }

        // ===== dashboard aggregates =====

        // A visitor without an account: no user id, named "гост xxxxxx" by
        // the pipeline (Infrastructure/Guests.DisplayName).
        private const string GuestRows = "user_id IS NULL AND username LIKE 'гост %' AND kind IN ('open','import','output','settings')";

        public sealed class DayCount
        {
            public string Day;   // yyyy-MM-dd (local)
            public int Logins, Imports, Outputs, Denied, Users;
            public int Guests;   // distinct visitors without an account (AI Accounting lanes)
        }

        public sealed class ModuleStat
        {
            public string Module;
            public int Opens, Imports, Outputs, Users, Guests;
            public DateTime? LastAt;
        }

        public sealed class UserStat
        {
            public long UserId;
            public string Username;
            public int Logins, Imports, Outputs, Denied;
            public DateTime? LastAt;
        }

        public static List<DayCount> Daily(int days)
        {
            var map = new Dictionary<string, DayCount>(StringComparer.Ordinal);
            var start = DateTime.Today.AddDays(-(days - 1));
            for (int i = 0; i < days; i++)
            {
                string k = start.AddDays(i).ToString("yyyy-MM-dd");
                map[k] = new DayCount { Day = k };
            }
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT to_char((at AT TIME ZONE '" + Zone + "')::date, 'YYYY-MM-DD') AS d, " +
                    "COUNT(*) FILTER (WHERE kind IN ('login','link_login','register'))," +
                    "COUNT(*) FILTER (WHERE kind = 'import')," +
                    "COUNT(*) FILTER (WHERE kind = 'output')," +
                    "COUNT(*) FILTER (WHERE kind = 'denied')," +
                    "COUNT(DISTINCT user_id), " +
                    "COUNT(DISTINCT username) FILTER (WHERE " + GuestRows + ") " +
                    "FROM activity WHERE at >= @from GROUP BY 1;";
                cmd.Parameters.AddWithValue("@from", LocalDayStartUtc(start));
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        DayCount d;
                        if (!map.TryGetValue(r.GetString(0), out d)) continue;
                        d.Logins = (int)r.GetInt64(1);
                        d.Imports = (int)r.GetInt64(2);
                        d.Outputs = (int)r.GetInt64(3);
                        d.Denied = (int)r.GetInt64(4);
                        d.Users = (int)r.GetInt64(5);
                        d.Guests = (int)r.GetInt64(6);
                    }
            }
            return map.Values.OrderBy(d => d.Day, StringComparer.Ordinal).ToList();
        }

        public static List<ModuleStat> Modules(int days)
        {
            var list = new List<ModuleStat>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT module, COUNT(*) FILTER (WHERE kind = 'open'), COUNT(*) FILTER (WHERE kind = 'import'), " +
                    "COUNT(*) FILTER (WHERE kind = 'output'), COUNT(DISTINCT user_id), MAX(at), " +
                    "COUNT(DISTINCT username) FILTER (WHERE " + GuestRows + ") " +
                    "FROM activity WHERE at >= @from AND module <> '' GROUP BY module ORDER BY module;";
                cmd.Parameters.AddWithValue("@from", LocalDayStartUtc(DateTime.Today.AddDays(-(days - 1))));
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new ModuleStat
                        {
                            Module = r.GetString(0),
                            Opens = (int)r.GetInt64(1),
                            Imports = (int)r.GetInt64(2),
                            Outputs = (int)r.GetInt64(3),
                            Users = (int)r.GetInt64(4),
                            LastAt = CoreDb.Utc(r, 5),
                            Guests = (int)r.GetInt64(6),
                        });
            }
            return list;
        }

        public static Dictionary<long, UserStat> PerUser(int days)
        {
            var map = new Dictionary<long, UserStat>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT user_id, MAX(username), COUNT(*) FILTER (WHERE kind IN ('login','link_login','register')), " +
                    "COUNT(*) FILTER (WHERE kind = 'import'), COUNT(*) FILTER (WHERE kind = 'output'), " +
                    "COUNT(*) FILTER (WHERE kind = 'denied'), MAX(at) " +
                    "FROM activity WHERE at >= @from AND user_id IS NOT NULL GROUP BY user_id;";
                cmd.Parameters.AddWithValue("@from", LocalDayStartUtc(DateTime.Today.AddDays(-(days - 1))));
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var s = new UserStat
                        {
                            UserId = r.GetInt64(0),
                            Username = r.GetString(1),
                            Logins = (int)r.GetInt64(2),
                            Imports = (int)r.GetInt64(3),
                            Outputs = (int)r.GetInt64(4),
                            Denied = (int)r.GetInt64(5),
                            LastAt = CoreDb.Utc(r, 6),
                        };
                        map[s.UserId] = s;
                    }
            }
            return map;
        }
    }
}
