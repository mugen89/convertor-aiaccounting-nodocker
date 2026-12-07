using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Rates
{
    public sealed class AdminRatesRequest
    {
        public string From { get; set; }   // yyyy-MM-dd
        public bool Auto { get; set; }
        public string Time { get; set; }   // HH:mm
    }

    // /api/rates — „Валутни курсове" for every signed-in account (the page and
    // its export, like the spin-off's window); /api/admin/rates — the admin's
    // tab (the pipeline lets only admins through /api/admin).
    public static class RatesEndpoints
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const string Title = "Валутни курсове";

        // Under a day or a period that has days before the euro (2026-12-07).
        private const string LevaNote = "До 31.12.2025 курсовете са в лева (BGN), както ги е обявила БНБ.";

        public static void MapRates(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/rates");

            g.MapGet("/info", () => Reply.Ok(Info()));

            // view: day (every currency on a date) | currency (one currency, every
            // day) | 3m (three months back from its last day) | 3cm (three
            // calendar months up to it)
            g.MapGet("/view", (string view, string date, string code) => Reply.Ok(Dto(Build(view, date, code))));

            g.MapGet("/export", (string view, string date, string code) =>
            {
                var v = Build(view, date, code);
                if (v.Lines.Count == 0) throw new ApiException("Няма курсове за записване.", Title);
                var notes = new List<string>();
                if (v.Note.Length > 0) notes.Add(v.Note);
                notes.Add("Източник: " + RatesService.Source.Name + " — до 31.12.2025 курсовете на лева, от 2026 г. референтните курсове на ЕЦБ. " +
                          "Записано на " + RatesService.Now.ToString("dd.MM.yyyy HH:mm", Inv) + " от Scheti.");
                if (v.Lines.Any(l => l.InLeva))
                    notes.Add("„Лева (BGN)“ са левовете за посочените „Единици“ валута. „За 1 лев“ е обратният курс на БНБ — колко единици валута е един лев.");
                if (v.Lines.Any(l => !l.InLeva))
                    notes.Add("„За 1 евро“ са единиците валута за едно евро. „Евро за единица“ е обратното.");
                notes.Add("В почивни дни важи последният публикуван курс („Курс от“).");
                byte[] bytes = RatesWorkbook.Build(v.Title, notes, v.Lines);
                return Reply.Ok(new { fileName = v.FileName + ".xlsx", mime = RatesWorkbook.Mime, base64 = Convert.ToBase64String(bytes) });
            });
        }

        public static void MapRatesAdmin(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/admin/rates");

            g.MapGet("", () => Reply.Ok(RatesService.Dto()));

            g.MapPut("", (HttpContext ctx, AdminRatesRequest req) =>
            {
                if (req == null) throw new ApiException("Липсват данните.", Title);
                DateTime from;
                if (!DateTime.TryParseExact((req.From ?? "").Trim(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out from))
                    throw new ApiException("Въведете началната дата.", Title);
                if (from < RateCalendar.Earliest || from > RatesService.Today)
                    throw new ApiException("Началната дата е между " + RateCalendar.Earliest.ToString("dd.MM.yyyy", Inv) + " и днес.", Title);
                TimeSpan time;
                if (!TimeSpan.TryParseExact((req.Time ?? "").Trim(), @"hh\:mm", Inv, out time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
                    throw new ApiException("Часът на ежедневното обновяване е във вида 05:00.", Title);

                string before = Describe(RatesService.From, RatesService.Auto, RatesService.Time);
                RatesService.Save(from, req.Auto, time);
                Audit(ctx, "валутни курсове — настройки", before + " → " + Describe(from, req.Auto, time));
                return Reply.Ok(RatesService.Dto());
            });

            // „Пълно изтегляне": from the starting date until today, every day
            // that is not there; in the background — the page asks how far it is.
            g.MapPost("/pull", (HttpContext ctx) =>
            {
                if (!RatesService.StartFull())
                    throw new ApiException("Изтеглянето вече върви — изчакайте го или го спрете.", Title);
                Audit(ctx, "валутни курсове — пълно изтегляне", "от " + RatesService.From.ToString("dd.MM.yyyy", Inv));
                return Reply.Ok(RatesService.Dto());
            });

            g.MapPost("/stop", (HttpContext ctx) =>
            {
                bool running = RatesService.IsRunning;
                RatesService.Stop();
                if (running) Audit(ctx, "валутни курсове — спряно изтегляне", "");
                return Reply.Ok(RatesService.Dto());
            });
        }

        private static string Describe(DateTime from, bool auto, TimeSpan time)
        {
            return "от " + from.ToString("dd.MM.yyyy", Inv) + ", ежедневно " + (auto ? "в " + time.ToString(@"hh\:mm", Inv) : "изключено");
        }

        private static void Audit(HttpContext ctx, string action, string detail)
        {
            Activity.Log(ActivityKinds.Admin, ctx.CurrentUser(), "", action, detail, 200, 0, AuthSessions.ClientIp(ctx));
        }

        // ----- the page -----

        private static object Info()
        {
            var store = RateStore.Instance;
            return new
            {
                source = RatesService.Source.Name,
                today = RatesService.Today.ToString("yyyy-MM-dd", Inv),
                first = store.FirstDay()?.ToString("yyyy-MM-dd", Inv),
                last = store.LastDay()?.ToString("yyyy-MM-dd", Inv),
                days = store.DayCount,
                daysText = RateCalendar.DaysText(RateCalendar.Ranges(store.Days())),
                currencies = store.CurrencyList().Select(c => new { code = c.Key, name = c.Value }).ToList(),
            };
        }

        private sealed class RateViewResult
        {
            public string Title;
            public string Note = "";
            public string FileName;
            public IReadOnlyList<RateLine> Lines = new List<RateLine>();
        }

        private static RateViewResult Build(string view, string date, string code)
        {
            var store = RateStore.Instance;
            view = (view ?? "day").Trim().ToLowerInvariant();
            var v = new RateViewResult();

            if (view == "day")
            {
                DateTime day;
                if (!DateTime.TryParseExact((date ?? "").Trim(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out day))
                    day = store.LastDay() ?? RatesService.Today;
                DateTime? published = store.TableOf(day);
                v.Title = "Валутни курсове за " + day.ToString("dd.MM.yyyy", Inv);
                v.FileName = "Курсове " + day.ToString("dd.MM.yyyy", Inv);
                v.Lines = store.RatesOf(day);
                v.Note = published == null ? "За този ден няма изтеглен курс."
                       : published.Value != day.Date ? "Важи курсът от " + published.Value.ToString("dd.MM.yyyy", Inv) + "."
                       : "";
                if (v.Lines.Any(l => l.InLeva)) v.Note = (v.Note + " " + LevaNote).Trim();
                return v;
            }

            if (view != "currency" && view != "3m" && view != "3cm")
                throw new ApiException("Непознат изглед на курсовете.", Title);
            string c = Currencies.Normalise(code);
            if (!Currencies.IsCode(c)) throw new ApiException("Изберете валута.", Title);

            string name = store.CurrencyList().Where(x => x.Key == c).Select(x => x.Value).FirstOrDefault() ?? "";
            v.Title = "Валутни курсове – " + c + (name.Length > 0 ? " (" + name + ")" : "");
            DayRange? span = store.SpanOf(c);
            if (span == null)
            {
                v.FileName = "Курсове " + c;
                v.Note = "Няма изтеглени курсове за " + c + ".";
                return v;
            }

            var period = RateCalendar.PeriodOf(view, span.Value.From, span.Value.To);
            v.Lines = store.History(c, period.From, period.To);
            string dates = period.From.ToString("dd.MM.yyyy", Inv) + " – " + period.To.ToString("dd.MM.yyyy", Inv);
            string all = period.Days == 1 ? "1 ден" : period.Days + " дни";
            v.Note = dates + ": " + (v.Lines.Count == period.Days ? all : v.Lines.Count + " от " + all)
                   + (view == "3m" ? ", 3 месеца назад от последния курс." : view == "3cm" ? ", 3 календарни месеца до последния курс." : ".")
                   + (v.Lines.Any(l => l.InLeva) ? " " + LevaNote : "");
            v.FileName = "Курсове " + c + " " + period.From.ToString("dd.MM.yyyy", Inv) + "-" + period.To.ToString("dd.MM.yyyy", Inv);
            return v;
        }

        private static object Dto(RateViewResult v)
        {
            return new
            {
                title = v.Title,
                note = v.Note,
                fileName = v.FileName,
                // each line in its table's terms: since 2026 for one euro; before
                // it in leva, БНБ's numbers as published (the other pair null)
                lines = v.Lines.Select(l => new
                {
                    day = l.Day.ToString("yyyy-MM-dd", Inv),
                    code = l.Code,
                    name = l.Name,
                    @base = l.Base,
                    perEuro = l.InLeva ? (decimal?)null : l.Rate,
                    euroPer = l.InLeva ? (decimal?)null : Math.Round(1m / l.Rate, 10),
                    units = l.InLeva ? l.Units : (decimal?)null,
                    leva = l.InLeva ? l.Rate : (decimal?)null,
                    perLev = l.InLeva ? l.Reverse : (decimal?)null,
                    published = l.Published.ToString("yyyy-MM-dd", Inv),
                }).ToList(),
            };
        }
    }
}
