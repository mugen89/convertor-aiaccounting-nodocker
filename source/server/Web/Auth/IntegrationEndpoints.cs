using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    public sealed class IntegrationUserRequest
    {
        public string ExternalId { get; set; }
        public string Email { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string Name { get; set; }        // shown to the admin as the note
    }

    public sealed class IntegrationUserPatch
    {
        public string Email { get; set; }
        public string Password { get; set; }
        public bool? Disabled { get; set; }
    }

    public sealed class IntegrationLinkRequest
    {
        public string Target { get; set; }
    }

    // /api/integration/ai-accounting — the AI Accounting platform creates its
    // users here (role "AI Accounting потребител") and hands them one-time
    // sign-in links. Authenticated by the API key the admin generates in
    // Администрация → Настройки (header X-Api-Key, or Authorization: Bearer).
    // Documented in docs/AI_ACCOUNTING_API.md.
    public static class IntegrationEndpoints
    {
        public static void MapIntegration(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/integration/ai-accounting");

            // Create, or update when the externalId is already known (idempotent).
            g.MapPost("/users", (HttpContext ctx, IntegrationUserRequest req) =>
            {
                RequireKey(ctx);
                string ext = CleanExternal(req?.ExternalId);
                var existing = Users.FindByExternal(ext);
                if (existing != null)
                {
                    string email = Users.CleanEmail(req?.Email ?? existing.Email, false);
                    if (!string.Equals(email, existing.Email, StringComparison.OrdinalIgnoreCase)) existing.Email = email;
                    if (!string.IsNullOrWhiteSpace(req?.Name)) existing.Note = req.Name.Trim();
                    Users.Update(existing);
                    if (!string.IsNullOrEmpty(req?.Password))
                    {
                        Users.CheckPassword(req.Password);
                        Users.SetPassword(existing.Id, req.Password);
                    }
                    Log(ctx, existing, "обновен потребител", ext);
                    return Reply.Ok(Dto(Users.Get(existing.Id), false));
                }

                var u = new UserRecord
                {
                    Email = Users.CleanEmail(req?.Email, true),
                    Role = Roles.Ai,
                    Source = "ai-accounting",
                    ExternalId = ext,
                    Note = (req?.Name ?? "").Trim(),
                };
                u.Username = string.IsNullOrWhiteSpace(req?.Username)
                    ? FreeUsername(u.Email)
                    : Users.CleanUsername(req.Username);
                CoreSettings.ApplyNewAccountWindow(u);
                if (string.IsNullOrEmpty(req?.Password)) u.PasswordHash = null;
                else
                {
                    Users.CheckPassword(req.Password);
                    u.PasswordHash = Secrets.HashPassword(req.Password);
                }
                var created = Users.Create(u);
                Log(ctx, created, "нов потребител", ext + " · " + created.Email);
                return Reply.Ok(Dto(created, true));
            });

            g.MapGet("/users/{externalId}", (HttpContext ctx, string externalId) =>
            {
                RequireKey(ctx);
                var u = RequireUser(externalId);
                return Reply.Ok(Dto(u, false));
            });

            g.MapMethods("/users/{externalId}", new[] { "PATCH" }, (HttpContext ctx, string externalId, IntegrationUserPatch req) =>
            {
                RequireKey(ctx);
                var u = RequireUser(externalId);
                if (req?.Email != null) u.Email = Users.CleanEmail(req.Email, true);
                if (req?.Disabled != null) u.Disabled = req.Disabled.Value;
                Users.Update(u);
                if (!string.IsNullOrEmpty(req?.Password))
                {
                    Users.CheckPassword(req.Password);
                    Users.SetPassword(u.Id, req.Password);
                }
                if (u.Disabled)
                {
                    AuthSessions.RevokeAll(u.Id);
                    Workspaces.DropUser(u.Id);
                }
                Log(ctx, u, "промяна", externalId + (req?.Disabled == true ? " · блокиран" : req?.Disabled == false ? " · отблокиран" : ""));
                return Reply.Ok(Dto(Users.Get(u.Id), false));
            });

            // A link that signs the user in once, within 10 minutes, and opens
            // the AI Accounting section (or another page of this app).
            g.MapPost("/users/{externalId}/login-link", (HttpContext ctx, string externalId, IntegrationLinkRequest req) =>
            {
                RequireKey(ctx);
                var u = RequireUser(externalId);
                if (u.Disabled) throw new ApiException("Акаунтът е блокиран.", "API", 403);
                string target = AuthSessions.SafeTarget(string.IsNullOrWhiteSpace(req?.Target) ? "/" : req.Target);
                string token = AuthSessions.CreateLink(u.Id, target);
                Log(ctx, u, "връзка за вход", externalId + " → " + target);
                return Reply.Ok(new
                {
                    url = PublicBase(ctx) + "/api/auth/link?token=" + Uri.EscapeDataString(token),
                    expiresAt = DateTime.Now.Add(AuthSessions.LinkLifetime).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                });
            });
        }

        // The address users reach this app at: SCHETI_PUBLIC_URL when set (a
        // reverse proxy in front), else the address of this request.
        public static string PublicBase(HttpContext ctx)
        {
            string env = Environment.GetEnvironmentVariable("SCHETI_PUBLIC_URL");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim().TrimEnd('/');
            return ctx.Request.Scheme + "://" + ctx.Request.Host.Value + ctx.Request.PathBase;
        }

        private static void RequireKey(HttpContext ctx)
        {
            string stored = CoreSettings.Get(CoreSettings.ApiKeyHashKey, "");
            string key = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
            if (string.IsNullOrEmpty(key))
            {
                string auth = ctx.Request.Headers["Authorization"].FirstOrDefault() ?? "";
                if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) key = auth.Substring(7).Trim();
            }
            if (stored.Length == 0 || string.IsNullOrEmpty(key) || !Secrets.SameHash(Secrets.Sha256(key), stored))
            {
                Activity.Log(ActivityKinds.Api, null, "", "", "отказан API ключ", ctx.Request.Method + " " + ctx.Request.Path, 401, 0, AuthSessions.ClientIp(ctx));
                throw new ApiException(stored.Length == 0 ? "API достъпът не е настроен (няма API ключ)." : "Невалиден API ключ.", "API", 401);
            }
        }

        private static string CleanExternal(string ext)
        {
            string e = (ext ?? "").Trim();
            if (e.Length == 0 || e.Length > 100) throw new ApiException("externalId е задължителен (до 100 знака).", "API");
            return e;
        }

        private static UserRecord RequireUser(string externalId)
        {
            var u = Users.FindByExternal(CleanExternal(externalId));
            if (u == null) throw new ApiException("Няма потребител с този externalId.", "API", 404);
            return u;
        }

        // "ivan.petrov@firm.bg" → "ivan.petrov", then "ivan.petrov2", … until free.
        private static string FreeUsername(string email)
        {
            string local = email.Split('@')[0];
            var clean = new StringBuilder();
            foreach (char c in local)
                if (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') clean.Append(c);
            string baseName = clean.ToString();
            if (baseName.Length < 3) baseName = (baseName + "user").Substring(0, Math.Max(3, baseName.Length));
            if (baseName.Length > 34) baseName = baseName.Substring(0, 34);
            string name = baseName;
            for (int i = 2; Users.FindByUsername(name) != null; i++) name = baseName + i.ToString(CultureInfo.InvariantCulture);
            return name;
        }

        private static object Dto(UserRecord u, bool created)
        {
            var a = Access.Evaluate(u);
            return new
            {
                created,
                id = u.Id,
                externalId = u.ExternalId,
                username = u.Username,
                email = u.Email,
                role = u.Role,
                disabled = u.Disabled,
                hasPassword = u.HasPassword,
                access = new { aiAccounting = a.Ai, converters = a.Converters, summary = a.Summary },
            };
        }

        private static void Log(HttpContext ctx, UserRecord u, string action, string detail)
        {
            Activity.Log(ActivityKinds.Api, u, "", action, detail, 200, 0, AuthSessions.ClientIp(ctx));
        }
    }
}
