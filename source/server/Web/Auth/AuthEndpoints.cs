using System;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    public sealed class LoginRequest
    {
        public string Login { get; set; }
        public string Password { get; set; }
    }

    public sealed class RegisterRequest
    {
        public string Username { get; set; }
        public string Email { get; set; }
        public string Password { get; set; }
        // „Приемам Общите условия…“ — the sign-up form requires it; recorded
        // as users.terms_accepted_at (older API callers may leave it out)
        public bool AcceptTerms { get; set; }

        // optional (2026-11-18)
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public string Phone { get; set; }
        public string Company { get; set; }
        public string Eik { get; set; }
    }

    public sealed class ForgotRequest
    {
        public string Login { get; set; }
    }

    public sealed class ResetRequest
    {
        public string Token { get; set; }
        public string Password { get; set; }
    }

    public sealed class ThemeRequest
    {
        public string Theme { get; set; }
    }

    // The four colour themes; the client holds the palettes (styles/theme.css).
    public static class Themes
    {
        public const string Default = "light";
        public static readonly string[] All = { "light", "dark", "contrast-light", "contrast-dark" };

        public static bool IsKnown(string theme) => theme != null && System.Array.IndexOf(All, theme) >= 0;

        public static string Clean(string theme) => IsKnown(theme) ? theme : Default;
    }

    public sealed class PasswordChangeRequest
    {
        public string Current { get; set; }
        public string Next { get; set; }
    }

    // /api/auth — sign-in, sign-up, sign-out, the current account, password
    // change and the one-time links the AI Accounting platform hands out.
    public static class AuthEndpoints
    {
        // Verified against when the login name is unknown, so a wrong name and
        // a wrong password take the same time.
        private static readonly string DummyHash = Secrets.HashPassword(Secrets.Token());

        public static void MapAuth(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/auth");

            g.MapGet("/config", () => Reply.Ok(new
            {
                registrationEnabled = CoreSettings.RegistrationEnabled,
                trialDays = CoreSettings.TrialDays,
                newAccountMonths = CoreSettings.NewAccountMonths,
            }));

            g.MapGet("/me", (HttpContext ctx) =>
            {
                var u = ctx.CurrentUser();
                if (u == null) throw new ApiException("Не сте влезли в системата.", "Вход", 401);
                return Reply.Ok(Me(u));
            });

            // What the browser asks first: the account, or none — a visitor is
            // an ordinary answer here (the public pages and the AI Accounting
            // lanes need no account). A visitor gets the scheti_guest cookie
            // now, before any module request, so all of a page's first calls
            // share one visitor id.
            g.MapGet("/session", (HttpContext ctx) =>
            {
                var u = ctx.CurrentUser();
                if (u == null)
                {
                    Guests.Ensure(ctx);
                    return Reply.Ok(new { me = (object)null });
                }
                return Reply.Ok(new { me = Me(u) });
            });

            g.MapPost("/login", (HttpContext ctx, LoginRequest req) =>
            {
                string login = (req?.Login ?? "").Trim();
                string ip = AuthSessions.ClientIp(ctx);
                if (login.Length == 0 || string.IsNullOrEmpty(req?.Password))
                    throw new ApiException("Въведете потребителско име и парола.", "Вход");

                if (AuthSessions.Throttled(ip, login))
                {
                    Activity.Log(ActivityKinds.LoginFailed, null, login, "", "вход", "твърде много опити — временно спрян", 429, 0, ip);
                    throw new ApiException("Твърде много неуспешни опити. Опитайте отново след 15 минути.", "Вход", 429);
                }

                var u = Users.FindByLogin(login);
                bool ok = Secrets.VerifyPassword(req.Password, u?.PasswordHash ?? DummyHash) && u != null;
                if (!ok)
                {
                    AuthSessions.Failed(ip, login);
                    Activity.Log(ActivityKinds.LoginFailed, u?.Id, u?.Username ?? login, "", "вход", "грешно име или парола", 400, 0, ip);
                    throw new ApiException("Грешно потребителско име или парола.", "Вход");
                }
                if (u.Disabled)
                {
                    Activity.Log(ActivityKinds.LoginFailed, u, "", "вход", "акаунтът е блокиран", 403, 0, ip);
                    throw new ApiException("Акаунтът е блокиран. Пишете на " + Site.SiteInfo.SupportEmail + ".", "Вход", 403);
                }

                AuthSessions.Succeeded(login);
                AuthSessions.Start(ctx, u, "password");
                Workspaces.AdoptGuest(Guests.Peek(ctx), u.Id);
                Activity.Log(ActivityKinds.Login, u, "", "вход", "", 200, 0, ip);
                return Reply.Ok(Me(Users.Get(u.Id)));
            });

            g.MapPost("/register", (HttpContext ctx, RegisterRequest req) =>
            {
                if (!CoreSettings.RegistrationEnabled)
                    throw new ApiException("Регистрацията е изключена. За акаунт пишете на " + Site.SiteInfo.SupportEmail + ".", "Регистрация", 403);

                string ip = AuthSessions.ClientIp(ctx);
                if (AuthSessions.Throttled(ip, ""))
                    throw new ApiException("Твърде много опити от този адрес. Опитайте по-късно.", "Регистрация", 429);

                string username = Users.CleanUsername(req?.Username);
                string email = Users.CleanEmail(req?.Email, true);
                Users.CheckPassword(req?.Password);

                // „Вътрешен режим“ (Настройки → Достъп) on: a new account is a
                // full user for N months from today; off: a free user on the trial.
                var record = new UserRecord
                {
                    Username = username,
                    Email = email,
                    PasswordHash = Secrets.HashPassword(req.Password),
                    Role = CoreSettings.NewAccountMonths > 0 ? Roles.Normal : Roles.Free,
                    Source = "web",
                };
                Users.ApplyProfile(record, new ProfileFields
                {
                    FirstName = req.FirstName, LastName = req.LastName, Phone = req.Phone, Company = req.Company, Eik = req.Eik,
                });
                CoreSettings.ApplyNewAccountWindow(record);
                var u = Users.Create(record);
                if (req.AcceptTerms) Users.MarkTermsAccepted(u.Id);
                AuthSessions.Start(ctx, u, "register");
                Workspaces.AdoptGuest(Guests.Peek(ctx), u.Id);
                Activity.Log(ActivityKinds.Register, u, "", "регистрация", email, 200, 0, ip);
                NotifyOfficeOfRegistration(u, req);
                return Reply.Ok(Me(Users.Get(u.Id)));
            });

            g.MapPost("/logout", (HttpContext ctx) =>
            {
                var u = ctx.CurrentUser();
                AuthSessions.End(ctx);
                if (u != null) Activity.Log(ActivityKinds.Logout, u, "", "изход", "", 200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(new { ok = true });
            });

            // The colour theme follows the account, not the browser. Any signed-in
            // user may change it — browse-only accounts too (not a module call).
            g.MapPut("/theme", (HttpContext ctx, ThemeRequest req) =>
            {
                var u = ctx.CurrentUser();
                if (u == null) throw new ApiException("Не сте влезли в системата.", "Вход", 401);
                if (!Themes.IsKnown(req?.Theme)) throw new ApiException("Непозната тема.", "Тема");
                Users.SetTheme(u.Id, req.Theme);
                return Reply.Ok(new { theme = req.Theme });
            });

            g.MapPost("/password", (HttpContext ctx, PasswordChangeRequest req) =>
            {
                var u = ctx.CurrentUser();
                if (u == null) throw new ApiException("Не сте влезли в системата.", "Вход", 401);
                if (u.HasPassword && !Secrets.VerifyPassword(req?.Current, u.PasswordHash))
                    throw new ApiException("Текущата парола не е вярна.", "Смяна на парола");
                Users.CheckPassword(req?.Next);

                Users.SetPassword(u.Id, req.Next);
                // Every other browser of this account signs in again.
                AuthSessions.RevokeAll(u.Id);
                AuthSessions.Start(ctx, Users.Get(u.Id), "password");
                Activity.Log(ActivityKinds.Password, u, "", "смяна на парола", "", 200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(new { ok = true });
            });

            // „Моят акаунт“ → Профил: the account's own optional details.
            g.MapPut("/profile", (HttpContext ctx, ProfileFields req) =>
            {
                var u = ctx.CurrentUser();
                if (u == null) throw new ApiException("Не сте влезли в системата.", "Вход", 401);
                var fresh = Users.Get(u.Id);
                Users.ApplyProfile(fresh, req ?? new ProfileFields());
                Users.SetProfile(fresh);
                Activity.Log(ActivityKinds.Settings, u, "", "профил", fresh.FullName + (fresh.Company.Length > 0 ? " · " + fresh.Company : ""),
                             200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(Me(Users.Get(u.Id)));
            });

            // ===== „Забравена парола?“ =====
            //
            // The answer is the same whether the account exists or not (nobody
            // can probe for accounts here). With a mail server the account's
            // e-mail gets a link (2 h); without one the request waits for the
            // admin on the dashboard („Изисква внимание“), who sends a link.
            g.MapPost("/forgot", (HttpContext ctx, ForgotRequest req) =>
            {
                string login = (req?.Login ?? "").Trim();
                string ip = AuthSessions.ClientIp(ctx);
                if (login.Length == 0) throw new ApiException("Въведете потребителското име или имейла на акаунта.", "Забравена парола");
                if (login.Length > 120) throw new ApiException("Твърде дълго.", "Забравена парола");
                if (!RateLimits.Allow("forgot:" + ip, 5, TimeSpan.FromMinutes(15)) ||
                    !RateLimits.Allow("forgot-user:" + login.ToLowerInvariant(), 3, TimeSpan.FromMinutes(15)))
                    throw new ApiException("Твърде много заявки. Опитайте отново след 15 минути.", "Забравена парола", 429);

                bool mail = Mailer.Configured;
                var u = Users.FindByLogin(login);
                if (u != null && !u.Disabled)
                {
                    if (mail && u.Email.Length > 0)
                    {
                        var (token, expires) = PasswordLinks.Create(u.Id, PasswordLinks.Reset, PasswordLinks.SelfLifetime, "self");
                        Mailer.Queue(u.Email, "Scheti — нова парола", PasswordLinks.EmailBody(u, PasswordLinks.Url(ctx, token), PasswordLinks.Reset, expires),
                                     "нова парола", u);
                        Activity.Log(ActivityKinds.Password, u, "", "забравена парола", "връзка по имейл до " + u.Email, 200, 0, ip);
                    }
                    else
                    {
                        Users.MarkResetRequested(u.Id);
                        Activity.Log(ActivityKinds.Password, u, "", "забравена парола", "заявка към администратора" + (u.Email.Length == 0 ? " (акаунтът няма имейл)" : ""), 200, 0, ip);
                    }
                }
                else
                {
                    Activity.Log(ActivityKinds.Password, u?.Id, u?.Username ?? login, "", "забравена парола",
                                 u == null ? "няма такъв акаунт" : "акаунтът е блокиран", 200, 0, ip);
                }
                return Reply.Ok(new { byEmail = mail });
            });

            // The page /reset-password asks first whether the link still works…
            g.MapGet("/reset", (string token) =>
            {
                var link = PasswordLinks.Peek(token);
                var u = link == null ? null : Users.Get(link.Value.userId);
                if (u == null || u.Disabled) return Reply.Ok(new { valid = false });
                return Reply.Ok(new { valid = true, username = u.Username, purpose = link.Value.purpose });
            });

            // …then sets the password with it, ends the account's other
            // sessions and signs this browser in.
            g.MapPost("/reset", (HttpContext ctx, ResetRequest req) =>
            {
                string ip = AuthSessions.ClientIp(ctx);
                if (!RateLimits.Allow("reset:" + ip, 20, TimeSpan.FromMinutes(15)))
                    throw new ApiException("Твърде много опити. Опитайте отново след 15 минути.", "Нова парола", 429);
                // a weak password must not use the link up
                Users.CheckPassword(req?.Password);
                var peek = PasswordLinks.Peek(req?.Token);
                var target = peek == null ? null : Users.Get(peek.Value.userId);
                if (target == null || target.Disabled)
                    throw new ApiException("Връзката е изтекла или вече е използвана. Поискайте нова от „Забравена парола?“ или от администратора.", "Нова парола", 400);
                var used = PasswordLinks.Use(req.Token);
                if (used == null)
                    throw new ApiException("Връзката е изтекла или вече е използвана.", "Нова парола", 400);

                Users.SetPassword(target.Id, req.Password);
                Users.ClearResetRequested(target.Id);
                AuthSessions.RevokeAll(target.Id);
                var fresh = Users.Get(target.Id);
                AuthSessions.Start(ctx, fresh, "reset");
                Activity.Log(ActivityKinds.Password, fresh, "", used.Value.purpose == PasswordLinks.Invite ? "зададена парола (покана)" : "нова парола с връзка",
                             "", 200, 0, ip);
                return Reply.Ok(Me(fresh));
            });

            // A one-time link from the AI Accounting platform. Opened in the
            // browser: signs in and lands on the page the link names.
            g.MapGet("/link", (HttpContext ctx, string token) =>
            {
                var used = AuthSessions.UseLink(token);
                if (used == null) return Results.Redirect(ctx.Request.PathBase + "/login?link=invalid");
                var u = Users.Get(used.Value.userId);
                if (u == null || u.Disabled) return Results.Redirect(ctx.Request.PathBase + "/login?link=blocked");

                AuthSessions.Start(ctx, u, "link");
                Workspaces.AdoptGuest(Guests.Peek(ctx), u.Id);
                Activity.Log(ActivityKinds.LinkLogin, u, "", "вход с връзка", used.Value.target, 200, 0, AuthSessions.ClientIp(ctx));
                return Results.Redirect(ctx.Request.PathBase + AuthSessions.SafeTarget(used.Value.target));
            });
        }

        // The office hears about every new account - SCHETI_OFFICE_EMAIL (.env); empty = nothing sent.
        // Off the request like every e-mail (Mailer.Queue); a failure goes to the activity log.
        private static void NotifyOfficeOfRegistration(UserRecord u, RegisterRequest req)
        {
            string office = (Environment.GetEnvironmentVariable("SCHETI_OFFICE_EMAIL") ?? "").Trim();
            if (office.Length == 0) return;

            string V(string s) => string.IsNullOrWhiteSpace(s) ? "-" : s.Trim();
            string body =
                "Нов акаунт в Scheti.\n\n" +
                "Потребител: " + V(u.Username) + "\n" +
                "Имейл: " + V(u.Email) + "\n" +
                "Име: " + V((req?.FirstName + " " + req?.LastName).Trim()) + "\n" +
                "Телефон: " + V(req?.Phone) + "\n" +
                "Фирма: " + V(req?.Company) + "\n" +
                "ЕИК: " + V(req?.Eik) + "\n" +
                "Достъп: " + Roles.Label(u.Role) + "\n" +
                "Дата: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) + "\n";

            Mailer.Queue(office, "Scheti — нова регистрация: " + u.Username, body, "известие за нова регистрация", u);
        }

        public static object Me(UserRecord u)
        {
            var a = Access.Evaluate(u);
            int unread = 0;
            try { unread = Newsfeed.NewsStore.UnreadCount(u, a); } catch { /* the news must not keep anybody out */ }
            return new
            {
                user = new
                {
                    id = u.Id,
                    username = u.Username,
                    email = u.Email,
                    role = u.Role,
                    roleLabel = Roles.Label(u.Role),
                    hasPassword = u.HasPassword,
                    theme = u.Theme,
                    firstName = u.FirstName,
                    lastName = u.LastName,
                    phone = u.Phone,
                    company = u.Company,
                    eik = u.Eik,
                    createdAt = u.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                },
                access = AccessDto(a),
                reminder = Reminders.Dto(Reminders.For(u, a, DateTime.Now, CoreSettings.ReminderDays)),
                unreadNews = unread,
            };
        }

        public static object AccessDto(AccessInfo a)
        {
            return new
            {
                state = a.State,
                summary = a.Summary,
                isAdmin = a.IsAdmin,
                ai = a.Ai,
                converters = a.Converters,
                trialEndsAt = a.TrialEndsAt?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                activeFrom = Formats.IsoDate(a.ActiveFrom),
                activeTo = Formats.IsoDate(a.ActiveTo),
            };
        }
    }
}
