using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using SchetiSalesConvertor.Web.Account;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    // Администрация → Потребители → „Импорт от генератора на ключове“: brings
    // the customers of the desktop program in from the key generator's own
    // database (PaswordGenerator, keys.db next to its .exe — table IssuedKeys:
    // a free-text label, the from / to dates as Excel serials, the key, when it
    // was issued). keys.db has no e-mails and no usernames, so nothing is
    // created blind: the admin sees every key and decides per key —
    //
    //   new      a new account: username from the label (editable), optional
    //            e-mail, role „Потребител“, the key's window as „Активен от – до“,
    //            no password — the admin gets a one-time link to set one
    //            (purpose "invite", 7 days) to send to the customer;
    //   existing the key's window goes to an account that already exists;
    //   skip     nothing.
    //
    // core.desktop_keys remembers each key brought in, so importing the same
    // (or a newer) keys.db again shows which keys are already in.
    public static class DesktopKeys
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The uploaded keys.db waiting for „Импортирай“, per admin.
        private static readonly ConcurrentDictionary<long, string> Pending = new ConcurrentDictionary<long, string>();

        public sealed class KeyRow
        {
            public long Id;
            public string Label = "";
            public DateTime From;
            public DateTime To;
            public string IssuedAt = "";
            public string Key = "";
        }

        public sealed class ImportItem
        {
            public string Key { get; set; }
            public string Action { get; set; }     // new | existing | skip
            public string Username { get; set; }
            public string Email { get; set; }
            public long? UserId { get; set; }
        }

        public sealed class ImportRequest
        {
            public List<ImportItem> Items { get; set; }
        }

        public static List<KeyRow> Read(string path)
        {
            if (!DesktopImport.LooksLikeSqlite(path))
                throw new ApiException("Файлът не е база данни на генератора на ключове (SQLite). Файлът се казва keys.db и стои до PaswordGenerator.exe.", "keys.db");
            var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            var list = new List<KeyRow>();
            using (var conn = new SqliteConnection(cs.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'IssuedKeys';";
                    if (Convert.ToInt64(cmd.ExecuteScalar()) == 0)
                        throw new ApiException("Във файла няма таблица IssuedKeys — това не е keys.db на генератора на ключове.", "keys.db");
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT Id, Label, StartSerial, EndSerial, KeyText, CreatedAt FROM IssuedKeys ORDER BY Id;";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            long start = r.IsDBNull(2) ? 0 : r.GetInt64(2), end = r.IsDBNull(3) ? 0 : r.GetInt64(3);
                            // the generator's own range (KeyGenLogic.md: 4 hex digits of an OADate serial)
                            if (start <= 0 || end <= 0 || start > 0xFFFF || end > 0xFFFF) continue;
                            string key = r.IsDBNull(4) ? "" : r.GetString(4).Trim().ToUpperInvariant();
                            if (key.Length == 0) continue;
                            list.Add(new KeyRow
                            {
                                Id = r.GetInt64(0),
                                Label = r.IsDBNull(1) ? "" : r.GetString(1).Trim(),
                                From = DateTime.FromOADate(start).Date,
                                To = DateTime.FromOADate(end).Date,
                                Key = key,
                                IssuedAt = r.IsDBNull(5) ? "" : r.GetString(5),
                            });
                        }
                }
            }
            return list;
        }

        private sealed class Known
        {
            public string Key;
            public long? UserId;
            public DateTime ImportedAt;
        }

        private static Dictionary<string, Known> Imported()
        {
            var map = new Dictionary<string, Known>(StringComparer.Ordinal);
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT key_text, user_id, imported_at FROM desktop_keys;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        map[r.GetString(0)] = new Known { Key = r.GetString(0), UserId = r.IsDBNull(1) ? (long?)null : r.GetInt64(1), ImportedAt = CoreDb.Utc(r, 2).Value };
            }
            return map;
        }

        private static readonly Regex NotAllowed = new Regex(@"[^\p{L}\p{N}._@-]+", RegexOptions.CultureInvariant);

        // "Иван Петров ЕООД" → "Иван.Петров.ЕООД"; too short / empty → "klient-<id>"
        public static string SuggestUsername(KeyRow k, HashSet<string> taken)
        {
            string s = NotAllowed.Replace(Regex.Replace(k.Label ?? "", @"\s+", "."), "");
            s = s.Trim('.', '-', '_');
            if (s.Length > 36) s = s.Substring(0, 36).TrimEnd('.', '-', '_');
            if (s.Length < 3) s = "klient-" + k.Id.ToString(Inv);
            string name = s;
            for (int i = 2; taken.Contains(name.ToLowerInvariant()); i++) name = s + "-" + i.ToString(Inv);
            taken.Add(name.ToLowerInvariant());
            return name;
        }

        private static string Masked(string key) => key.Length > 4 ? "…" + key.Substring(key.Length - 4) : key;

        public static void MapDesktopKeys(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/admin/desktop-keys");

            g.MapPost("/inspect", async (HttpContext ctx) =>
            {
                var me = ctx.CurrentUser();
                var form = await ctx.Request.ReadFormAsync();
                var file = form.Files.FirstOrDefault();
                if (file == null) throw new ApiException("Изберете keys.db.", "keys.db");
                var saved = await Uploads.SaveAsync(file);
                var rows = Read(saved.Path);
                if (rows.Count == 0) throw new ApiException("В keys.db няма издадени ключове.", "keys.db");
                Pending[me.Id] = saved.Token;
                return Reply.Ok(Preview(file.FileName, rows));
            });

            g.MapPost("/import", (HttpContext ctx, ImportRequest req) =>
            {
                var me = ctx.CurrentUser();
                string token;
                if (!Pending.TryGetValue(me.Id, out token)) throw new ApiException("Първо изберете keys.db.", "keys.db");
                var file = Uploads.Find(token);
                if (file == null)
                {
                    Pending.TryRemove(me.Id, out _);
                    throw new ApiException("Каченият файл вече не е наличен — изберете го отново.", "keys.db");
                }
                var rows = Read(file.Path).ToDictionary(r => r.Key, StringComparer.Ordinal);
                var result = Import(ctx, me, rows, req?.Items ?? new List<ImportItem>());
                Pending.TryRemove(me.Id, out _);
                Uploads.Discard(file);
                return Reply.Ok(result);
            });
        }

        private static object Preview(string fileName, List<KeyRow> rows)
        {
            var known = Imported();
            var users = Users.List();
            var byId = users.ToDictionary(u => u.Id);
            var taken = new HashSet<string>(users.Select(u => u.Username.ToLowerInvariant()), StringComparer.Ordinal);
            var today = DateTime.Today;

            // per label, the key that reaches furthest — the older ones of the
            // same customer are suggested as „пропусни“
            var newest = rows.Where(r => r.Label.Length > 0)
                             .GroupBy(r => r.Label.ToLowerInvariant())
                             .ToDictionary(gr => gr.Key, gr => gr.OrderByDescending(r => r.To).ThenByDescending(r => r.Id).First().Key);

            var plan = rows.Select(r =>
            {
                Known k;
                known.TryGetValue(r.Key, out k);
                bool older = r.Label.Length > 0 && newest[r.Label.ToLowerInvariant()] != r.Key;
                string state = r.To < today ? "expired" : r.From > today ? "future" : "active";
                var match = r.Label.Length > 0 ? users.FirstOrDefault(u => string.Equals(u.Username, r.Label, StringComparison.OrdinalIgnoreCase)) : null;
                string action = k != null ? "skip" : older || state == "expired" ? "skip" : match != null ? "existing" : "new";
                return (r, k, older, state, match, action);
            }).ToList();
            // the keys proposed as new accounts get their names first (an older,
            // skipped key of the same customer must not take the plain name)
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in plan.OrderBy(p => p.action == "new" ? 0 : 1).ThenBy(p => p.r.Id)) names[p.r.Key] = SuggestUsername(p.r, taken);

            var items = plan.Select(p =>
            {
                var (r, k, older, state, match, action) = p;
                UserRecord linked = k?.UserId != null && byId.ContainsKey(k.UserId.Value) ? byId[k.UserId.Value] : null;
                return new
                {
                    key = r.Key,
                    keyShort = Masked(r.Key),
                    id = r.Id,
                    label = r.Label,
                    activeFrom = Formats.IsoDate(r.From),
                    activeTo = Formats.IsoDate(r.To),
                    issuedAt = r.IssuedAt,
                    state,
                    older,
                    imported = k == null ? null : new
                    {
                        at = k.ImportedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", Inv),
                        userId = linked?.Id,
                        username = linked?.Username,
                    },
                    suggestedUsername = names[r.Key],
                    matchUserId = match?.Id,
                    action,
                };
            }).ToList();

            return new
            {
                fileName,
                total = rows.Count,
                items,
                users = users.Where(u => u.Role != Roles.Admin).Select(u => new
                {
                    id = u.Id,
                    username = u.Username,
                    email = u.Email,
                    roleLabel = Roles.Label(u.Role),
                    activeFrom = Formats.IsoDate(u.ActiveFrom),
                    activeTo = Formats.IsoDate(u.ActiveTo),
                }).ToList(),
            };
        }

        private static object Import(HttpContext ctx, UserRecord admin, Dictionary<string, KeyRow> rows, List<ImportItem> items)
        {
            var errors = new List<string>();
            var plan = new List<(ImportItem item, KeyRow row, string username, string email, UserRecord target)>();
            var batchNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batchMails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var it in items)
            {
                string action = (it?.Action ?? "skip").Trim();
                if (action == "skip") continue;
                KeyRow row;
                if (it?.Key == null || !rows.TryGetValue(it.Key.Trim().ToUpperInvariant(), out row))
                {
                    errors.Add("Ключ " + Masked(it?.Key ?? "") + " не е в каченото keys.db.");
                    continue;
                }
                string who = (row.Label.Length > 0 ? "„" + row.Label + "“ " : "") + Masked(row.Key);
                try
                {
                    if (action == "new")
                    {
                        string name = Users.CleanUsername(it.Username);
                        string mail = Users.CleanEmail(it.Email, false);
                        if (Users.FindByUsername(name) != null || !batchNames.Add(name))
                            throw new ApiException("потребителското име „" + name + "“ е заето");
                        if (mail.Length > 0 && (Users.FindByEmail(mail) != null || !batchMails.Add(mail)))
                            throw new ApiException("имейлът „" + mail + "“ вече е регистриран");
                        plan.Add((it, row, name, mail, null));
                    }
                    else if (action == "existing")
                    {
                        var u = it.UserId.HasValue ? Users.Get(it.UserId.Value) : null;
                        if (u == null) throw new ApiException("изберете съществуващ акаунт");
                        if (u.Role == Roles.Admin) throw new ApiException("администраторът има достъп винаги — изберете друг акаунт");
                        plan.Add((it, row, null, null, u));
                    }
                    else throw new ApiException("непознато действие");
                }
                catch (ApiException ex)
                {
                    errors.Add(who + ": " + ex.Message);
                }
            }
            if (errors.Count > 0)
                throw new ApiException("Нищо не е импортирано — поправете:\n• " + string.Join("\n• ", errors.Take(12)) +
                                       (errors.Count > 12 ? "\n… и още " + (errors.Count - 12) : ""), "Импорт от keys.db");
            if (plan.Count == 0) throw new ApiException("Няма избрани ключове за импорт (всички са „Пропусни“).", "Импорт от keys.db");

            var created = new List<object>();
            var updated = new List<object>();
            string ip = AuthSessions.ClientIp(ctx);
            foreach (var p in plan)
            {
                string note = "Desktop ключ " + Masked(p.row.Key) + (p.row.Label.Length > 0 ? " · " + p.row.Label : "");
                if (p.target == null)
                {
                    var u = Users.Create(new UserRecord
                    {
                        Username = p.username,
                        Email = p.email,
                        Role = Roles.Normal,
                        Source = "desktop",
                        Note = note,
                        ActiveFrom = p.row.From,
                        ActiveTo = p.row.To,
                        PasswordHash = null,     // set through the invitation link
                    });
                    var (token, expires) = PasswordLinks.Create(u.Id, PasswordLinks.Invite, PasswordLinks.InviteLifetime, admin.Username);
                    Remember(p.row, u.Id, admin.Username);
                    Activity.Log(ActivityKinds.Admin, admin, "", "импорт от keys.db — нов потребител",
                                 u.Username + " · " + Window(p.row) + " · " + Masked(p.row.Key), 200, 0, ip);
                    created.Add(new
                    {
                        userId = u.Id,
                        username = u.Username,
                        email = u.Email,
                        label = p.row.Label,
                        activeFrom = Formats.IsoDate(p.row.From),
                        activeTo = Formats.IsoDate(p.row.To),
                        url = PasswordLinks.Url(ctx, token),
                        expiresAt = expires.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", Inv),
                        mailBody = PasswordLinks.EmailBody(u, PasswordLinks.Url(ctx, token), PasswordLinks.Invite, expires),
                    });
                }
                else
                {
                    var u = p.target;
                    string before = Window(u.ActiveFrom, u.ActiveTo);
                    u.ActiveFrom = p.row.From;
                    u.ActiveTo = p.row.To;
                    if (!(u.Note ?? "").Contains(Masked(p.row.Key))) u.Note = ((u.Note ?? "") + (string.IsNullOrWhiteSpace(u.Note) ? "" : " · ") + note).Trim();
                    if (u.Note.Length > 500) u.Note = u.Note.Substring(0, 500);
                    Users.Update(u);
                    Remember(p.row, u.Id, admin.Username);
                    Activity.Log(ActivityKinds.Admin, admin, "", "импорт от keys.db — активация",
                                 u.Username + ": " + before + " → " + Window(p.row) + " · " + Masked(p.row.Key), 200, 0, ip);
                    updated.Add(new
                    {
                        userId = u.Id,
                        username = u.Username,
                        activeFrom = Formats.IsoDate(p.row.From),
                        activeTo = Formats.IsoDate(p.row.To),
                        before,
                    });
                }
            }
            return new { created, updated, skipped = items.Count(i => (i?.Action ?? "skip") == "skip"), users = AdminEndpoints.UserRows() };
        }

        private static void Remember(KeyRow row, long userId, string by)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "INSERT INTO desktop_keys (key_text, label, active_from, active_to, issued_at, imported_by, user_id) " +
                    "VALUES (@k, @l, @f, @t, @i, @b, @u) " +
                    "ON CONFLICT (key_text) DO UPDATE SET user_id = EXCLUDED.user_id, imported_at = now(), imported_by = EXCLUDED.imported_by;";
                cmd.Parameters.AddWithValue("@k", row.Key);
                cmd.Parameters.AddWithValue("@l", row.Label ?? "");
                cmd.Parameters.Add(new Npgsql.NpgsqlParameter("@f", NpgsqlTypes.NpgsqlDbType.Date) { Value = row.From });
                cmd.Parameters.Add(new Npgsql.NpgsqlParameter("@t", NpgsqlTypes.NpgsqlDbType.Date) { Value = row.To });
                cmd.Parameters.AddWithValue("@i", row.IssuedAt ?? "");
                cmd.Parameters.AddWithValue("@b", by ?? "");
                cmd.Parameters.AddWithValue("@u", userId);
                cmd.ExecuteNonQuery();
            }
        }

        private static string Window(KeyRow r) => Window(r.From, r.To);

        private static string Window(DateTime? from, DateTime? to)
        {
            if (!from.HasValue) return "без активация";
            return from.Value.ToString("dd.MM.yyyy", Inv) + " – " + (to.HasValue ? to.Value.ToString("dd.MM.yyyy", Inv) : "безсрочно");
        }
    }
}
