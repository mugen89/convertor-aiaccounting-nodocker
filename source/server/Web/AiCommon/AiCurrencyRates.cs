using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;
using SchetiSalesConvertor.Web.Rates;

namespace SchetiSalesConvertor.Web.AiCommon
{
    // A document's currency and the rate it takes from the installation's
    // exchange rates (Web/Rates) — what „Приходи" (AiSales/AiSalesCurrency,
    // 2026-12-06) and „Разходи" (AiPurchases/AiPurchasesCurrency, 2026-12-15)
    // have in common. Their exports have one of the two amounts each: the first
    // the euro one, the second the one in the invoice's currency. In both the
    // currency is col T and the document date col E.
    internal static class AiCurrencyRates
    {
        // The rate for a day: the lev's is fixed by law and needs no table, the
        // others' is in the table in force on the day (Published: on a Sunday,
        // Friday's). PerEuro stays null when there is none.
        public static void Find(AiAccountingCurrency c, DateTime day)
        {
            c.Day = day.Date;
            if (c.Code == Currencies.Lev)
            {
                c.PerEuro = Currencies.LevaPerEuro;
                c.Published = c.Day;
                return;
            }
            var rate = Currencies.IsCode(c.Code) ? RateStore.Instance.Find(c.Code, c.Day.Value) : null;
            if (rate == null) return;
            c.PerEuro = rate.PerEuro;
            c.Published = rate.Published;
        }

        // What is wrong with the currency of a document not in euro, or null:
        // its lines disagree or name something that is no currency (inCells —
        // the problem is in col T itself), it has no date, or there is no rate
        // for the day. option: the switch that asks for one currency, as the
        // page names it; null when nothing has to be switched on for it.
        // everKnown: the codes the tables have had — read once for a file, only
        // when a message needs them.
        public static string Problem(AiAccountingCurrency c, string option, ref HashSet<string> everKnown, out bool inCells)
        {
            inCells = true;
            if (c.Code == null)
                return "Редовете на документа са в различни валути (кол. T) — "
                     + (option == null ? "трябва да е една валута за документ." : "„" + option + "“ изисква една валута за документ.");
            if (c.Code != Currencies.Lev && !Currencies.IsCode(c.Code))
                return "Непозната валута „" + c.Raw + "“ (кол. T) — очаква се код от три латински букви, например USD.";

            inCells = false;
            if (c.Day == null)
                return "Няма дата на документа (кол. E) — курсът на " + c.Code + " не може да се определи.";
            return c.PerEuro == null ? NoRate(c, ref everKnown) : null;
        }

        // "Няма курс на GBP към 03.01.2025 (изтеглените курсове започват от
        // 01.01.2026) — …": why, so the user knows whether another day helps
        // or the administrator has to download.
        private static string NoRate(AiAccountingCurrency c, ref HashSet<string> everKnown)
        {
            var store = RateStore.Instance;
            DateTime day = c.Day.Value;
            DateTime? first = store.FirstDay(), last = store.LastDay();
            string why;
            if (first == null)
                why = "курсовете още не са изтеглени — Администрация → Валутни курсове";
            else if (day < first.Value)
                why = "изтеглените курсове започват от " + Date(first.Value);
            else if (day > last.Value)
                why = "последният изтеглен ден е " + Date(last.Value);
            else if (!store.Knows(day))
                why = "денят не е изтеглен — Администрация → Валутни курсове";
            else
            {
                if (everKnown == null)
                    everKnown = new HashSet<string>(store.CurrencyList().Select(p => p.Key), StringComparer.Ordinal);
                why = everKnown.Contains(c.Code) ? "валутата липсва в таблицата за този ден" : "валутата я няма в таблиците с курсове";
            }
            return "Няма курс на " + c.Code + " към " + Date(day) + " (" + why + ") — изберете друга дата с «Курс към дата…».";
        }

        // «Курс към дата…»: the day the page sends (yyyy-MM-dd); null = back to
        // each document's own date.
        public static DateTime? PickedDay(string raw, string dialogTitle)
        {
            string text = (raw ?? "").Trim();
            if (text.Length == 0) return null;
            DateTime day;
            if (!DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                throw new ApiException("Невалидна дата.", dialogTitle);
            if (day.Date > RatesService.Today)
                throw new ApiException("За бъдеща дата няма курс — изберете днешна или по-ранна дата.", dialogTitle);
            if (day.Year < 2000)
                throw new ApiException("Изберете дата след 01.01.2000.", dialogTitle);
            return day.Date;
        }

        // ----- the documents grid: four columns after „Общо" -----

        public static GridColumnDto[] Columns()
        {
            return new[]
            {
                AiGrid.Col("cur", "Валута", "center"),
                AiGrid.Col("rday", "Курс към", "center"),
                AiGrid.Col("rate", "Курс за 1 €", "right"),
                AiGrid.Col("curamt", "Във валута", "right"),
            };
        }

        // Their cells. x.cur marks a document in another currency («Курс към
        // дата…» counts them), x.rateNote is the tooltip of the day and the rate.
        // picked: the day the user chose for this document, if any.
        public static void Cells(AiAccountingCurrency c, bool foreign, DateTime? picked, string rawDocDate,
                                 Dictionary<string, object> v, Dictionary<string, double?> k, Dictionary<string, object> x)
        {
            v["cur"] = c == null ? "" : c.Code ?? "различни";
            v["rday"] = foreign && c.Day != null ? Date(c.Day.Value) + (picked != null ? " ✎" : "") : "";
            v["rate"] = c?.PerEuro != null ? Rate(c.PerEuro.Value) : foreign ? "—" : "";
            v["curamt"] = c?.Amount != null ? c.Amount.Value.ToString("0.00", Formats.BG) : "";
            k["rday"] = foreign ? Formats.DateKey(c.Day) : null;
            k["rate"] = c?.PerEuro != null ? (double)c.PerEuro.Value : (double?)null;
            k["curamt"] = c?.Amount != null ? (double)c.Amount.Value : (double?)null;
            if (!foreign) return;

            x["cur"] = true;
            var note = new List<string>();
            if (picked != null)
            {
                DateTime? own = AiAccParse.Date(rawDocDate);
                note.Add("Избрана дата за курса" + (own != null ? " (датата на документа е " + Date(own.Value) + ")" : ""));
            }
            if (c.Published != null && c.Day != null && c.Published.Value != c.Day.Value)
                note.Add("Курсът е от таблицата на " + Date(c.Published.Value));
            if (c.Code == Currencies.Lev)
                note.Add("Фиксиран курс на лева: " + Rate(Currencies.LevaPerEuro) + " за 1 €");
            if (note.Count > 0) x["rateNote"] = string.Join(" · ", note);
        }

        private static string Date(DateTime day)
        {
            return day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }

        // The rate as the tables print it: four decimals at least, up to ten.
        private static string Rate(decimal perEuro)
        {
            return perEuro.ToString("0.0000######", Formats.BG);
        }
    }
}
