using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor.Web.Auth
{
    public static class Roles
    {
        public const string Admin = "admin";
        public const string Normal = "normal";
        public const string Ai = "ai";
        public const string Free = "free";

        public static readonly string[] All = { Admin, Normal, Ai, Free };

        public static bool IsValid(string role) => Array.IndexOf(All, role) >= 0;

        public static string Label(string role)
        {
            switch (role)
            {
                case Admin: return "Администратор";
                case Normal: return "Потребител";
                // the AI Accounting platform's users; the interface calls
                // AI Accounting „Счетоводство Плюс" (2026-11-16)
                case Ai: return "Счетоводство Плюс потребител";
                case Free: return "Безплатен потребител";
                default: return role ?? "";
            }
        }
    }

    // The modules, by the second segment of their API path (/api/{module}/…).
    public static class ModuleGroups
    {
        public static readonly HashSet<string> Ai = new HashSet<string>(StringComparer.Ordinal)
            { "ai-sales", "ai-purchases", "ai-protocols", "microinvest" };

        public static readonly HashSet<string> Converters = new HashSet<string>(StringComparer.Ordinal)
            { "sales", "purchases", "protocols", "foreign" };

        // The tools that are not converters („Сравнение на дневници“): no data
        // schema, no archive. History: open to visitors until 2026-11-17, then
        // free for every signed-in account; since 2026-11-18 part of the PAID
        // access, like the converters (the owner: "diary compare is tied to the
        // paid account") — activation or the trial.
        public static readonly HashSet<string> Tools = new HashSet<string>(StringComparer.Ordinal)
            { "diary-compare" };

        public static bool IsModule(string key) => key != null && (Ai.Contains(key) || Converters.Contains(key) || Tools.Contains(key));

        // Served without an account (ApiPipeline → Guests): AI Accounting only.
        public static bool OpenToVisitors(string key) => key != null && Ai.Contains(key);

        // Free for every account (no activation): AI Accounting only.
        public static bool IsFree(string key) => key != null && Ai.Contains(key);

        // Needs the paid access (activation or the trial): the converters and the tools.
        public static bool IsPaid(string key) => key != null && (Converters.Contains(key) || Tools.Contains(key));

        public static string Label(string key)
        {
            switch (key)
            {
                case "sales": return "Приходи";
                case "purchases": return "Разходи";
                case "protocols": return "Протоколи";
                case "foreign": return "Чуждестранни документи";
                case "ai-sales": return "AI Приходи";
                case "ai-purchases": return "AI Разходи";
                case "ai-protocols": return "AI Протоколи";
                case "microinvest": return "AI → Microinvest";
                case "diary-compare": return "Сравнение на дневници";
                default: return key ?? "";
            }
        }
    }

    // What one account may do right now.
    //
    // The AI Accounting conversions are free for everybody — visitors without
    // an account included (Infrastructure/Guests) — so every account that is
    // not blocked may use them. The rules below are about the four converters:
    //
    //   admin  — everything, plus the admin panel.
    //   normal — the converters while the activation window (from – to, set by
    //            the admin) covers today; otherwise browse only.
    //   free   — the converters during the trial (the admin's „пробен период" in
    //            days, counted from registration or from the last trial restart)
    //            or while an activation window covers today; otherwise browse.
    //   ai     — the converters only while an activation window covers today.
    //
    // "Browse" means: every page opens and every GET answers, but anything that
    // imports, converts, generates or saves is refused by the server.
    public sealed class AccessInfo
    {
        public string Role;
        public bool IsAdmin;
        public bool Ai;                 // may use the AI Accounting modules
        public bool Converters;         // may use the four converters
        public bool ActivationActive;
        public bool TrialActive;
        public DateTime? TrialEndsAt;   // local time, free accounts only
        public DateTime? ActiveFrom;
        public DateTime? ActiveTo;
        public string State;            // admin | active | trial | ai | scheduled | browse | disabled
        public string Summary;          // one line for the top bar and the admin's list
    }

    public static class Access
    {
        private static readonly CultureInfo Bg = CultureInfo.GetCultureInfo("bg-BG");

        private static string D(DateTime d) => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        public static AccessInfo Evaluate(UserRecord u)
        {
            return Evaluate(u, CoreSettings.TrialDays, DateTime.Now);
        }

        public static AccessInfo Evaluate(UserRecord u, int trialDays, DateTime nowLocal)
        {
            var a = new AccessInfo { Role = u.Role, ActiveFrom = u.ActiveFrom, ActiveTo = u.ActiveTo };
            DateTime today = nowLocal.Date;

            a.ActivationActive = u.ActiveFrom.HasValue && today >= u.ActiveFrom.Value.Date &&
                                 (!u.ActiveTo.HasValue || today <= u.ActiveTo.Value.Date);
            bool scheduled = u.ActiveFrom.HasValue && today < u.ActiveFrom.Value.Date;

            if (u.Role == Roles.Free)
            {
                a.TrialEndsAt = u.TrialStartedAt.ToLocalTime().AddDays(trialDays);
                a.TrialActive = nowLocal < a.TrialEndsAt.Value;
            }

            if (u.Disabled)
            {
                a.State = "disabled";
                a.Summary = "Блокиран";
                return a;
            }

            // AI Accounting: free for every account that is not blocked.
            a.Ai = true;

            switch (u.Role)
            {
                case Roles.Admin:
                    a.IsAdmin = a.Converters = true;
                    a.State = "admin";
                    a.Summary = "Администратор — пълен достъп";
                    break;

                case Roles.Ai:
                    a.Converters = a.ActivationActive;
                    a.State = a.ActivationActive ? "active" : "ai";
                    a.Summary = a.ActivationActive
                        ? "Счетоводство Плюс + конвертори " + Window(u)
                        : "Счетоводство Плюс — свободно; конвертори — само преглед";
                    break;

                case Roles.Free:
                    a.Converters = a.TrialActive || a.ActivationActive;
                    if (a.ActivationActive) { a.State = "active"; a.Summary = "Активен " + Window(u); }
                    else if (a.TrialActive) { a.State = "trial"; a.Summary = "Пробен период до " + a.TrialEndsAt.Value.ToString("dd.MM.yyyy HH:mm", Bg); }
                    else { a.State = "browse"; a.Summary = "Пробният период изтече — конверторите са само за преглед"; }
                    break;

                default: // normal
                    a.Converters = a.ActivationActive;
                    if (a.ActivationActive) { a.State = "active"; a.Summary = "Активен " + Window(u); }
                    else if (scheduled) { a.State = "scheduled"; a.Summary = "Активира се на " + D(u.ActiveFrom.Value) + " — дотогава конверторите са само за преглед"; }
                    else if (u.ActiveTo.HasValue && u.ActiveTo.Value.Date < today) { a.State = "browse"; a.Summary = "Активацията изтече на " + D(u.ActiveTo.Value) + " — конверторите са само за преглед"; }
                    else { a.State = "browse"; a.Summary = "Неактивиран — конверторите са само за преглед"; }
                    break;
            }
            return a;
        }

        private static string Window(UserRecord u)
        {
            return u.ActiveTo.HasValue ? "до " + D(u.ActiveTo.Value) : "(безсрочно)";
        }

        // a.Converters is the paid access — it covers the tools too (2026-11-18).
        public static bool CanUse(AccessInfo a, string module)
        {
            if (a == null || a.State == "disabled") return false;
            if (ModuleGroups.IsFree(module)) return a.Ai;
            if (ModuleGroups.IsPaid(module)) return a.Converters;
            return true;
        }

        public static string DeniedText(AccessInfo a, string module)
        {
            string what = ModuleGroups.Label(module);
            string support = Site.SiteInfo.SupportEmail;
            switch (a?.State)
            {
                case "browse" when a.Role == Roles.Free:
                    return "Пробният период изтече. Модулът „" + what + "“ е достъпен само за преглед — за активиране на акаунта пишете на " + support + ".";
                case "scheduled":
                    return "Акаунтът се активира на " + D(a.ActiveFrom.Value) + ". Дотогава модулът „" + what + "“ е само за преглед.";
                case "ai":
                    return "С акаунт „Счетоводство Плюс потребител“ модулът „" + what + "“ е достъпен само за преглед. За пълен достъп пишете на " + support + ".";
                default:
                    return "Акаунтът не е активен. Модулът „" + what + "“ е достъпен само за преглед — за активиране пишете на " + support + ".";
            }
        }
    }
}
