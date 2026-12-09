using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SchetiSalesConvertor.Web.Rates
{
    // Exchange rates (2026-12-06, the owner: gather the exchange rates and keep
    // them, "similar to the microinvest spinoff"; an admin panel for it, a daily
    // update, an export for the users — the AI Accounting sales conversion will
    // need the amounts in the original currency, which its file does not have).
    //
    // The engine is the Microinvest spin-off's (Microinvest SpinOff/src/
    // MicroinvestConvert.Core/Exchange, 1.2.0–1.2.2): the same calendar and the
    // same updater. Brought over in this project's style and kept to C# 12 /
    // .NET 8 (no Lock type), because the live installation runs .NET 8. The
    // store is PostgreSQL (core schema, RateStore) instead of the spin-off's
    // SQLite. The tables come from БНБ's own site since 2026-12-07 (BnbSource):
    // the rates of БНБ, since 2026 the ECB's reference rates of the euro.
    //
    // What a rate is: units of the currency for ONE euro, as the ECB publishes it
    // (USD 1.1648 on a day). AI Accounting converts by DIVIDING by it on the date
    // of the document (the spin-off checked three real exports to the cent).

    // Currency codes. The books are in euro.
    public static class Currencies
    {
        public const string Euro = "EUR";
        public const string Lev = "BGN";

        // Leva for one euro, fixed by law: needs no table.
        public const decimal LevaPerEuro = 1.95583m;

        public static string Normalise(string currency)
        {
            string c = (currency ?? "").Trim().ToUpperInvariant();
            switch (c)
            {
                case "": return "";
                case "EUR": case "EURO": case "ЕВРО": case "€": return Euro;
                case "BGN": case "ЛВ": case "ЛВ.": case "ЛЕВ": case "ЛЕВА": return Lev;
                default: return c;
            }
        }

        // Three Latin capitals, as the tables have them.
        public static bool IsCode(string text)
        {
            if (text == null || text.Length != 3) return false;
            foreach (char ch in text)
                if (ch < 'A' || ch > 'Z') return false;
            return true;
        }
    }

    // The official rate of a currency on a day.
    //   Day       — the day it was asked for;
    //   Published — the day of the table it is from (on a Sunday: Friday);
    //   PerEuro   — units of the currency for one euro.
    public sealed record ExchangeRate(string Currency, DateTime Day, DateTime Published, decimal PerEuro);

    // One currency of a table, with the source's numbers.
    //   Units   — how many units of it the rate is for;
    //   Rate    — in a table in euro: units of the currency for one euro; in a
    //             table in leva (before 2026): leva for the units;
    //   Reverse — the same the other way round, rounded by the source, so
    //             nothing is calculated with it.
    public sealed record RateRow(string Code, string Name, decimal Units, decimal Rate, decimal Reverse)
    {
        public decimal PerEuro(string tableCurrency)
        {
            return tableCurrency == Currencies.Euro ? Rate : Currencies.LevaPerEuro * Units / Rate;
        }
    }

    // The rates published on one day: Date is the day the table itself says it
    // is for; Currency EUR since 01.01.2026, BGN before.
    public sealed record RateTable(DateTime Date, string Currency, IReadOnlyList<RateRow> Rows);

    public enum RateFailure
    {
        NoInternet,   // the server has no network
        SiteDown,     // the site does not answer
        BadPage,      // it answers with something that is not its table
    }

    // Why rates could not be taken — in words for the admin.
    public sealed class RateException : Exception
    {
        public RateFailure Failure { get; }

        public RateException(RateFailure failure, string message, Exception inner = null) : base(message, inner)
        {
            Failure = failure;
        }
    }

    // A place on the internet with the table of any day. The table in force on
    // a day may be an earlier one — on weekends and holidays, or before the
    // day's is published; its own date says which.
    public interface IRateSource
    {
        string Name { get; }
        Task<RateTable> GetAsync(DateTime day, CancellationToken cancel);
    }

    // Where the tables are kept.
    public interface IRateStore
    {
        // The days whose table is known for good.
        IReadOnlySet<DateTime> Days();

        // The table a day takes its rates from; null when it is not known.
        DateTime? TableOf(DateTime day);

        // The newest table; null when there is none.
        DateTime? Latest();

        // tables: new or again; days: every day that became known, with the
        // date of its table.
        void Save(IReadOnlyCollection<RateTable> tables, IReadOnlyDictionary<DateTime, DateTime> days);
    }

    // Days one after the other, both ends included.
    public readonly record struct DayRange(DateTime From, DateTime To)
    {
        public int Days => (To - From).Days + 1;
    }

    // Which days have to be asked for, and which answers are for good.
    public static class RateCalendar
    {
        // The source's tables are read from here on.
        public static readonly DateTime Earliest = new DateTime(2000, 1, 1);

        public static bool IsWeekend(DateTime day)
        {
            return day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday;
        }

        public static IEnumerable<DateTime> Days(DateTime from, DateTime to)
        {
            for (var day = from.Date; day <= to.Date; day = day.AddDays(1)) yield return day;
        }

        // The days to ask the source for, so that all of `wanted` become known.
        // No table is published on a weekend: a Saturday and a Sunday have the
        // one of the day before them, and are asked for only when that day is
        // neither known nor wanted.
        public static List<DateTime> ToAsk(IReadOnlySet<DateTime> wanted, IReadOnlySet<DateTime> known)
        {
            return wanted
                .Where(day => !known.Contains(day))
                .Where(day => !IsWeekend(day) || !(known.Contains(day.AddDays(-1)) || wanted.Contains(day.AddDays(-1))))
                .OrderBy(day => day)
                .ToList();
        }

        // Will the answer for a day stay? A table of an earlier day is the last
        // word only when there is a later one already — then the day has none of
        // its own — or on a weekend after its Friday. Otherwise the day's own
        // table may still be coming.
        //   day       — the day asked for;
        //   published — the date of the table it got;
        //   latest    — the newest table there is.
        public static bool IsFinal(DateTime day, DateTime published, DateTime latest)
        {
            return published == day || day <= latest || (IsWeekend(day) && published == FridayBefore(day));
        }

        private static DateTime FridayBefore(DateTime weekend)
        {
            return weekend.AddDays(weekend.DayOfWeek == DayOfWeek.Saturday ? -1 : -2);
        }

        // The days as a few periods.
        public static IReadOnlyList<DayRange> Ranges(IEnumerable<DateTime> days)
        {
            var ranges = new List<DayRange>();
            foreach (var day in days.Distinct().OrderBy(d => d))
            {
                if (ranges.Count > 0 && ranges[ranges.Count - 1].To.AddDays(1) == day)
                    ranges[ranges.Count - 1] = ranges[ranges.Count - 1] with { To = day };
                else
                    ranges.Add(new DayRange(day, day));
            }
            return ranges;
        }

        // The days of a currency that a view shows, ending with the last day
        // there is a rate for: with 23.11.2026 three calendar months are from
        // 01.09.2026 (the spin-off's „Валутни курсове", 1.2.2).
        public static DayRange PeriodOf(string view, DateTime first, DateTime last)
        {
            switch (view)
            {
                case "3m": return new DayRange(last.Date.AddMonths(-3), last.Date);
                case "3cm": return new DayRange(new DateTime(last.Year, last.Month, 1).AddMonths(-2), last.Date);
                default: return new DayRange(first.Date, last.Date);
            }
        }

        public static string Text(DayRange range)
        {
            return range.Days == 1
                ? range.From.ToString("dd.MM.yyyy")
                : range.From.ToString("dd.MM.yyyy") + " – " + range.To.ToString("dd.MM.yyyy");
        }

        // „01.01.2026 – 05.12.2026" or a few periods.
        public static string DaysText(IReadOnlyList<DayRange> ranges)
        {
            if (ranges.Count == 0) return "няма";
            if (ranges.Count <= 3) return string.Join("; ", ranges.Select(Text));
            return ranges[0].From.ToString("dd.MM.yyyy") + " – " + ranges[ranges.Count - 1].To.ToString("dd.MM.yyyy") + ", с прекъсвания";
        }
    }

    // Text as a cell shows it: every run of white space (non-breaking ones and
    // the invisible U+200B / U+FEFF too) one space, trimmed.
    internal static class RateText
    {
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            bool space = false;
            foreach (char ch in text)
            {
                if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch == '​' || ch == '﻿')
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
