using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Microsoft.AspNetCore.Http;
using SchetiSalesConvertor.Web.Auth;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // ===== Visitors without an account =====
    //
    // The AI Accounting lanes are open to everybody: the AI Accounting platform
    // links straight to /ai/sales, /ai/purchases … and its users convert
    // without signing in here. Such a visitor is told apart by a random cookie
    // (scheti_guest, HttpOnly), so their browser tabs keep their working sets
    // (Workspaces keyed "g:<id>:…") — and that is all they get:
    //
    //   * no data schema — Db.Open() fails closed without a signed-in user, so
    //     nothing of a visitor's ever reaches the database;
    //   * no „Моите файлове" (the pipeline archives only signed-in users' files);
    //   * a small in-memory bag per visitor (the AI протоколи settings), gone
    //     after GuestIdle without a request or with a restart.
    //
    // The four converters still need an account (ApiPipeline answers 401).
    public static class Guests
    {
        public const string CookieName = "scheti_guest";
        public const string Label = "гост";

        private static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(30);

        // A visitor's workspaces and bag are dropped after this long unused
        // (a signed-in user's survive 36 h — see Workspaces).
        public static readonly TimeSpan GuestIdle = TimeSpan.FromHours(8);

        public const string ItemKey = "scheti.guest";

        // The visitor id of this request: the SHA-256 of the cookie (the raw
        // value is never kept). A browser without the cookie gets one now.
        public static string Ensure(HttpContext ctx)
        {
            if (ctx.Items[ItemKey] is string known) return known;

            string token = ctx.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(token) || token.Length < 20 || token.Length > 200)
            {
                token = Secrets.Token();
                ctx.Response.Cookies.Append(CookieName, token, new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = ctx.Request.IsHttps,
                    Path = AuthSessions.CookiePath(ctx),
                    Expires = DateTime.UtcNow + CookieLifetime,
                    IsEssential = true,
                });
            }
            string id = Secrets.Sha256(token).Substring(0, 32);
            ctx.Items[ItemKey] = id;
            return id;
        }

        // The visitor id of this request as the pipeline resolved it (set only
        // when it was served as a visitor), or null.
        public static string Current(HttpContext ctx) => ctx.Items[ItemKey] as string;

        // The visitor id the browser's cookie names, without making one — for
        // sign-in, which carries the visitor's open tabs over to the account.
        public static string Peek(HttpContext ctx)
        {
            if (ctx.Items[ItemKey] is string known) return known;
            string token = ctx.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(token) || token.Length < 20 || token.Length > 200) return null;
            return Secrets.Sha256(token).Substring(0, 32);
        }

        // "гост 3fa9c1" — how the admin's activity log names a visitor.
        public static string DisplayName(string guestId)
        {
            return string.IsNullOrEmpty(guestId) ? Label : Label + " " + guestId.Substring(0, Math.Min(6, guestId.Length));
        }

        // ===== per-visitor memory =====

        private sealed class Bag
        {
            public DateTime LastSeenUtc = DateTime.UtcNow;
            public readonly Dictionary<string, object> Items = new Dictionary<string, object>(StringComparer.Ordinal);
        }

        private static readonly ConcurrentDictionary<string, Bag> Bags = new ConcurrentDictionary<string, Bag>(StringComparer.Ordinal);
        private const int MaxBags = 2000;

        public static T Get<T>(string guestId, string key) where T : class
        {
            if (string.IsNullOrEmpty(guestId)) return null;
            Bag b;
            if (!Bags.TryGetValue(guestId, out b)) return null;
            b.LastSeenUtc = DateTime.UtcNow;
            object v;
            lock (b) return b.Items.TryGetValue(key, out v) ? v as T : null;
        }

        public static void Set(string guestId, string key, object value)
        {
            if (string.IsNullOrEmpty(guestId)) return;
            if (!Bags.ContainsKey(guestId) && Bags.Count >= MaxBags) Sweep(TimeSpan.Zero, MaxBags / 2);
            var b = Bags.GetOrAdd(guestId, _ => new Bag());
            b.LastSeenUtc = DateTime.UtcNow;
            lock (b)
            {
                if (value == null) b.Items.Remove(key);
                else b.Items[key] = value;
            }
        }

        // Drops bags idle longer than `idle`; with `keep`, also the oldest ones
        // beyond that many (a flood of cookie-less clients must not grow memory).
        public static void Sweep(TimeSpan? idle = null, int keep = int.MaxValue)
        {
            var cutoff = DateTime.UtcNow - (idle ?? GuestIdle);
            foreach (var kv in Bags.ToArray())
                if (kv.Value.LastSeenUtc < cutoff) Bags.TryRemove(kv.Key, out _);
            if (Bags.Count > keep)
                foreach (var kv in Bags.ToArray().OrderBy(x => x.Value.LastSeenUtc).Take(Bags.Count - keep))
                    Bags.TryRemove(kv.Key, out _);
        }

        // ===== limits =====
        //
        // Generous for a person at a keyboard (the fix editors post one request
        // per edit), tight enough that one client cannot occupy the engine —
        // every API request runs under ONE lock (ApiPipeline).
        public static string Refusal(HttpContext ctx, string method, string rest, bool newWorkspace)
        {
            string ip = RateKey(ctx);
            if (!RateLimits.Allow("guest:req:" + ip, 900, TimeSpan.FromMinutes(10)))
                return "Твърде много заявки от този адрес. Изчакайте няколко минути или влезте в акаунта си.";
            if (HttpMethods.IsPost(method) && rest.TrimEnd('/').EndsWith("/file", StringComparison.OrdinalIgnoreCase) &&
                !RateLimits.Allow("guest:file:" + ip, 30, TimeSpan.FromMinutes(10)))
                return "Твърде много качени файлове от този адрес. Изчакайте няколко минути или влезте в акаунта си.";
            if (newWorkspace && !RateLimits.Allow("guest:ws:" + ip, 120, TimeSpan.FromHours(1)))
                return "Твърде много отворени страници от този адрес. Изчакайте малко или влезте в акаунта си.";
            return null;
        }

        // The address limits count against: the client's address as the
        // pipeline sees it — behind a proxy (SCHETI_PROXY) the forwarded one,
        // otherwise the connection's (a forwarded header is not believed then).
        public static string RateKey(HttpContext ctx) => AuthSessions.ClientIp(ctx);
    }

    // Sliding-window counters in memory: Allow() counts the hit and says
    // whether it is within `max` per `window`.
    public static class RateLimits
    {
        private static readonly Dictionary<string, Queue<DateTime>> Hits = new Dictionary<string, Queue<DateTime>>(StringComparer.Ordinal);
        private static readonly TimeSpan Longest = TimeSpan.FromHours(2);

        public static bool Allow(string key, int max, TimeSpan window)
        {
            var now = DateTime.UtcNow;
            lock (Hits)
            {
                Queue<DateTime> q;
                if (!Hits.TryGetValue(key, out q)) Hits[key] = q = new Queue<DateTime>();
                while (q.Count > 0 && now - q.Peek() > window) q.Dequeue();
                if (q.Count >= max) return false;
                q.Enqueue(now);
                if (Hits.Count > 20000) SweepLocked(now);
                return true;
            }
        }

        public static void Sweep()
        {
            lock (Hits) SweepLocked(DateTime.UtcNow);
        }

        private static void SweepLocked(DateTime now)
        {
            foreach (var kv in Hits.ToArray())
            {
                var q = kv.Value;
                while (q.Count > 0 && now - q.Peek() > Longest) q.Dequeue();
                if (q.Count == 0) Hits.Remove(kv.Key);
            }
        }
    }
}
