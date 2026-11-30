using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    // Signed-in browsers. The cookie carries a random token; core.sessions keeps
    // only its hash. A session lives 14 days and is extended while it is used;
    // blocking or deleting the account, a password reset by the admin and
    // "Прекрати сесиите" end it at once.
    public static class AuthSessions
    {
        public const string CookieName = "scheti_session";
        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);
        private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(5);

        private sealed class Cached
        {
            public long Id;
            public long UserId;
            public DateTime ExpiresUtc;
            public DateTime TouchedUtc;
        }

        private static readonly ConcurrentDictionary<string, Cached> ByHash = new ConcurrentDictionary<string, Cached>(StringComparer.Ordinal);

        public const string UserItem = "scheti.user";

        public static UserRecord CurrentUser(this HttpContext ctx) => ctx.Items[UserItem] as UserRecord;

        // The client's address. Behind a proxy (SCHETI_PROXY, Program.cs) the
        // forwarded-headers middleware has already put the real client here;
        // without one, X-Forwarded-For is NOT believed — anyone could send it
        // and dodge the throttles (before 2026-11-18 it was, unconditionally).
        public static string ClientIp(HttpContext ctx)
        {
            var a = ctx.Connection.RemoteIpAddress;
            if (a == null) return "";
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            return a.ToString();
        }

        public static void Start(HttpContext ctx, UserRecord user, string via)
        {
            string token = Secrets.Token();
            string hash = Secrets.Sha256(token);
            var expires = DateTime.UtcNow + Lifetime;
            string ua = ctx.Request.Headers["User-Agent"].FirstOrDefault() ?? "";
            if (ua.Length > 300) ua = ua.Substring(0, 300);

            long id;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO sessions (token_hash, user_id, expires_at, ip, user_agent, via) " +
                                  "VALUES (@h, @u, @x, @ip, @ua, @via) RETURNING id;";
                cmd.Parameters.AddWithValue("@h", hash);
                cmd.Parameters.AddWithValue("@u", user.Id);
                cmd.Parameters.AddWithValue("@x", expires);
                cmd.Parameters.AddWithValue("@ip", ClientIp(ctx));
                cmd.Parameters.AddWithValue("@ua", ua);
                cmd.Parameters.AddWithValue("@via", via ?? "password");
                id = Convert.ToInt64(cmd.ExecuteScalar());
            }
            ByHash[hash] = new Cached { Id = id, UserId = user.Id, ExpiresUtc = expires, TouchedUtc = DateTime.UtcNow };
            Users.MarkLogin(user.Id);

            ctx.Response.Cookies.Append(CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = ctx.Request.IsHttps,
                Path = CookiePath(ctx),
                Expires = expires,
                IsEssential = true,
            });
        }

        // The signed-in user of this request, or null. Blocked accounts and
        // revoked or expired sessions resolve to null.
        public static UserRecord Resolve(HttpContext ctx)
        {
            string token = ctx.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
            string hash = Secrets.Sha256(token);

            Cached s;
            if (!ByHash.TryGetValue(hash, out s))
            {
                s = Load(hash);
                if (s == null) return null;
                ByHash[hash] = s;
            }

            var now = DateTime.UtcNow;
            if (s.ExpiresUtc <= now)
            {
                ByHash.TryRemove(hash, out _);
                return null;
            }

            var user = Users.Get(s.UserId);
            if (user == null || user.Disabled) return null;

            if (now - s.TouchedUtc > TouchEvery)
            {
                s.TouchedUtc = now;
                s.ExpiresUtc = now + Lifetime;
                using (var conn = CoreDb.Open())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "UPDATE sessions SET last_seen_at = now(), expires_at = @x WHERE id = @id;" +
                                      "UPDATE users SET last_seen_at = now() WHERE id = @u;";
                    cmd.Parameters.AddWithValue("@x", s.ExpiresUtc);
                    cmd.Parameters.AddWithValue("@id", s.Id);
                    cmd.Parameters.AddWithValue("@u", s.UserId);
                    cmd.ExecuteNonQuery();
                }
                Users.Invalidate(s.UserId);
            }
            return user;
        }

        private static Cached Load(string hash)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id, user_id, expires_at, last_seen_at FROM sessions " +
                                  "WHERE token_hash = @h AND revoked_at IS NULL AND expires_at > now();";
                cmd.Parameters.AddWithValue("@h", hash);
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) return null;
                    return new Cached
                    {
                        Id = r.GetInt64(0),
                        UserId = r.GetInt64(1),
                        ExpiresUtc = CoreDb.Utc(r, 2) ?? DateTime.UtcNow,
                        TouchedUtc = CoreDb.Utc(r, 3) ?? DateTime.UtcNow,
                    };
                }
            }
        }

        public static void End(HttpContext ctx)
        {
            string token = ctx.Request.Cookies[CookieName];
            if (!string.IsNullOrEmpty(token))
            {
                string hash = Secrets.Sha256(token);
                ByHash.TryRemove(hash, out _);
                using (var conn = CoreDb.Open())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "UPDATE sessions SET revoked_at = now() WHERE token_hash = @h AND revoked_at IS NULL;";
                    cmd.Parameters.AddWithValue("@h", hash);
                    cmd.ExecuteNonQuery();
                }
            }
            ctx.Response.Cookies.Delete(CookieName, new CookieOptions { Path = CookiePath(ctx) });
        }

        public static int RevokeAll(long userId, long? exceptSessionOfThisRequestUser = null)
        {
            int n;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sessions SET revoked_at = now() WHERE user_id = @u AND revoked_at IS NULL;";
                cmd.Parameters.AddWithValue("@u", userId);
                n = cmd.ExecuteNonQuery();
            }
            foreach (var kv in ByHash.ToArray())
                if (kv.Value.UserId == userId) ByHash.TryRemove(kv.Key, out _);
            return n;
        }

        public static void Revoke(long sessionId)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sessions SET revoked_at = now() WHERE id = @id AND revoked_at IS NULL;";
                cmd.Parameters.AddWithValue("@id", sessionId);
                cmd.ExecuteNonQuery();
            }
            foreach (var kv in ByHash.ToArray())
                if (kv.Value.Id == sessionId) ByHash.TryRemove(kv.Key, out _);
        }

        public sealed class SessionRow
        {
            public long Id;
            public long UserId;
            public string Username;
            public string Role;
            public DateTime CreatedAt;
            public DateTime LastSeenAt;
            public DateTime ExpiresAt;
            public string Ip;
            public string UserAgent;
            public string Via;
        }

        public static List<SessionRow> Active()
        {
            var list = new List<SessionRow>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    "SELECT s.id, s.user_id, u.username, u.role, s.created_at, s.last_seen_at, s.expires_at, s.ip, s.user_agent, s.via " +
                    "FROM sessions s JOIN users u ON u.id = s.user_id " +
                    "WHERE s.revoked_at IS NULL AND s.expires_at > now() ORDER BY s.last_seen_at DESC;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new SessionRow
                        {
                            Id = r.GetInt64(0),
                            UserId = r.GetInt64(1),
                            Username = r.GetString(2),
                            Role = r.GetString(3),
                            CreatedAt = CoreDb.Utc(r, 4).Value,
                            LastSeenAt = CoreDb.Utc(r, 5).Value,
                            ExpiresAt = CoreDb.Utc(r, 6).Value,
                            Ip = r.GetString(7),
                            UserAgent = r.GetString(8),
                            Via = r.GetString(9),
                        });
            }
            return list;
        }

        // ===== one-time sign-in links (AI Accounting platform) =====

        public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(10);

        public static string CreateLink(long userId, string target)
        {
            string token = Secrets.Token();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM login_links WHERE expires_at < now() - interval '1 day';" +
                                  "INSERT INTO login_links (token_hash, user_id, expires_at, target) VALUES (@h, @u, @x, @t);";
                cmd.Parameters.AddWithValue("@h", Secrets.Sha256(token));
                cmd.Parameters.AddWithValue("@u", userId);
                cmd.Parameters.AddWithValue("@x", DateTime.UtcNow + LinkLifetime);
                cmd.Parameters.AddWithValue("@t", SafeTarget(target));
                cmd.ExecuteNonQuery();
            }
            return token;
        }

        // Single use: the first request consumes the link.
        public static (long userId, string target)? UseLink(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE login_links SET used_at = now() " +
                                  "WHERE token_hash = @h AND used_at IS NULL AND expires_at > now() RETURNING user_id, target;";
                cmd.Parameters.AddWithValue("@h", Secrets.Sha256(token));
                using (var r = cmd.ExecuteReader())
                    return r.Read() ? (r.GetInt64(0), r.GetString(1)) : ((long, string)?)null;
            }
        }

        // Only paths inside this app — never an open redirect.
        // Under SCHETI_BASE_PATH the cookies belong to that sub-path only, not to the other apps on the domain.
        public static string CookiePath(HttpContext ctx) => ctx.Request.PathBase.HasValue ? ctx.Request.PathBase.Value : "/";

        public static string SafeTarget(string target)
        {
            string t = (target ?? "").Trim();
            if (t.Length == 0 || !t.StartsWith("/", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal) ||
                t.Contains('\\') || t.StartsWith("/api", StringComparison.OrdinalIgnoreCase))
                return "/";
            return t.Length > 200 ? "/" : t;
        }

        // ===== brute-force brake =====
        //
        // 10 failed sign-ins from one address, or 8 for one account, within 15
        // minutes → that address / account waits until the window clears.

        private static readonly TimeSpan FailWindow = TimeSpan.FromMinutes(15);
        private static readonly Dictionary<string, List<DateTime>> Failures = new Dictionary<string, List<DateTime>>(StringComparer.Ordinal);

        public static bool Throttled(string ip, string login)
        {
            lock (Failures)
                return Recent("ip:" + ip) >= 10 || Recent("user:" + (login ?? "").Trim().ToLowerInvariant()) >= 8;
        }

        public static void Failed(string ip, string login)
        {
            lock (Failures)
            {
                Add("ip:" + ip);
                Add("user:" + (login ?? "").Trim().ToLowerInvariant());
            }
        }

        public static void Succeeded(string login)
        {
            lock (Failures) Failures.Remove("user:" + (login ?? "").Trim().ToLowerInvariant());
        }

        private static int Recent(string key)
        {
            List<DateTime> list;
            if (!Failures.TryGetValue(key, out list)) return 0;
            var cutoff = DateTime.UtcNow - FailWindow;
            list.RemoveAll(t => t < cutoff);
            return list.Count;
        }

        private static void Add(string key)
        {
            List<DateTime> list;
            if (!Failures.TryGetValue(key, out list)) Failures[key] = list = new List<DateTime>();
            list.Add(DateTime.UtcNow);
        }
    }
}
