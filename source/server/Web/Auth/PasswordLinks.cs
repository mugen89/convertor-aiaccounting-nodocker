using System;
using Microsoft.AspNetCore.Http;

namespace SchetiSalesConvertor.Web.Auth
{
    // One-time links to set a password — /reset-password?token=…
    //
    //   reset  — the admin's „Връзка за нова парола“ (72 h) or „Забравена
    //            парола?“ by e-mail (2 h, only with a mail server);
    //   invite — the same for an account that has no password yet (an account
    //            the admin imported from the desktop key generator) (7 days).
    //
    // Like the sessions and the sign-in links, only the token's SHA-256 is
    // stored. A user has one live link at a time: a new one replaces the old.
    // Using it sets the password, ends every other session of the account and
    // signs this browser in.
    public static class PasswordLinks
    {
        public const string Reset = "reset";
        public const string Invite = "invite";

        public static readonly TimeSpan AdminLifetime = TimeSpan.FromHours(72);
        public static readonly TimeSpan SelfLifetime = TimeSpan.FromHours(2);
        public static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(7);

        public static (string token, DateTime expiresUtc) Create(long userId, string purpose, TimeSpan lifetime, string createdBy)
        {
            string token = Secrets.Token();
            var expires = DateTime.UtcNow + lifetime;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "DELETE FROM password_links WHERE expires_at < now() - interval '7 days';" +
                    "DELETE FROM password_links WHERE user_id = @u AND used_at IS NULL;" +
                    "INSERT INTO password_links (token_hash, user_id, purpose, expires_at, created_by) VALUES (@h, @u, @p, @x, @b);";
                cmd.Parameters.AddWithValue("@h", Secrets.Sha256(token));
                cmd.Parameters.AddWithValue("@u", userId);
                cmd.Parameters.AddWithValue("@p", purpose == Invite ? Invite : Reset);
                cmd.Parameters.AddWithValue("@x", expires);
                cmd.Parameters.AddWithValue("@b", createdBy ?? "");
                cmd.ExecuteNonQuery();
            }
            return (token, expires);
        }

        // Looks without using it up: the page asks first, then shows the form.
        public static (long userId, string purpose)? Peek(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT user_id, purpose FROM password_links WHERE token_hash = @h AND used_at IS NULL AND expires_at > now();";
                cmd.Parameters.AddWithValue("@h", Secrets.Sha256(token));
                using (var r = cmd.ExecuteReader())
                    return r.Read() ? (r.GetInt64(0), r.GetString(1)) : ((long, string)?)null;
            }
        }

        // Single use: the first successful use consumes the link.
        public static (long userId, string purpose)? Use(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE password_links SET used_at = now() " +
                                  "WHERE token_hash = @h AND used_at IS NULL AND expires_at > now() RETURNING user_id, purpose;";
                cmd.Parameters.AddWithValue("@h", Secrets.Sha256(token));
                using (var r = cmd.ExecuteReader())
                    return r.Read() ? (r.GetInt64(0), r.GetString(1)) : ((long, string)?)null;
            }
        }

        public static string Url(HttpContext ctx, string token)
        {
            return IntegrationEndpoints.PublicBase(ctx) + "/reset-password?token=" + Uri.EscapeDataString(token);
        }

        // The e-mail text (also what the admin's „Изпрати по имейл“ sends).
        public static string EmailBody(UserRecord u, string url, string purpose, DateTime expiresUtc)
        {
            string until = expiresUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            string hello = "Здравейте" + (u.FirstName.Length > 0 ? ", " + u.FirstName : "") + ",\n\n";
            if (purpose == Invite)
                return hello +
                       "За Вас е създаден акаунт в Scheti — конверторите за импорт в Счетоводство Плюс и Microinvest.\n" +
                       "Потребителско име: " + u.Username + "\n\n" +
                       "Задайте парола от тази връзка (валидна до " + until + "):\n" + url + "\n\n" +
                       "След това влизате с потребителското име (или имейла) и паролата.\n\nScheti";
            return hello +
                   "Получихме заявка за нова парола за акаунта „" + u.Username + "“ в Scheti.\n\n" +
                   "Задайте нова парола от тази връзка (валидна до " + until + ", еднократна):\n" + url + "\n\n" +
                   "Ако не сте поискали нова парола, не правете нищо — сегашната остава.\n\nScheti";
        }
    }
}
