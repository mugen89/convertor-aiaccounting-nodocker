using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    public sealed class AdminUserRequest
    {
        public string Username { get; set; }
        public string Email { get; set; }
        public string Password { get; set; }
        public string Role { get; set; }
        public string ActiveFrom { get; set; }   // yyyy-MM-dd or empty
        public string ActiveTo { get; set; }
        public bool Disabled { get; set; }
        public string Note { get; set; }

        // optional profile + this account's „Моите файлове“ limits (null = the general ones)
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public string Phone { get; set; }
        public string Company { get; set; }
        public string Eik { get; set; }
        public int? FilesMaxCount { get; set; }
        public int? FilesMaxMb { get; set; }
    }

    public sealed class AdminPasswordRequest
    {
        public string Password { get; set; }
    }

    public sealed class AdminLinkRequest
    {
        public bool Send { get; set; }   // also e-mail it (only with a mail server)
    }

    public sealed class AdminBulkRequest
    {
        public List<long> Ids { get; set; }
        public string Action { get; set; }    // extend | until | block | unblock
        public int? Months { get; set; }      // extend
        public string To { get; set; }        // until: yyyy-MM-dd
    }

    public sealed class AdminSettingsRequest
    {
        public int TrialDays { get; set; }
        public bool RegistrationEnabled { get; set; }
        // „Вътрешен режим“: NewAccountAccess on/off + the months. An older caller
        // that sends only NewAccountMonths keeps the old meaning (0 = off).
        public int? NewAccountMonths { get; set; }
        public bool? NewAccountAccess { get; set; }
        public int? FilesMaxCount { get; set; }
        public int? FilesMaxMb { get; set; }
        public bool? FilesLimitEnabled { get; set; }   // the switch over the „Моите файлове“ limits
    }

    public sealed class AdminMiscRequest
    {
        public string Price { get; set; }
        public int ReminderDays { get; set; }
        public bool ReminderEmail { get; set; }
    }

    public sealed class AdminTestMailRequest
    {
        public string To { get; set; }
    }

    // /api/admin — admins only (the middleware refuses everyone else).
    public static class AdminEndpoints
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void MapAdmin(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/admin");

            g.MapGet("/overview", () => Reply.Ok(Overview()));

            // ===== users =====

            g.MapGet("/users", () => Reply.Ok(new
            {
                users = UserRows(),
                roles = RoleList(),
                trialDays = CoreSettings.TrialDays,
                newAccountMonths = CoreSettings.NewAccountMonths,
                files = new { enabled = CoreSettings.FilesLimitEnabled, maxCount = CoreSettings.FilesMaxCount, maxMb = CoreSettings.FilesMaxMb },
                mailConfigured = Mailer.Configured,
            }));

            g.MapPost("/users", (HttpContext ctx, AdminUserRequest req) =>
            {
                string role = CheckRole(req?.Role);
                var u = new UserRecord
                {
                    Username = Users.CleanUsername(req?.Username),
                    Email = Users.CleanEmail(req?.Email, false),
                    Role = role,
                    Source = "admin",
                    Note = (req?.Note ?? "").Trim(),
                    Disabled = req != null && req.Disabled,
                };
                ApplyProfileAndLimits(u, req);
                SetWindow(u, req);
                if (string.IsNullOrEmpty(req?.Password))
                {
                    // no password yet: an AI Accounting account signs in through the
                    // platform's links; any other gets the admin's invitation
                    // („Покана“ — a link to set the password) after it is created
                    u.PasswordHash = null;
                }
                else
                {
                    Users.CheckPassword(req.Password);
                    u.PasswordHash = Secrets.HashPassword(req.Password);
                }
                var created = Users.Create(u);
                Audit(ctx, "нов потребител", created.Username + " · " + Roles.Label(role) + Window(created));
                return Reply.Ok(new { id = created.Id, users = UserRows() });
            });

            g.MapPut("/users/{id:long}", (HttpContext ctx, long id, AdminUserRequest req) =>
            {
                var me = ctx.CurrentUser();
                var u = Require(id);
                var before = Describe(u);
                string role = CheckRole(req?.Role);
                bool disabled = req != null && req.Disabled;

                if (u.Role == Roles.Admin && !u.Disabled && (role != Roles.Admin || disabled) && Users.CountActiveAdmins() <= 1)
                    throw new ApiException("Това е последният активен администратор — ролята му не може да се смени и не може да бъде блокиран.", "Потребители");
                if (u.Id == me.Id && (role != Roles.Admin || disabled))
                    throw new ApiException("Не можете да премахнете собствените си администраторски права или да блокирате себе си.", "Потребители");

                u.Username = Users.CleanUsername(req?.Username ?? u.Username);
                u.Email = Users.CleanEmail(req?.Email, false);
                u.Role = role;
                u.Disabled = disabled;
                u.Note = (req?.Note ?? "").Trim();
                ApplyProfileAndLimits(u, req);
                SetWindow(u, req);
                Users.Update(u);

                if (disabled)
                {
                    AuthSessions.RevokeAll(u.Id);
                    Workspaces.DropUser(u.Id);
                }
                Audit(ctx, "промяна на потребител", u.Username + ": " + before + " → " + Describe(Users.Get(u.Id)));
                return Reply.Ok(new { users = UserRows() });
            });

            g.MapPost("/users/{id:long}/password", (HttpContext ctx, long id, AdminPasswordRequest req) =>
            {
                var u = Require(id);
                Users.CheckPassword(req?.Password);
                Users.SetPassword(u.Id, req.Password);
                AuthSessions.RevokeAll(u.Id);
                Audit(ctx, "нова парола", u.Username + " (сесиите му са прекратени)");
                return Reply.Ok(new { users = UserRows() });
            });

            // „Връзка за нова парола“: a one-time link (72 h; for an account
            // without a password — e.g. imported from keys.db — an invitation,
            // 7 days) the admin sends to the user; with a mail server the
            // server can send it itself. Replaces any older unused link and
            // answers the user's „Забравена парола?“ request.
            g.MapPost("/users/{id:long}/password-link", (HttpContext ctx, long id, AdminLinkRequest req) =>
            {
                var u = Require(id);
                if (u.Disabled) throw new ApiException("Акаунтът е блокиран — първо го отблокирайте.", "Нова парола");
                string purpose = u.HasPassword ? PasswordLinks.Reset : PasswordLinks.Invite;
                var (token, expires) = PasswordLinks.Create(u.Id, purpose,
                    purpose == PasswordLinks.Invite ? PasswordLinks.InviteLifetime : PasswordLinks.AdminLifetime, ctx.CurrentUser().Username);
                Users.ClearResetRequested(u.Id);
                string url = PasswordLinks.Url(ctx, token);
                string body = PasswordLinks.EmailBody(u, url, purpose, expires);
                string subject = purpose == PasswordLinks.Invite ? "Scheti — Вашият акаунт" : "Scheti — нова парола";
                bool emailed = false;
                if (req != null && req.Send)
                {
                    if (!Mailer.Configured) throw new ApiException("Изпращането на имейли не е настроено — копирайте връзката и я изпратете сами.", "Нова парола");
                    if (u.Email.Length == 0) throw new ApiException("Акаунтът няма имейл — копирайте връзката и я изпратете сами.", "Нова парола");
                    Mailer.Queue(u.Email, subject, body, "връзка за нова парола", u);
                    emailed = true;
                }
                Audit(ctx, purpose == PasswordLinks.Invite ? "покана (връзка за парола)" : "връзка за нова парола",
                      u.Username + (emailed ? " · изпратена на " + u.Email : " · копирана от администратора"));
                return Reply.Ok(new
                {
                    url,
                    purpose,
                    expiresAt = expires.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", Inv),
                    emailed,
                    subject,
                    body,
                    users = UserRows(),
                });
            });

            // The selected rows of the grid: extend / set the end / block / unblock.
            g.MapPost("/users/bulk", (HttpContext ctx, AdminBulkRequest req) => Reply.Ok(Bulk(ctx, req)));

            g.MapGet("/users/export", () =>
            {
                var headers = new[]
                {
                    "Потребител", "Имейл", "Име", "Фамилия", "Телефон", "Фирма", "ЕИК", "Роля", "Достъп днес", "Активен от", "Активен до",
                    "Изтича след (дни)", "Блокиран", "Създаден чрез", "Създаден", "Последен вход", "Последна активност",
                    "Импорти 30 д.", "Файлове 30 д.", "Моите файлове (бр.)", "Моите файлове (MB)", "Бележка",
                };
                var data = Snapshot().Select(x => (IList<string>)new[]
                {
                    x.U.Username, x.U.Email, x.U.FirstName, x.U.LastName, x.U.Phone, x.U.Company, x.U.Eik, Roles.Label(x.U.Role), x.A.Summary,
                    D(x.U.ActiveFrom), D(x.U.ActiveTo), x.DaysLeft?.ToString(Inv) ?? "",
                    x.U.Disabled ? "да" : "", SourceLabel(x.U.Source), Dt(x.U.CreatedAt), Dt(x.U.LastLoginAt), Dt(x.Stat?.LastAt ?? x.U.LastSeenAt),
                    (x.Stat?.Imports ?? 0).ToString(Inv), (x.Stat?.Outputs ?? 0).ToString(Inv), x.Files.count.ToString(Inv),
                    (x.Files.bytes / 1048576.0).ToString("0.0", Inv), x.U.Note,
                });
                byte[] bytes = XlsxWriter.Sheet("Потребители", headers, data);
                return Reply.Ok(new { fileName = "Потребители_" + DateTime.Now.ToString("yyyy-MM-dd", Inv) + ".xlsx", mime = XlsxWriter.Mime, base64 = Convert.ToBase64String(bytes) });
            });

            g.MapPost("/users/{id:long}/trial", (HttpContext ctx, long id) =>
            {
                var u = Require(id);
                Users.RestartTrial(u.Id);
                Audit(ctx, "нов пробен период", u.Username + " · " + CoreSettings.TrialDays + " дни от днес");
                return Reply.Ok(new { users = UserRows() });
            });

            g.MapPost("/users/{id:long}/revoke", (HttpContext ctx, long id) =>
            {
                var u = Require(id);
                int n = AuthSessions.RevokeAll(u.Id);
                Workspaces.DropUser(u.Id);
                Audit(ctx, "прекратени сесии", u.Username + " · " + n);
                return Reply.Ok(new { revoked = n, users = UserRows() });
            });

            g.MapDelete("/users/{id:long}", (HttpContext ctx, long id) =>
            {
                var me = ctx.CurrentUser();
                var u = Require(id);
                if (u.Id == me.Id) throw new ApiException("Не можете да изтриете собствения си акаунт.", "Потребители");
                if (u.Role == Roles.Admin && !u.Disabled && Users.CountActiveAdmins() <= 1)
                    throw new ApiException("Това е последният активен администратор.", "Потребители");
                AuthSessions.RevokeAll(u.Id);
                Users.Delete(u.Id);
                Audit(ctx, "изтрит потребител", u.Username + " · " + Roles.Label(u.Role) + " — с всичките му данни");
                return Reply.Ok(new { users = UserRows() });
            });

            // ===== activity =====

            g.MapGet("/activity", (string from, string to, long? userId, string kind, string module, string q, int? limit) =>
            {
                var (f, t) = Range(from, to);
                var rows = Activity.Query(f, t, userId, kind, module, q, limit ?? 5000);
                return Reply.Ok(new
                {
                    from = f.ToString("yyyy-MM-dd", Inv),
                    to = t.ToString("yyyy-MM-dd", Inv),
                    rows = rows.Select(ActivityDto).ToList(),
                    kinds = ActivityKinds.All.Select(k => new { key = k, label = ActivityKinds.Label(k) }).ToList(),
                    modules = ModuleGroups.Converters.Concat(ModuleGroups.Ai).Concat(ModuleGroups.Tools).Select(m => new { key = m, label = ModuleGroups.Label(m) }).ToList(),
                    limited = rows.Count >= (limit ?? 5000),
                });
            });

            g.MapGet("/activity/export", (string from, string to, long? userId, string kind, string module, string q) =>
            {
                var (f, t) = Range(from, to);
                var rows = Activity.Query(f, t, userId, kind, module, q, 20000);
                var headers = new[] { "Час", "Потребител", "Събитие", "Модул", "Действие", "Подробности", "Код", "мс", "IP" };
                var data = rows.Select(r => (IList<string>)new[]
                {
                    r.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", Inv), r.Username, ActivityKinds.Label(r.Kind),
                    ModuleGroups.Label(r.Module), r.Action, r.Detail, r.Status.ToString(Inv), r.DurationMs.ToString(Inv), r.Ip,
                });
                byte[] bytes = XlsxWriter.Sheet("Активност", headers, data);
                string name = "Активност_" + f.ToString("yyyy-MM-dd", Inv) + "_" + t.ToString("yyyy-MM-dd", Inv) + ".xlsx";
                return Reply.Ok(new { fileName = name, mime = XlsxWriter.Mime, base64 = Convert.ToBase64String(bytes) });
            });

            // ===== sessions =====

            g.MapGet("/sessions", () => Reply.Ok(new { sessions = SessionRows() }));

            g.MapDelete("/sessions/{id:long}", (HttpContext ctx, long id) =>
            {
                var s = AuthSessions.Active().FirstOrDefault(x => x.Id == id);
                AuthSessions.Revoke(id);
                Audit(ctx, "прекратена сесия", s == null ? "#" + id : s.Username + " · " + s.Ip);
                return Reply.Ok(new { sessions = SessionRows() });
            });

            // ===== settings =====

            g.MapGet("/settings", (HttpContext ctx) => Reply.Ok(SettingsDto(ctx)));

            g.MapPut("/settings", (HttpContext ctx, AdminSettingsRequest req) =>
            {
                if (req == null || req.TrialDays < 0 || req.TrialDays > 365)
                    throw new ApiException("Пробният период трябва да е между 0 и 365 дни.", "Настройки");

                // „Вътрешен режим“ — the switch and its months; an older caller
                // sends only the months (0 = off, N = on with N)
                bool access = req.NewAccountAccess ?? (req.NewAccountMonths.HasValue ? req.NewAccountMonths.Value > 0 : CoreSettings.NewAccountAccessEnabled);
                int months = req.NewAccountMonths.HasValue && req.NewAccountMonths.Value > 0 ? req.NewAccountMonths.Value : CoreSettings.NewAccountMonthsSetting;
                if (months < 1 || months > 120)
                    throw new ApiException("Достъпът на новите акаунти трябва да е между 1 и 120 месеца.", "Настройки");
                int filesCount = req.FilesMaxCount ?? CoreSettings.FilesMaxCount;
                int filesMb = req.FilesMaxMb ?? CoreSettings.FilesMaxMb;
                if (filesCount < 0 || filesCount > 1000000 || filesMb < 0 || filesMb > 1000000)
                    throw new ApiException("Лимитите на „Моите файлове“ трябва да са между 0 (без лимит) и 1 000 000.", "Настройки");
                bool filesOn = req.FilesLimitEnabled ?? CoreSettings.FilesLimitEnabled;
                bool beforeFilesOn = CoreSettings.FilesLimitEnabled;

                int beforeDays = CoreSettings.TrialDays;
                bool beforeReg = CoreSettings.RegistrationEnabled;
                bool beforeAccess = CoreSettings.NewAccountAccessEnabled;
                int beforeMonths = CoreSettings.NewAccountMonthsSetting;
                int beforeCount = CoreSettings.FilesMaxCount, beforeMb = CoreSettings.FilesMaxMb;
                CoreSettings.Set(CoreSettings.TrialDaysKey, req.TrialDays.ToString(Inv));
                CoreSettings.Set(CoreSettings.RegistrationKey, req.RegistrationEnabled ? "1" : "0");
                CoreSettings.Set(CoreSettings.NewAccountEnabledKey, access ? "1" : "0");
                CoreSettings.Set(CoreSettings.NewAccountMonthsKey, months.ToString(Inv));
                CoreSettings.Set(CoreSettings.FilesMaxCountKey, filesCount.ToString(Inv));
                CoreSettings.Set(CoreSettings.FilesMaxMbKey, filesMb.ToString(Inv));
                CoreSettings.Set(CoreSettings.FilesLimitEnabledKey, filesOn ? "1" : "0");
                string Mode(bool on, int m) => on ? "вътрешен режим (" + m + " мес. пълен достъп)" : "без автоматичен достъп";
                string Lim(bool on, int c, int mb) => !on ? "изключени"
                    : (c > 0 ? c + " файла" : "без лимит на броя") + " / " + (mb > 0 ? mb + " MB" : "без лимит на MB");
                Audit(ctx, "настройки", "пробен период " + beforeDays + " → " + req.TrialDays + " дни; регистрация " +
                                        (beforeReg ? "вкл." : "изкл.") + " → " + (req.RegistrationEnabled ? "вкл." : "изкл.") +
                                        "; нов акаунт: " + Mode(beforeAccess, beforeMonths) + " → " + Mode(access, months) +
                                        "; лимити на „Моите файлове“: " + Lim(beforeFilesOn, beforeCount, beforeMb) + " → " + Lim(filesOn, filesCount, filesMb));
                return Reply.Ok(SettingsDto(ctx));
            });

            // Тест на изпращането на имейли — to the admin's own address
            // unless another is given. Synchronous (≤ 15 s), so the admin sees
            // the mail server's answer.
            g.MapPost("/settings/test-mail", (HttpContext ctx, AdminTestMailRequest req) =>
            {
                var me = ctx.CurrentUser();
                string to = (req?.To ?? "").Trim();
                if (to.Length == 0) to = me.Email;
                to = Users.CleanEmail(to, true);
                try
                {
                    Mailer.Send(to, "Scheti — пробен имейл", "Пробен имейл от Scheti (" + IntegrationEndpoints.PublicBase(ctx) + ").\n\n" +
                                                            "Щом го получавате, „Забравена парола?“ и напомнянията изпращат имейли.\n\nScheti");
                }
                catch (ApiException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Audit(ctx, "пробен имейл — неуспешен", to + " — " + ex.Message);
                    throw new ApiException("Имейлът не беше изпратен: " + ex.Message, "Имейли");
                }
                Audit(ctx, "пробен имейл", to);
                return Reply.Ok(new { to });
            });

            // ===== „Разни“: the price text and the expiry reminder =====

            g.MapGet("/misc", () => Reply.Ok(MiscDto()));

            // „Изпрати напомнянията сега“ — what the half-hourly run would send
            // (each account once per end date); only with a mail server.
            g.MapPost("/misc/send-reminders", (HttpContext ctx) =>
            {
                if (!Mailer.Configured) throw new ApiException("Изпращането на имейли не е настроено.", "Напомняне");
                int sent = Reminders.SendDue();
                Audit(ctx, "напомняния по имейл", sent + " изпратени");
                return Reply.Ok(new { sent });
            });

            g.MapPut("/misc", (HttpContext ctx, AdminMiscRequest req) =>
            {
                if (req == null) throw new ApiException("Липсват данните.", "Разни");
                string price = System.Text.RegularExpressions.Regex.Replace((req.Price ?? "").Trim(), @"\s+", " ");
                if (price.Length > 200) throw new ApiException("Цената е до 200 знака.", "Разни");
                if (req.ReminderDays < 0 || req.ReminderDays > 90) throw new ApiException("Напомнянето е между 0 (изключено) и 90 дни.", "Разни");
                string beforePrice = CoreSettings.PriceText;
                int beforeDays = CoreSettings.ReminderDays;
                CoreSettings.Set(CoreSettings.PriceTextKey, price.Length == 0 ? null : price);
                CoreSettings.Set(CoreSettings.ReminderDaysKey, req.ReminderDays.ToString(Inv));
                CoreSettings.Set(CoreSettings.ReminderEmailKey, req.ReminderEmail ? "1" : "0");
                Audit(ctx, "разни", "цена „" + beforePrice + "“ → „" + price + "“; напомняне " + beforeDays + " → " + req.ReminderDays + " дни" +
                                    (req.ReminderEmail ? " (и по имейл)" : ""));
                return Reply.Ok(MiscDto());
            });

            g.MapPost("/settings/api-key", (HttpContext ctx) =>
            {
                string key = "sk_scheti_" + Secrets.Token(24);
                CoreSettings.Set(CoreSettings.ApiKeyHashKey, Secrets.Sha256(key));
                CoreSettings.Set(CoreSettings.ApiKeyHintKey, key.Substring(key.Length - 4));
                CoreSettings.Set(CoreSettings.ApiKeyCreatedKey, DateTime.Now.ToString("dd.MM.yyyy HH:mm", Inv));
                Audit(ctx, "нов API ключ", "…" + key.Substring(key.Length - 4) + " (старият спира да работи)");
                return Reply.Ok(new { key, settings = SettingsDto(ctx) });
            });

            g.MapDelete("/settings/api-key", (HttpContext ctx) =>
            {
                CoreSettings.Set(CoreSettings.ApiKeyHashKey, null);
                CoreSettings.Set(CoreSettings.ApiKeyHintKey, null);
                CoreSettings.Set(CoreSettings.ApiKeyCreatedKey, null);
                Audit(ctx, "API ключът е спрян", "");
                return Reply.Ok(SettingsDto(ctx));
            });
        }

        // ===== helpers =====

        private static void Audit(HttpContext ctx, string action, string detail)
        {
            Activity.Log(ActivityKinds.Admin, ctx.CurrentUser(), "", action, detail, 200, 0, AuthSessions.ClientIp(ctx));
        }

        private static UserRecord Require(long id)
        {
            var u = Users.Get(id);
            if (u == null) throw new ApiException("Потребителят не е намерен.", "Потребители", 404);
            return u;
        }

        private static string CheckRole(string role)
        {
            string r = (role ?? "").Trim();
            if (!Roles.IsValid(r)) throw new ApiException("Изберете роля.", "Роля");
            return r;
        }

        private static void SetWindow(UserRecord u, AdminUserRequest req)
        {
            DateTime? from = Formats.ParseIsoDate(req?.ActiveFrom);
            DateTime? to = Formats.ParseIsoDate(req?.ActiveTo);
            if (!string.IsNullOrWhiteSpace(req?.ActiveFrom) && from == null)
                throw new ApiException("Датата „Активен от“ не е валидна.", "Активация");
            if (!string.IsNullOrWhiteSpace(req?.ActiveTo) && to == null)
                throw new ApiException("Датата „Активен до“ не е валидна.", "Активация");
            if (to.HasValue && !from.HasValue)
                throw new ApiException("Посочете и „Активен от“ — „Активен до“ сама не активира акаунта.", "Активация");
            if (from.HasValue && to.HasValue && to.Value < from.Value)
                throw new ApiException("„Активен до“ е преди „Активен от“.", "Активация");
            u.ActiveFrom = from;
            u.ActiveTo = to;
        }

        private static string Window(UserRecord u)
        {
            if (!u.ActiveFrom.HasValue) return "";
            return " · активен " + u.ActiveFrom.Value.ToString("dd.MM.yyyy", Inv) + " – " +
                   (u.ActiveTo.HasValue ? u.ActiveTo.Value.ToString("dd.MM.yyyy", Inv) : "безсрочно");
        }

        private static string Describe(UserRecord u)
        {
            return Roles.Label(u.Role) + Window(u) + (u.Disabled ? " · блокиран" : "");
        }

        private static (DateTime from, DateTime to) Range(string from, string to)
        {
            DateTime t = Formats.ParseIsoDate(to) ?? DateTime.Today;
            DateTime f = Formats.ParseIsoDate(from) ?? t.AddDays(-6);
            if (f > t) { var x = f; f = t; t = x; }
            return (f.Date, t.Date);
        }

        private static string Local(DateTime? utc)
        {
            return utc.HasValue ? utc.Value.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", Inv) : null;
        }

        private static object RoleList()
        {
            return Roles.All.Select(r => new { key = r, label = Roles.Label(r) }).ToList();
        }

        private static object ActivityDto(ActivityRow r)
        {
            return new
            {
                id = r.Id,
                at = Local(r.At),
                userId = r.UserId,
                username = r.Username,
                kind = r.Kind,
                kindLabel = ActivityKinds.Label(r.Kind),
                module = r.Module,
                moduleLabel = ModuleGroups.Label(r.Module),
                action = r.Action,
                detail = r.Detail,
                status = r.Status,
                durationMs = r.DurationMs,
                ip = r.Ip,
            };
        }

        // One account with everything the admin's list shows.
        private sealed class Row
        {
            public UserRecord U;
            public AccessInfo A;
            public Activity.UserStat Stat;
            public int Sessions;
            public (long count, long bytes) Files;
            public int? DaysLeft;     // to the end of the activation window (negative: ended); null = no end
        }

        private static List<Row> Snapshot()
        {
            var stats = Activity.PerUser(30);
            var sessions = AuthSessions.Active().GroupBy(s => s.UserId).ToDictionary(x => x.Key, x => x.Count());
            Dictionary<long, (long, long)> files;
            try { files = Account.ConversionArchive.UsageByUser(); }
            catch { files = new Dictionary<long, (long, long)>(); }   // the list must open even if a schema is odd
            int trialDays = CoreSettings.TrialDays;
            var now = DateTime.Now;
            return Users.List().Select(u =>
            {
                Activity.UserStat st;
                stats.TryGetValue(u.Id, out st);
                int sc;
                sessions.TryGetValue(u.Id, out sc);
                (long, long) f;
                files.TryGetValue(u.Id, out f);
                return new Row
                {
                    U = u,
                    A = Access.Evaluate(u, trialDays, now),
                    Stat = st,
                    Sessions = sc,
                    Files = f,
                    DaysLeft = u.ActiveFrom.HasValue && u.ActiveTo.HasValue ? (int)(u.ActiveTo.Value.Date - now.Date).TotalDays : (int?)null,
                };
            }).ToList();
        }

        internal static List<object> UserRows()
        {
            int reminderDays = CoreSettings.ReminderDays;
            int generalCount = CoreSettings.FilesMaxCount, generalMb = CoreSettings.FilesMaxMb;
            var now = DateTime.Now;
            return Snapshot().Select(x =>
            {
                var u = x.U;
                var a = x.A;
                var st = x.Stat;
                var lim = Account.ConversionArchive.LimitsFor(u);
                return (object)new
                {
                    id = u.Id,
                    username = u.Username,
                    email = u.Email,
                    firstName = u.FirstName,
                    lastName = u.LastName,
                    phone = u.Phone,
                    company = u.Company,
                    eik = u.Eik,
                    role = u.Role,
                    roleLabel = Roles.Label(u.Role),
                    state = a.State,
                    summary = a.Summary,
                    ai = a.Ai,
                    converters = a.Converters,
                    activationActive = a.ActivationActive,
                    disabled = u.Disabled,
                    source = u.Source,
                    externalId = u.ExternalId,
                    note = u.Note,
                    hasPassword = u.HasPassword,
                    activeFrom = Formats.IsoDate(u.ActiveFrom),
                    activeTo = Formats.IsoDate(u.ActiveTo),
                    daysLeft = x.DaysLeft,
                    reminder = Reminders.Dto(Reminders.For(u, a, now, reminderDays)),
                    trialEndsAt = a.TrialEndsAt?.ToString("yyyy-MM-dd'T'HH:mm:ss", Inv),
                    createdAt = Local(u.CreatedAt),
                    lastLoginAt = Local(u.LastLoginAt),
                    lastSeenAt = Local(u.LastSeenAt),
                    lastActivityAt = Local(st?.LastAt),
                    resetRequestedAt = Local(u.ResetRequestedAt),
                    logins30 = st?.Logins ?? 0,
                    imports30 = st?.Imports ?? 0,
                    outputs30 = st?.Outputs ?? 0,
                    denied30 = st?.Denied ?? 0,
                    sessions = x.Sessions,
                    openTabs = Workspaces.CountFor(u.Id),
                    filesMaxCount = u.FilesMaxCount,
                    filesMaxMb = u.FilesMaxMb,
                    filesLimitCount = lim.MaxCount,
                    filesLimitMb = lim.MaxMb,
                    filesCount = x.Files.count,
                    filesBytes = x.Files.bytes,
                };
            }).ToList();
        }

        private static void ApplyProfileAndLimits(UserRecord u, AdminUserRequest req)
        {
            if (req == null) return;
            Users.ApplyProfile(u, new ProfileFields { FirstName = req.FirstName, LastName = req.LastName, Phone = req.Phone, Company = req.Company, Eik = req.Eik });
            if (req.FilesMaxCount.HasValue && (req.FilesMaxCount < 0 || req.FilesMaxCount > 1000000))
                throw new ApiException("Лимитът на файловете е между 0 (без лимит) и 1 000 000.", "Моите файлове");
            if (req.FilesMaxMb.HasValue && (req.FilesMaxMb < 0 || req.FilesMaxMb > 1000000))
                throw new ApiException("Лимитът в MB е между 0 (без лимит) и 1 000 000.", "Моите файлове");
            u.FilesMaxCount = req.FilesMaxCount;
            u.FilesMaxMb = req.FilesMaxMb;
        }

        // The admin's bulk actions on the selected rows. Each account is done on
        // its own; what cannot be done is listed (the admin themself, the last
        // admin, an open-ended window, …) and the rest goes through.
        private static object Bulk(HttpContext ctx, AdminBulkRequest req)
        {
            var me = ctx.CurrentUser();
            var ids = (req?.Ids ?? new List<long>()).Distinct().ToList();
            if (ids.Count == 0) throw new ApiException("Изберете потребители (редове).", "Потребители");
            string action = (req?.Action ?? "").Trim();
            int months = req?.Months ?? 0;
            DateTime? until = Formats.ParseIsoDate(req?.To);
            if (action == "extend" && (months < 1 || months > 120)) throw new ApiException("Изберете срок за удължаване.", "Потребители");
            if (action == "until" && until == null) throw new ApiException("Изберете дата „Активен до“.", "Потребители");
            if (action != "extend" && action != "until" && action != "block" && action != "unblock")
                throw new ApiException("Непознато действие.", "Потребители");

            var today = DateTime.Today;
            var done = new List<string>();
            var skipped = new List<object>();
            foreach (var id in ids)
            {
                var u = Users.Get(id);
                if (u == null) continue;
                string before = Describe(u);
                string why = null;
                switch (action)
                {
                    case "extend":
                        if (u.Role == Roles.Admin) why = "администраторът има достъп винаги";
                        else if (u.ActiveFrom.HasValue && !u.ActiveTo.HasValue && u.ActiveFrom.Value.Date <= today) why = "активацията е безсрочна";
                        else if (u.ActiveFrom.HasValue && u.ActiveTo.HasValue && u.ActiveTo.Value.Date >= today)
                            u.ActiveTo = u.ActiveTo.Value.Date.AddDays(1).AddMonths(months).AddDays(-1);   // continues the running window
                        else
                        {
                            // never activated, or ended: a new window from today
                            u.ActiveFrom = today;
                            u.ActiveTo = today.AddMonths(months).AddDays(-1);
                        }
                        break;
                    case "until":
                        if (u.Role == Roles.Admin) why = "администраторът има достъп винаги";
                        else
                        {
                            // a running window keeps its start; an ended or never-started one starts today
                            bool running = u.ActiveFrom.HasValue && (!u.ActiveTo.HasValue || u.ActiveTo.Value.Date >= today);
                            DateTime from = running ? u.ActiveFrom.Value.Date : today;
                            if (until.Value < from) why = "„Активен до“ е преди „Активен от“ (" + from.ToString("dd.MM.yyyy", Inv) + ")";
                            else
                            {
                                u.ActiveFrom = from;
                                u.ActiveTo = until.Value;
                            }
                        }
                        break;
                    case "block":
                        if (u.Id == me.Id) why = "не можете да блокирате себе си";
                        else if (u.Disabled) why = "вече е блокиран";
                        else if (u.Role == Roles.Admin && Users.CountActiveAdmins() <= 1) why = "последният активен администратор";
                        else u.Disabled = true;
                        break;
                    case "unblock":
                        if (!u.Disabled) why = "не е блокиран";
                        else u.Disabled = false;
                        break;
                }
                if (why != null)
                {
                    skipped.Add(new { id = u.Id, username = u.Username, reason = why });
                    continue;
                }
                Users.Update(u);
                if (action == "block")
                {
                    AuthSessions.RevokeAll(u.Id);
                    Workspaces.DropUser(u.Id);
                }
                done.Add(u.Username);
                Audit(ctx, "промяна на потребител (групово)", u.Username + ": " + before + " → " + Describe(Users.Get(u.Id)));
            }
            return new { changed = done.Count, skipped, users = UserRows() };
        }

        private static string D(DateTime? d) => d.HasValue ? d.Value.ToString("dd.MM.yyyy", Inv) : "";
        private static string Dt(DateTime? utc) => utc.HasValue ? utc.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Inv) : "";

        private static string SourceLabel(string source)
        {
            switch (source)
            {
                case "web": return "регистрация";
                case "admin": return "администратор";
                case "ai-accounting": return "AI Accounting API";
                case "bootstrap": return "първоначален";
                case "desktop": return "desktop ключ";
                default: return source ?? "";
            }
        }

        private static object MiscDto()
        {
            return new
            {
                price = CoreSettings.PriceText,
                reminderDays = CoreSettings.ReminderDays,
                reminderEmail = CoreSettings.ReminderEmail,
                mail = Mailer.Status(),
                supportEmail = Site.SiteInfo.SupportEmail,
            };
        }

        private static List<object> SessionRows()
        {
            return AuthSessions.Active().Select(s => (object)new
            {
                id = s.Id,
                userId = s.UserId,
                username = s.Username,
                role = s.Role,
                roleLabel = Roles.Label(s.Role),
                createdAt = Local(s.CreatedAt),
                lastSeenAt = Local(s.LastSeenAt),
                expiresAt = Local(s.ExpiresAt),
                ip = s.Ip,
                userAgent = s.UserAgent,
                via = s.Via,
                online = DateTime.UtcNow - s.LastSeenAt < TimeSpan.FromMinutes(15),
            }).ToList();
        }

        private static object SettingsDto(HttpContext ctx)
        {
            string hint = CoreSettings.Get(CoreSettings.ApiKeyHintKey, "");
            return new
            {
                trialDays = CoreSettings.TrialDays,
                registrationEnabled = CoreSettings.RegistrationEnabled,
                // what a new account gets now (0 = the role rules) — older callers read this
                newAccountMonths = CoreSettings.NewAccountMonths,
                newAccount = new { enabled = CoreSettings.NewAccountAccessEnabled, months = CoreSettings.NewAccountMonthsSetting },
                files = new { enabled = CoreSettings.FilesLimitEnabled, maxCount = CoreSettings.FilesMaxCount, maxMb = CoreSettings.FilesMaxMb },
                mail = Mailer.Status(),
                apiKey = new
                {
                    configured = CoreSettings.Get(CoreSettings.ApiKeyHashKey, "").Length > 0,
                    hint,
                    createdAt = CoreSettings.Get(CoreSettings.ApiKeyCreatedKey, ""),
                },
                baseUrl = IntegrationEndpoints.PublicBase(ctx),
            };
        }

        private static object Overview()
        {
            var users = Users.List();
            int trialDays = CoreSettings.TrialDays;
            var now = DateTime.Now;
            var access = users.ToDictionary(u => u.Id, u => Access.Evaluate(u, trialDays, now));
            var sessions = AuthSessions.Active();
            var daily = Activity.Daily(30);
            var today = daily.LastOrDefault();
            var perUser = Activity.PerUser(30);

            // What needs the admin's eye: trials and activations about to end,
            // and accounts that keep hitting the browse-only wall. (The site
            // has no message forms any more — people write to the support
            // address, Site/SiteEndpoints.cs.)
            var attention = new List<object>();
            foreach (var u in users.Where(x => !x.Disabled))
            {
                var a = access[u.Id];
                if (u.Role == Roles.Free && a.TrialActive && a.TrialEndsAt.Value - now < TimeSpan.FromDays(2) && !a.ActivationActive)
                    attention.Add(new { userId = u.Id, username = u.Username, level = "warn",
                                        text = "Пробният период свършва на " + a.TrialEndsAt.Value.ToString("dd.MM.yyyy HH:mm", Inv) });
                if (a.ActivationActive && u.ActiveTo.HasValue && (u.ActiveTo.Value.Date - now.Date).TotalDays <= 7)
                    attention.Add(new { userId = u.Id, username = u.Username, level = "warn",
                                        text = "Активацията изтича на " + u.ActiveTo.Value.ToString("dd.MM.yyyy", Inv) });
                Activity.UserStat st;
                if (perUser.TryGetValue(u.Id, out st) && st.Denied > 0 && (a.State == "browse" || a.State == "ai" || a.State == "scheduled"))
                    attention.Add(new { userId = u.Id, username = u.Username, level = "info",
                                        text = st.Denied + " опита за работа без активен достъп (30 дни) — " + a.Summary });
                // „Забравена парола?“ without a mail server — the admin sends a link
                if (u.ResetRequestedAt.HasValue && DateTime.UtcNow - u.ResetRequestedAt.Value < TimeSpan.FromDays(14))
                    attention.Insert(0, new { userId = u.Id, username = u.Username, level = "warn",
                                              text = "Поиска нова парола на " + u.ResetRequestedAt.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Inv) +
                                                     " — изпратете му връзка (картата на потребителя → „Връзка за нова парола“)" +
                                                     (u.Email.Length == 0 ? "; акаунтът няма имейл" : " на " + u.Email) });
            }

            return new
            {
                users = new
                {
                    total = users.Count,
                    admin = users.Count(u => u.Role == Roles.Admin),
                    normal = users.Count(u => u.Role == Roles.Normal),
                    ai = users.Count(u => u.Role == Roles.Ai),
                    free = users.Count(u => u.Role == Roles.Free),
                    disabled = users.Count(u => u.Disabled),
                    // AI Accounting is free for every account, so "access" here
                    // means the converters
                    withAccess = users.Count(u => !u.Disabled && access[u.Id].Converters),
                    browseOnly = users.Count(u => !u.Disabled && !access[u.Id].Converters),
                    newThisWeek = users.Count(u => u.CreatedAt > DateTime.UtcNow.AddDays(-7)),
                    // activation windows (not the admins): running, ending within 30 days, ended within 30 days
                    activated = users.Count(u => !u.Disabled && u.Role != Roles.Admin && access[u.Id].ActivationActive),
                    expiring30 = users.Count(u => !u.Disabled && u.Role != Roles.Admin && access[u.Id].ActivationActive && u.ActiveTo.HasValue &&
                                                  (u.ActiveTo.Value.Date - now.Date).TotalDays <= 30),
                    expired30 = users.Count(u => !u.Disabled && u.Role != Roles.Admin && !access[u.Id].ActivationActive && u.ActiveTo.HasValue &&
                                                 u.ActiveTo.Value.Date < now.Date && (now.Date - u.ActiveTo.Value.Date).TotalDays <= 30),
                    resetRequests = users.Count(u => u.ResetRequestedAt.HasValue && DateTime.UtcNow - u.ResetRequestedAt.Value < TimeSpan.FromDays(14)),
                },
                // the installation's mode, shown on top of the dashboard
                mode = new
                {
                    internalAccess = CoreSettings.NewAccountAccessEnabled,
                    months = CoreSettings.NewAccountMonthsSetting,
                    registration = CoreSettings.RegistrationEnabled,
                    trialDays = trialDays,
                    mailConfigured = Mailer.Configured,
                    price = CoreSettings.PriceText,
                },
                sessions = new
                {
                    active = sessions.Count,
                    online = sessions.Where(s => DateTime.UtcNow - s.LastSeenAt < TimeSpan.FromMinutes(15)).Select(s => s.UserId).Distinct().Count(),
                    guestTabs = Workspaces.GuestCount(),
                },
                today = today == null ? null : new { today.Logins, today.Imports, today.Outputs, today.Denied, today.Users, today.Guests },
                daily = daily.Select(d => new { day = d.Day, logins = d.Logins, imports = d.Imports, outputs = d.Outputs, denied = d.Denied, users = d.Users, guests = d.Guests }).ToList(),
                modules = Activity.Modules(30).Select(m => new
                {
                    // AI Accounting is free; the converters and the tools are the paid side (2026-11-18)
                    module = m.Module, label = ModuleGroups.Label(m.Module), group = ModuleGroups.IsFree(m.Module) ? "ai" : "converters",
                    opens = m.Opens, imports = m.Imports, outputs = m.Outputs, users = m.Users, guests = m.Guests, lastAt = Local(m.LastAt),
                }).ToList(),
                topUsers = perUser.Values
                    .OrderByDescending(s => s.Imports + s.Outputs).ThenByDescending(s => s.LastAt)
                    .Take(10)
                    .Select(s => new
                    {
                        userId = s.UserId, username = s.Username,
                        role = users.FirstOrDefault(u => u.Id == s.UserId)?.Role ?? "",
                        logins = s.Logins, imports = s.Imports, outputs = s.Outputs, denied = s.Denied, lastAt = Local(s.LastAt),
                    }).ToList(),
                attention,
                recent = Activity.Query(DateTime.Today.AddDays(-30), DateTime.Today, null, null, null, null, 25).Select(ActivityDto).ToList(),
            };
        }
    }
}
