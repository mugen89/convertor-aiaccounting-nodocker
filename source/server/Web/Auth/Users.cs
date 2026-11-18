using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    public sealed class UserRecord
    {
        public long Id;
        public string Username = "";
        public string Email = "";
        public string PasswordHash = "";
        public string Role = Roles.Free;
        public DateTime CreatedAt;          // UTC
        public DateTime TrialStartedAt;     // UTC
        public DateTime? ActiveFrom;        // calendar date, inclusive
        public DateTime? ActiveTo;          // calendar date, inclusive; null = no end
        public bool Disabled;
        public string Source = "web";       // web | admin | ai-accounting | bootstrap
        public string ExternalId;           // the AI Accounting platform's user id
        public string Note = "";
        public DateTime? LastLoginAt;       // UTC
        public DateTime? LastSeenAt;        // UTC
        public string Theme = Themes.Default; // light | dark | contrast-light | contrast-dark

        // optional profile (sign-up form, „Моят акаунт“, the admin)
        public string FirstName = "";
        public string LastName = "";
        public string Phone = "";
        public string Company = "";
        public string Eik = "";

        // „Моите файлове“ limits of this account; null = the admin's general limit, 0 = none
        public int? FilesMaxCount;
        public int? FilesMaxMb;

        public DateTime? ResetRequestedAt;  // UTC — „Забравена парола?“ waiting for the admin
        public DateTime? ReminderSentFor;   // the end date the expiry e-mail went out for

        public bool HasPassword => PasswordHash != null && PasswordHash.StartsWith("pbkdf2", StringComparison.Ordinal);

        public string FullName => (FirstName + " " + LastName).Trim();
    }

    // The optional profile, as the forms send it.
    public sealed class ProfileFields
    {
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public string Phone { get; set; }
        public string Company { get; set; }
        public string Eik { get; set; }
    }

    // core.users, with a short-lived cache: every request resolves its user.
    public static class Users
    {
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
        private static readonly ConcurrentDictionary<long, (UserRecord user, DateTime at)> Cache =
            new ConcurrentDictionary<long, (UserRecord, DateTime)>();

        private const string Columns =
            "id, username, email, password_hash, role, created_at, trial_started_at, active_from, active_to, " +
            "disabled, source, external_id, note, last_login_at, last_seen_at, theme, " +
            "first_name, last_name, phone, company, eik, files_max_count, files_max_mb, reset_requested_at, reminder_sent_for";

        // ===== validation =====

        private static readonly Regex UsernameRx = new Regex(@"^[\p{L}\p{N}._@-]{3,40}$", RegexOptions.CultureInvariant);
        private static readonly Regex EmailRx = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant);

        public static string CleanUsername(string username)
        {
            string u = (username ?? "").Trim();
            if (!UsernameRx.IsMatch(u))
                throw new ApiException("Потребителското име трябва да е от 3 до 40 знака: букви, цифри и . _ @ -", "Потребителско име");
            return u;
        }

        public static string CleanEmail(string email, bool required)
        {
            string e = (email ?? "").Trim();
            if (e.Length == 0)
            {
                if (required) throw new ApiException("Въведете имейл адрес.", "Имейл");
                return "";
            }
            if (e.Length > 120 || !EmailRx.IsMatch(e))
                throw new ApiException("Имейл адресът не е валиден.", "Имейл");
            return e;
        }

        public static void CheckPassword(string password)
        {
            if (password == null || password.Length < 8)
                throw new ApiException("Паролата трябва да е поне 8 знака.", "Парола");
            if (password.Length > 200)
                throw new ApiException("Паролата е твърде дълга.", "Парола");
        }

        // ----- the optional profile -----

        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.CultureInvariant);
        private static readonly Regex PhoneRx = new Regex(@"^[0-9+()\-./ ]{6,30}$", RegexOptions.CultureInvariant);

        private static string CleanText(string value, int max, string field)
        {
            string v = Spaces.Replace((value ?? "").Trim(), " ");
            if (v.Length > max) throw new ApiException("„" + field + "“ е твърде дълго (най-много " + max + " знака).", field);
            return v;
        }

        public static string CleanPhone(string phone)
        {
            string p = Spaces.Replace((phone ?? "").Trim(), " ");
            if (p.Length == 0) return "";
            int digits = 0;
            foreach (char c in p) if (c >= '0' && c <= '9') digits++;
            if (!PhoneRx.IsMatch(p) || digits < 6)
                throw new ApiException("Телефонът не е валиден — цифри, интервали и + ( ) - . /, поне 6 цифри.", "Телефон");
            return p;
        }

        // ЕИК / БУЛСТАТ: 9 or 13 digits; 10 for a person (ЕГН). A typed VAT
        // number (BG + the ЕИК) is accepted and kept as the ЕИК.
        public static string CleanEik(string eik)
        {
            string e = (eik ?? "").Replace(" ", "").Trim();
            if (e.StartsWith("BG", StringComparison.OrdinalIgnoreCase)) e = e.Substring(2);
            if (e.Length == 0) return "";
            foreach (char c in e)
                if (c < '0' || c > '9') throw new ApiException("ЕИК трябва да съдържа само цифри (9, 10 или 13).", "ЕИК");
            if (e.Length != 9 && e.Length != 10 && e.Length != 13)
                throw new ApiException("ЕИК трябва да е от 9, 10 или 13 цифри.", "ЕИК");
            return e;
        }

        public static void ApplyProfile(UserRecord u, ProfileFields p)
        {
            if (p == null) return;
            u.FirstName = CleanText(p.FirstName, 60, "Име");
            u.LastName = CleanText(p.LastName, 60, "Фамилия");
            u.Phone = CleanPhone(p.Phone);
            u.Company = CleanText(p.Company, 120, "Фирма");
            u.Eik = CleanEik(p.Eik);
        }

        // ===== reads =====

        public static UserRecord Get(long id)
        {
            (UserRecord user, DateTime at) hit;
            if (Cache.TryGetValue(id, out hit) && DateTime.UtcNow - hit.at < CacheFor) return hit.user;
            var u = Single("id = @v", id);
            if (u == null) { Cache.TryRemove(id, out _); return null; }
            Cache[id] = (u, DateTime.UtcNow);
            return u;
        }

        public static void Invalidate(long id)
        {
            Cache.TryRemove(id, out _);
        }

        // Sign-in accepts the username or the e-mail address.
        public static UserRecord FindByLogin(string login)
        {
            string l = (login ?? "").Trim();
            if (l.Length == 0) return null;
            return Single("lower(username) = lower(@v)", l) ?? (l.Contains('@') ? Single("lower(email) = lower(@v)", l) : null);
        }

        public static UserRecord FindByUsername(string username) => Single("lower(username) = lower(@v)", (username ?? "").Trim());
        public static UserRecord FindByEmail(string email) => string.IsNullOrWhiteSpace(email) ? null : Single("lower(email) = lower(@v)", email.Trim());
        public static UserRecord FindByExternal(string externalId) => Single("external_id = @v", externalId ?? "");

        public static List<UserRecord> List()
        {
            var list = new List<UserRecord>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + Columns + " FROM users ORDER BY lower(username);";
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(Read(r));
            }
            return list;
        }

        public static int Count()
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM users;";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        public static int CountActiveAdmins()
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM users WHERE role = 'admin' AND NOT disabled;";
                return Convert.ToInt32(cmd.ExecuteScalar());
            }
        }

        private static UserRecord Single(string where, object value)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + Columns + " FROM users WHERE " + where + " LIMIT 1;";
                cmd.Parameters.AddWithValue("@v", value);
                using (var r = cmd.ExecuteReader())
                    return r.Read() ? Read(r) : null;
            }
        }

        private static UserRecord Read(NpgsqlDataReader r)
        {
            return new UserRecord
            {
                Id = r.GetInt64(0),
                Username = r.GetString(1),
                Email = r.GetString(2),
                PasswordHash = r.GetString(3),
                Role = r.GetString(4),
                CreatedAt = CoreDb.Utc(r, 5) ?? DateTime.UtcNow,
                TrialStartedAt = CoreDb.Utc(r, 6) ?? DateTime.UtcNow,
                ActiveFrom = CoreDb.Date(r, 7),
                ActiveTo = CoreDb.Date(r, 8),
                Disabled = r.GetBoolean(9),
                Source = r.GetString(10),
                ExternalId = CoreDb.Text(r, 11),
                Note = r.GetString(12),
                LastLoginAt = CoreDb.Utc(r, 13),
                LastSeenAt = CoreDb.Utc(r, 14),
                Theme = Themes.Clean(r.GetString(15)),
                FirstName = r.GetString(16),
                LastName = r.GetString(17),
                Phone = r.GetString(18),
                Company = r.GetString(19),
                Eik = r.GetString(20),
                FilesMaxCount = r.IsDBNull(21) ? (int?)null : r.GetInt32(21),
                FilesMaxMb = r.IsDBNull(22) ? (int?)null : r.GetInt32(22),
                ResetRequestedAt = CoreDb.Utc(r, 23),
                ReminderSentFor = CoreDb.Date(r, 24),
            };
        }

        // ===== writes =====

        public static UserRecord Create(UserRecord u)
        {
            EnsureUnique(u, 0);
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "INSERT INTO users (username, email, password_hash, role, trial_started_at, active_from, active_to, " +
                    "disabled, source, external_id, note, first_name, last_name, phone, company, eik, files_max_count, files_max_mb) VALUES " +
                    "(@u, @e, @p, @r, now(), @af, @at, @d, @s, @x, @n, @fn, @ln, @ph, @co, @eik, @fc, @fm) RETURNING id;";
                Bind(cmd, u);
                cmd.Parameters.AddWithValue("@p", u.PasswordHash ?? Secrets.UnusablePassword());
                u.Id = Convert.ToInt64(cmd.ExecuteScalar());
            }
            return Get(u.Id);
        }

        public static void Update(UserRecord u)
        {
            EnsureUnique(u, u.Id);
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "UPDATE users SET username = @u, email = @e, role = @r, active_from = @af, active_to = @at, " +
                    "disabled = @d, source = @s, external_id = @x, note = @n, first_name = @fn, last_name = @ln, " +
                    "phone = @ph, company = @co, eik = @eik, files_max_count = @fc, files_max_mb = @fm WHERE id = @id;";
                Bind(cmd, u);
                cmd.Parameters.AddWithValue("@id", u.Id);
                cmd.ExecuteNonQuery();
            }
            Invalidate(u.Id);
        }

        public static void SetPassword(long id, string password)
        {
            Exec("UPDATE users SET password_hash = @v WHERE id = @id;", id, Secrets.HashPassword(password));
        }

        public static void MarkTermsAccepted(long id)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE users SET terms_accepted_at = now() WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        public static void SetTheme(long id, string theme)
        {
            Exec("UPDATE users SET theme = @v WHERE id = @id;", id, Themes.Clean(theme));
        }

        public static void RestartTrial(long id)
        {
            Exec("UPDATE users SET trial_started_at = now() WHERE id = @id;", id);
        }

        // „Моят акаунт“ → Профил: the account's own optional details.
        public static void SetProfile(UserRecord u)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE users SET first_name = @fn, last_name = @ln, phone = @ph, company = @co, eik = @eik WHERE id = @id;";
                BindProfile(cmd, u);
                cmd.Parameters.AddWithValue("@id", u.Id);
                cmd.ExecuteNonQuery();
            }
            Invalidate(u.Id);
        }

        public static void MarkResetRequested(long id)
        {
            Exec("UPDATE users SET reset_requested_at = now() WHERE id = @id;", id);
        }

        public static void ClearResetRequested(long id)
        {
            Exec("UPDATE users SET reset_requested_at = NULL WHERE id = @id AND reset_requested_at IS NOT NULL;", id);
        }

        public static void MarkReminderSent(long id, DateTime endDate)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE users SET reminder_sent_for = @d WHERE id = @id;";
                cmd.Parameters.Add(new NpgsqlParameter("@d", NpgsqlDbType.Date) { Value = endDate.Date });
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
            Invalidate(id);
        }

        public static void MarkLogin(long id)
        {
            Exec("UPDATE users SET last_login_at = now(), last_seen_at = now() WHERE id = @id;", id);
        }

        public static void MarkSeen(long id)
        {
            Exec("UPDATE users SET last_seen_at = now() WHERE id = @id;", id);
        }

        // Removes the account AND its data schema — every client, setting and
        // saved state of that user. The activity log keeps the name.
        public static void Delete(long id)
        {
            string schema = TenantScope.SchemaFor(id);
            using (var conn = CoreDb.Open())
            using (var tx = conn.BeginTransaction())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    // a desktop key that became this account is forgotten too, so
                    // the next keys.db import offers it again
                    cmd.CommandText = "DROP SCHEMA IF EXISTS " + schema + " CASCADE; DELETE FROM desktop_keys WHERE user_id = @id; " +
                                      "DELETE FROM users WHERE id = @id;";
                    cmd.Parameters.AddWithValue("@id", id);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            DB.Db.ForgetSchema(schema);
            Tenants.Forget(id);
            Workspaces.DropUser(id);
            Invalidate(id);
        }

        private static void Exec(string sql, long id, string value = null)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("@id", id);
                if (value != null) cmd.Parameters.AddWithValue("@v", value);
                cmd.ExecuteNonQuery();
            }
            Invalidate(id);
        }

        private static void Bind(NpgsqlCommand cmd, UserRecord u)
        {
            cmd.Parameters.AddWithValue("@u", u.Username ?? "");
            cmd.Parameters.AddWithValue("@e", u.Email ?? "");
            cmd.Parameters.AddWithValue("@r", u.Role ?? Roles.Free);
            cmd.Parameters.Add(new NpgsqlParameter("@af", NpgsqlDbType.Date) { Value = (object)u.ActiveFrom?.Date ?? DBNull.Value });
            cmd.Parameters.Add(new NpgsqlParameter("@at", NpgsqlDbType.Date) { Value = (object)u.ActiveTo?.Date ?? DBNull.Value });
            cmd.Parameters.AddWithValue("@d", u.Disabled);
            cmd.Parameters.AddWithValue("@s", u.Source ?? "web");
            cmd.Parameters.Add(new NpgsqlParameter("@x", NpgsqlDbType.Text) { Value = (object)u.ExternalId ?? DBNull.Value });
            cmd.Parameters.AddWithValue("@n", u.Note ?? "");
            BindProfile(cmd, u);
            cmd.Parameters.Add(new NpgsqlParameter("@fc", NpgsqlDbType.Integer) { Value = (object)u.FilesMaxCount ?? DBNull.Value });
            cmd.Parameters.Add(new NpgsqlParameter("@fm", NpgsqlDbType.Integer) { Value = (object)u.FilesMaxMb ?? DBNull.Value });
        }

        private static void BindProfile(NpgsqlCommand cmd, UserRecord u)
        {
            cmd.Parameters.AddWithValue("@fn", u.FirstName ?? "");
            cmd.Parameters.AddWithValue("@ln", u.LastName ?? "");
            cmd.Parameters.AddWithValue("@ph", u.Phone ?? "");
            cmd.Parameters.AddWithValue("@co", u.Company ?? "");
            cmd.Parameters.AddWithValue("@eik", u.Eik ?? "");
        }

        private static void EnsureUnique(UserRecord u, long selfId)
        {
            var byName = FindByUsername(u.Username);
            if (byName != null && byName.Id != selfId)
                throw new ApiException("Потребителското име „" + u.Username + "“ е заето.", "Потребителско име", 409);
            var byMail = FindByEmail(u.Email);
            if (byMail != null && byMail.Id != selfId)
                throw new ApiException("Имейлът „" + u.Email + "“ вече е регистриран.", "Имейл", 409);
        }
    }
}
