using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Npgsql;
using NpgsqlTypes;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Newsfeed
{
    // „Новини“ — what the admin tells the accounts: new functionality, changes
    // in a conversion, maintenance. Signed-in accounts only (a visitor has
    // nothing to be told about — the AI Accounting lanes need no account).
    //
    //   the user: a bell in the top bar with the number of unread items; the
    //             newest drop down once per sign-in; reading one takes it off
    //             the bell; /news keeps the history. An item published before
    //             the account existed is in the history but never "new".
    //   the admin: Администрация → Новини — write, schedule, edit, delete, and
    //             how many of the accounts it reaches have read it.
    //
    //   GET  /api/news            the account's items (+ unread count)
    //   GET  /api/news/unread     count + the newest unread, for the bell
    //   POST /api/news/read       { ids }  → read
    //   POST /api/news/read-all
    //   /api/admin/news …         the admin's list / create / edit / delete
    public static class NewsKinds
    {
        public const string Feature = "feature";
        public const string Conversion = "conversion";
        public const string Maintenance = "maintenance";
        public const string Important = "important";

        public static readonly string[] All = { Feature, Conversion, Maintenance, Important };

        public static string Label(string k)
        {
            switch (k)
            {
                case Feature: return "Нова функционалност";
                case Conversion: return "Промяна в конвертирането";
                case Maintenance: return "Поддръжка";
                case Important: return "Важно";
                default: return k ?? "";
            }
        }
    }

    public static class NewsAudiences
    {
        public const string Everyone = "all";
        public const string Active = "active";       // an activation window covers today (paying)
        public const string Inactive = "inactive";   // no activation: free / trial / not activated

        public static readonly string[] All = { Everyone, Active, Inactive };

        public static string Label(string a)
        {
            switch (a)
            {
                case Everyone: return "Всички акаунти";
                case Active: return "С активен абонамент";
                case Inactive: return "Без активен абонамент";
                default: return a ?? "";
            }
        }

        // Admins see every item (to check what they published).
        public static bool Reaches(string audience, AccessInfo a)
        {
            if (a == null || a.State == "disabled") return false;
            if (a.IsAdmin) return true;
            switch (audience)
            {
                case Active: return a.ActivationActive;
                case Inactive: return !a.ActivationActive;
                default: return true;
            }
        }
    }

    public sealed class NewsItem
    {
        public long Id;
        public DateTime CreatedAt;     // UTC
        public DateTime? UpdatedAt;    // UTC
        public DateTime PublishAt;     // UTC
        public string Title = "";
        public string Body = "";
        public string Kind = NewsKinds.Feature;
        public string Audience = NewsAudiences.Everyone;
        public string Author = "";
        public bool Read;              // for one user
    }

    public sealed class NewsRequest
    {
        public string Title { get; set; }
        public string Body { get; set; }
        public string Kind { get; set; }
        public string Audience { get; set; }
        public string PublishAt { get; set; }   // yyyy-MM-ddTHH:mm (local) or empty = now
    }

    public sealed class NewsReadRequest
    {
        public List<long> Ids { get; set; }
    }

    public static class NewsStore
    {
        private const string Cols = "n.id, n.created_at, n.updated_at, n.publish_at, n.title, n.body, n.kind, n.audience, n.author";

        private static NewsItem Read(NpgsqlDataReader r, bool withRead)
        {
            return new NewsItem
            {
                Id = r.GetInt64(0),
                CreatedAt = CoreDb.Utc(r, 1).Value,
                UpdatedAt = CoreDb.Utc(r, 2),
                PublishAt = CoreDb.Utc(r, 3).Value,
                Title = r.GetString(4),
                Body = r.GetString(5),
                Kind = r.GetString(6),
                Audience = r.GetString(7),
                Author = r.GetString(8),
                Read = withRead && !r.IsDBNull(9),
            };
        }

        public static List<NewsItem> All()
        {
            var list = new List<NewsItem>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + Cols + " FROM news n ORDER BY n.publish_at DESC, n.id DESC;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(Read(r, false));
            }
            return list;
        }

        // Published items the account is meant to see, newest first, with its read marks.
        public static List<NewsItem> ForUser(UserRecord u, AccessInfo a)
        {
            var list = new List<NewsItem>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + Cols + ", r.read_at FROM news n " +
                                  "LEFT JOIN news_reads r ON r.news_id = n.id AND r.user_id = @u " +
                                  "WHERE n.publish_at <= now() ORDER BY n.publish_at DESC, n.id DESC LIMIT 300;";
                cmd.Parameters.AddWithValue("@u", u.Id);
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var item = Read(r, true);
                        if (NewsAudiences.Reaches(item.Audience, a)) list.Add(item);
                    }
            }
            return list;
        }

        // "New" = not read, and published after the account was created.
        public static bool IsNew(NewsItem n, UserRecord u) => !n.Read && n.PublishAt > u.CreatedAt;

        public static int UnreadCount(UserRecord u, AccessInfo a) => ForUser(u, a).Count(n => IsNew(n, u));

        public static void MarkRead(long userId, IEnumerable<long> ids)
        {
            var arr = (ids ?? Enumerable.Empty<long>()).Distinct().ToArray();
            if (arr.Length == 0) return;
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO news_reads (news_id, user_id) SELECT id, @u FROM news WHERE id = ANY(@ids) " +
                                  "ON CONFLICT (news_id, user_id) DO NOTHING;";
                cmd.Parameters.AddWithValue("@u", userId);
                cmd.Parameters.Add(new NpgsqlParameter("@ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = arr });
                cmd.ExecuteNonQuery();
            }
        }

        public static Dictionary<long, HashSet<long>> Readers()
        {
            var map = new Dictionary<long, HashSet<long>>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT news_id, user_id FROM news_reads;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        HashSet<long> set;
                        if (!map.TryGetValue(r.GetInt64(0), out set)) map[r.GetInt64(0)] = set = new HashSet<long>();
                        set.Add(r.GetInt64(1));
                    }
            }
            return map;
        }

        public static NewsItem Get(long id) => All().FirstOrDefault(n => n.Id == id);

        public static long Create(NewsItem n)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO news (publish_at, title, body, kind, audience, author) VALUES (@p, @t, @b, @k, @a, @w) RETURNING id;";
                Bind(cmd, n);
                cmd.Parameters.AddWithValue("@w", n.Author ?? "");
                return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }

        public static void Update(NewsItem n)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE news SET publish_at = @p, title = @t, body = @b, kind = @k, audience = @a, updated_at = now() WHERE id = @id;";
                Bind(cmd, n);
                cmd.Parameters.AddWithValue("@id", n.Id);
                cmd.ExecuteNonQuery();
            }
        }

        public static void Delete(long id)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM news WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                cmd.ExecuteNonQuery();
            }
        }

        private static void Bind(NpgsqlCommand cmd, NewsItem n)
        {
            cmd.Parameters.AddWithValue("@p", DateTime.SpecifyKind(n.PublishAt, DateTimeKind.Utc));
            cmd.Parameters.AddWithValue("@t", n.Title ?? "");
            cmd.Parameters.AddWithValue("@b", n.Body ?? "");
            cmd.Parameters.AddWithValue("@k", n.Kind ?? NewsKinds.Feature);
            cmd.Parameters.AddWithValue("@a", n.Audience ?? NewsAudiences.Everyone);
        }
    }

    public static class NewsEndpoints
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Local(DateTime? utc) =>
            utc.HasValue ? utc.Value.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", Inv) : null;

        public static void MapNews(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/news");

            g.MapGet("", (HttpContext ctx) =>
            {
                var u = Require(ctx);
                var items = NewsStore.ForUser(u, Access.Evaluate(u));
                return Reply.Ok(new
                {
                    items = items.Select(n => UserDto(n, u)).ToList(),
                    unread = items.Count(n => NewsStore.IsNew(n, u)),
                });
            });

            g.MapGet("/unread", (HttpContext ctx) =>
            {
                var u = Require(ctx);
                var fresh = NewsStore.ForUser(u, Access.Evaluate(u)).Where(n => NewsStore.IsNew(n, u)).ToList();
                return Reply.Ok(new { unread = fresh.Count, latest = fresh.Take(5).Select(n => UserDto(n, u)).ToList() });
            });

            g.MapPost("/read", (HttpContext ctx, NewsReadRequest req) =>
            {
                var u = Require(ctx);
                NewsStore.MarkRead(u.Id, req?.Ids);
                return Reply.Ok(new { unread = NewsStore.UnreadCount(u, Access.Evaluate(u)) });
            });

            g.MapPost("/read-all", (HttpContext ctx) =>
            {
                var u = Require(ctx);
                var a = Access.Evaluate(u);
                NewsStore.MarkRead(u.Id, NewsStore.ForUser(u, a).Where(n => !n.Read).Select(n => n.Id));
                return Reply.Ok(new { unread = 0 });
            });
        }

        // /api/admin/news — the middleware lets only administrators through.
        public static void MapNewsAdmin(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/admin/news");

            g.MapGet("", () => Reply.Ok(AdminList()));

            g.MapPost("", (HttpContext ctx, NewsRequest req) =>
            {
                var n = Clean(req, new NewsItem());
                n.Author = ctx.CurrentUser()?.Username ?? "";
                n.Id = NewsStore.Create(n);
                Audit(ctx, "нова новина", Describe(n));
                return Reply.Ok(new { id = n.Id, list = AdminList() });
            });

            g.MapPut("/{id:long}", (HttpContext ctx, long id, NewsRequest req) =>
            {
                var n = NewsStore.Get(id) ?? throw new ApiException("Новината не е намерена.", "Новини", 404);
                Clean(req, n);
                NewsStore.Update(n);
                Audit(ctx, "променена новина", Describe(n));
                return Reply.Ok(new { id = n.Id, list = AdminList() });
            });

            g.MapDelete("/{id:long}", (HttpContext ctx, long id) =>
            {
                var n = NewsStore.Get(id) ?? throw new ApiException("Новината не е намерена.", "Новини", 404);
                NewsStore.Delete(id);
                Audit(ctx, "изтрита новина", Describe(n));
                return Reply.Ok(new { list = AdminList() });
            });
        }

        private static UserRecord Require(HttpContext ctx)
        {
            var u = ctx.CurrentUser();
            if (u == null) throw new ApiException("Не сте влезли в системата.", "Вход", 401);
            return u;
        }

        private static object UserDto(NewsItem n, UserRecord u)
        {
            return new
            {
                id = n.Id,
                title = n.Title,
                body = n.Body,
                kind = n.Kind,
                kindLabel = NewsKinds.Label(n.Kind),
                publishedAt = Local(n.PublishAt),
                updatedAt = Local(n.UpdatedAt),
                read = n.Read,
                isNew = NewsStore.IsNew(n, u),
            };
        }

        private static object AdminList()
        {
            var items = NewsStore.All();
            var readers = NewsStore.Readers();
            var now = DateTime.Now;
            int trialDays = CoreSettings.TrialDays;
            var users = Users.List().Where(u => !u.Disabled).Select(u => (u, a: Access.Evaluate(u, trialDays, now))).ToList();
            return new
            {
                kinds = NewsKinds.All.Select(k => new { key = k, label = NewsKinds.Label(k) }).ToList(),
                audiences = NewsAudiences.All.Select(a => new { key = a, label = NewsAudiences.Label(a) }).ToList(),
                items = items.Select(n =>
                {
                    // the accounts the item reaches and is "new" for (admins left out)
                    var reached = users.Where(x => !x.a.IsAdmin && NewsAudiences.Reaches(n.Audience, x.a)).ToList();
                    HashSet<long> set;
                    readers.TryGetValue(n.Id, out set);
                    return new
                    {
                        id = n.Id,
                        title = n.Title,
                        body = n.Body,
                        kind = n.Kind,
                        kindLabel = NewsKinds.Label(n.Kind),
                        audience = n.Audience,
                        audienceLabel = NewsAudiences.Label(n.Audience),
                        publishAt = Local(n.PublishAt),
                        published = n.PublishAt <= DateTime.UtcNow,
                        createdAt = Local(n.CreatedAt),
                        updatedAt = Local(n.UpdatedAt),
                        author = n.Author,
                        reach = reached.Count,
                        read = set == null ? 0 : reached.Count(x => set.Contains(x.u.Id)),
                    };
                }).ToList(),
            };
        }

        private static NewsItem Clean(NewsRequest req, NewsItem n)
        {
            if (req == null) throw new ApiException("Липсват данните.", "Новини");
            string title = (req.Title ?? "").Trim();
            if (title.Length == 0) throw new ApiException("Въведете заглавие.", "Новини");
            if (title.Length > 150) throw new ApiException("Заглавието е до 150 знака.", "Новини");
            string body = (req.Body ?? "").Replace("\r\n", "\n").TrimEnd();
            if (body.Length > 8000) throw new ApiException("Текстът е до 8000 знака.", "Новини");
            string kind = (req.Kind ?? NewsKinds.Feature).Trim();
            if (Array.IndexOf(NewsKinds.All, kind) < 0) throw new ApiException("Изберете вид.", "Новини");
            string audience = (req.Audience ?? NewsAudiences.Everyone).Trim();
            if (Array.IndexOf(NewsAudiences.All, audience) < 0) throw new ApiException("Изберете за кого е.", "Новини");

            DateTime publish = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(req.PublishAt))
            {
                DateTime local;
                if (!DateTime.TryParseExact(req.PublishAt.Trim(), new[] { "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss" }, Inv,
                                            DateTimeStyles.AssumeLocal, out local))
                    throw new ApiException("Датата на публикуване не е валидна.", "Новини");
                publish = local.ToUniversalTime();
            }

            n.Title = title;
            n.Body = body;
            n.Kind = kind;
            n.Audience = audience;
            n.PublishAt = publish;
            return n;
        }

        private static string Describe(NewsItem n)
        {
            return "„" + n.Title + "“ · " + NewsKinds.Label(n.Kind) + " · " + NewsAudiences.Label(n.Audience) +
                   (n.PublishAt > DateTime.UtcNow ? " · от " + n.PublishAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Inv) : "");
        }

        private static void Audit(HttpContext ctx, string action, string detail)
        {
            Activity.Log(ActivityKinds.Admin, ctx.CurrentUser(), "", action, detail, 200, 0, AuthSessions.ClientIp(ctx));
        }
    }
}
