using System;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Auth
{
    // One line the signed-in user sees under the top bar (and in „Моят акаунт“)
    // when their access is about to end:
    //
    //   expiry  — an activation window that ends within the admin's N days
    //             („Разни“ → Напомняне, 7 by default; 0 = no reminders);
    //   expired — the window ended up to 30 days ago and nothing else gives
    //             access (no trial, no new window scheduled);
    //   trial   — a free account's trial ends within a day.
    //
    // Payments happen outside the app: the admin issues the invoice elsewhere
    // and moves „Активен до“ by hand, so the reminder only tells the user when
    // and whom to write to (with the admin's price text, if set).
    public sealed class ReminderInfo
    {
        public string Kind;      // expiry | expired | trial
        public string EndsOn;    // yyyy-MM-dd; trial: yyyy-MM-ddTHH:mm:ss
        public int DaysLeft;     // expiry: 0 = today is the last day; expired: days since the end
        public string Text;
    }

    public static class Reminders
    {
        public const int ExpiredShownDays = 30;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string D(DateTime d) => d.ToString("dd.MM.yyyy", Inv);

        public static ReminderInfo For(UserRecord u)
        {
            return For(u, Access.Evaluate(u), DateTime.Now, CoreSettings.ReminderDays);
        }

        public static ReminderInfo For(UserRecord u, AccessInfo a, DateTime nowLocal, int reminderDays)
        {
            if (u == null || a == null || u.Disabled || a.IsAdmin || reminderDays <= 0) return null;
            DateTime today = nowLocal.Date;

            if (a.ActivationActive && u.ActiveTo.HasValue)
            {
                int left = (int)(u.ActiveTo.Value.Date - today).TotalDays;
                if (left < 0 || left > reminderDays) return null;
                string when = left == 0 ? "изтича днес, " + D(u.ActiveTo.Value)
                            : left == 1 ? "изтича утре, " + D(u.ActiveTo.Value)
                            : "изтича на " + D(u.ActiveTo.Value) + " — след " + left + " дни";
                return new ReminderInfo
                {
                    Kind = "expiry",
                    EndsOn = Formats.IsoDate(u.ActiveTo),
                    DaysLeft = left,
                    Text = "Абонаментът Ви " + when + ".",
                };
            }

            if (!a.ActivationActive && !a.TrialActive && a.State == "browse" && u.ActiveTo.HasValue && u.ActiveTo.Value.Date < today)
            {
                int since = (int)(today - u.ActiveTo.Value.Date).TotalDays;
                if (since > ExpiredShownDays) return null;
                return new ReminderInfo
                {
                    Kind = "expired",
                    EndsOn = Formats.IsoDate(u.ActiveTo),
                    DaysLeft = -since,
                    Text = "Абонаментът Ви изтече на " + D(u.ActiveTo.Value) + " — конверторите и сравнението на дневници са само за преглед.",
                };
            }

            if (u.Role == Roles.Free && a.TrialActive && !a.ActivationActive && a.TrialEndsAt.HasValue &&
                a.TrialEndsAt.Value - nowLocal <= TimeSpan.FromDays(1))
            {
                return new ReminderInfo
                {
                    Kind = "trial",
                    EndsOn = a.TrialEndsAt.Value.ToString("yyyy-MM-dd'T'HH:mm:ss", Inv),
                    DaysLeft = 0,
                    Text = "Пробният период свършва на " + D(a.TrialEndsAt.Value) + " в " + a.TrialEndsAt.Value.ToString("HH:mm", Inv) + ".",
                };
            }
            return null;
        }

        public static object Dto(ReminderInfo r)
        {
            if (r == null) return null;
            return new { kind = r.Kind, endsOn = r.EndsOn, daysLeft = r.DaysLeft, text = r.Text };
        }

        // ===== the e-mail (housekeeping, every 30 minutes) =====
        //
        // Once per end date: users.reminder_sent_for remembers the date the
        // e-mail went out for, so a moved „Активен до“ gets its own reminder.
        public static int SendDue()
        {
            if (!Mailer.Configured || !CoreSettings.ReminderEmail) return 0;
            int days = CoreSettings.ReminderDays;
            if (days <= 0) return 0;

            int sent = 0;
            var now = DateTime.Now;
            int trialDays = CoreSettings.TrialDays;
            foreach (var u in Users.List().Where(x => !x.Disabled && x.Role != Roles.Admin && x.Email.Length > 0 && x.ActiveTo.HasValue))
            {
                var a = Access.Evaluate(u, trialDays, now);
                var r = For(u, a, now, days);
                if (r == null || r.Kind != "expiry") continue;
                if (u.ReminderSentFor.HasValue && u.ReminderSentFor.Value.Date == u.ActiveTo.Value.Date) continue;

                Users.MarkReminderSent(u.Id, u.ActiveTo.Value);
                string price = CoreSettings.PriceText;
                string body =
                    "Здравейте" + (u.FirstName.Length > 0 ? ", " + u.FirstName : "") + ",\n\n" +
                    r.Text + "\n" +
                    "След тази дата конверторите за импорт от Excel и TXT и сравнението на дневници остават достъпни само за преглед; " +
                    "обработката на файлове от AI Accounting остава свободна.\n\n" +
                    (price.Length > 0 ? "Цена за подновяване: " + price + ".\n" : "") +
                    "За подновяване отговорете на това писмо или пишете на " + Site.SiteInfo.SupportEmail + ".\n\n" +
                    "Акаунт: " + u.Username + "\n\n" +
                    "Scheti";
                Mailer.Queue(u.Email, "Scheti — абонаментът Ви изтича на " + D(u.ActiveTo.Value), body, "напомняне за изтичане", u);
                sent++;
            }
            return sent;
        }
    }
}
