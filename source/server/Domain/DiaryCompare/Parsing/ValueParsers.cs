// Web edition: began as a copy of the standalone app "Sravnenie na dnevnici"
// (DiaryCompare.Core). Since 2026-11-17 it is developed here only: the NAP side is NAP's
// „Справка за обявени продажби…“ report (docs/DIARY_COMPARE.md); the standalone app and
// tools/DiaryCompareVerify no longer apply. Scheti.Web.csproj has no implicit usings and
// no nullable context, hence this header.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
// ---- end of web-edition header ----
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

/// <summary>Tolerant conversion of raw cell/field values.</summary>
public static partial class ValueParsers
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] MonthNames =
    [
        "януари", "февруари", "март", "април", "май", "юни",
        "юли", "август", "септември", "октомври", "ноември", "декември",
    ];

    private static readonly string[] DateFormats =
    [
        "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy",
        "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
        "yyyy-MM-dd", "yyyy.MM.dd", "yyyyMMdd",
    ];

    [GeneratedRegex(@"(лв\.?|bgn|eur|евро|€|\$)", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencyRx();

    // "5`2025г." (Счетоводство+) – one match = single period, two matches = range.
    [GeneratedRegex(@"(?<!\d)(\d{1,2})\s*[`'’´‘]\s*(\d{4})")]
    private static partial Regex BacktickPeriodRx();

    // "Година: 2025; Месец от: 1; Месец до: 3;" (НАП справки)
    [GeneratedRegex(@"год(?:ина)?\.?\s*:?\s*(\d{4}).*?месец\s*от\s*:?\s*(\d{1,2}).*?месец\s*до\s*:?\s*(\d{1,2})",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex YearFromToRx();

    // "05.2025", "за период 05/2025 г."
    [GeneratedRegex(@"^\s*(?:за\s+)?(?:период(?:а)?\s*:?\s*)?(?:м\.?\s*)?(\d{1,2})\s*[./-]\s*(\d{4})\s*(?:г\.?)?\s*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex MonthYearRx();

    // "май 2025"
    [GeneratedRegex(@"(януари|февруари|март|април|май|юни|юли|август|септември|октомври|ноември|декември)\s*,?\s*(\d{4})",
        RegexOptions.IgnoreCase)]
    private static partial Regex MonthNameYearRx();

    /// <summary>Cell value as trimmed text. Whole numbers are rendered without decimals ("1", not "1.0").</summary>
    public static string ToText(object? value) => value switch
    {
        null => "",
        string s => s.Trim(),
        double d when double.IsFinite(d) && d == Math.Floor(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(Inv),
        double d => d.ToString("R", Inv),
        DateTime dt => dt.ToString("dd.MM.yyyy", Inv),
        bool b => b ? "TRUE" : "FALSE",
        IFormattable f => f.ToString(null, Inv).Trim(),
        _ => value.ToString()?.Trim() ?? "",
    };

    /// <summary>Normalizes a column header for alias lookup: lower case, no whitespace, Latin "a" in "8a" folded.</summary>
    public static string NormalizeHeader(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        var r = sb.ToString();
        return r == "8a" ? "8а" : r; // Latin a -> Cyrillic а
    }

    /// <summary>Parses an amount. Empty values are 0. Results are rounded to 2 decimals.</summary>
    public static bool TryDecimal(object? value, out decimal result)
    {
        switch (value)
        {
            case null:
                result = 0m;
                return true;
            case double d:
                if (double.IsFinite(d) && Math.Abs(d) < 1e15)
                {
                    result = Math.Round((decimal)d, 2, MidpointRounding.AwayFromZero);
                    return true;
                }
                break;
            case decimal m:
                result = Math.Round(m, 2, MidpointRounding.AwayFromZero);
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case float f:
                if (float.IsFinite(f))
                {
                    result = Math.Round((decimal)f, 2, MidpointRounding.AwayFromZero);
                    return true;
                }
                break;
            case string s:
                return TryDecimal(s, out result);
        }
        result = 0m;
        return false;
    }

    /// <summary>
    /// Parses an amount written as text: "1 234,56", "1.234,56", "1,234.56", "(123,45)", "-123.45", "12,50 лв.".
    /// The rightmost of '.'/',' is the decimal separator; a single separator is always decimal.
    /// </summary>
    public static bool TryDecimal(string? text, out decimal result)
    {
        result = 0m;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var s = text.Trim();
        bool negative = false;
        if (s.Length >= 2 && s[0] == '(' && s[^1] == ')')
        {
            negative = true;
            s = s[1..^1];
        }
        s = CurrencyRx().Replace(s, "");

        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            switch (ch)
            {
                case >= '0' and <= '9':
                case '.':
                case ',':
                    sb.Append(ch);
                    break;
                case '-':
                case '−':
                case '–':
                    negative = true;
                    break;
                case '+':
                case ' ':
                case ' ':
                case ' ':
                case ' ':
                case '\'':
                case '’':
                    break;
                default:
                    return false;
            }
        }

        var t = sb.ToString();
        if (t.Length == 0) return false;

        int lastDot = t.LastIndexOf('.');
        int lastComma = t.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
        {
            bool commaIsDecimal = lastComma > lastDot;
            t = commaIsDecimal ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        }
        else if (lastComma >= 0)
        {
            t = t.Count(c => c == ',') == 1 ? t.Replace(',', '.') : t.Replace(",", "");
        }
        else if (lastDot >= 0 && t.Count(c => c == '.') > 1)
        {
            t = t.Replace(".", "");
        }

        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, Inv, out var v)) return false;
        v = Math.Round(v, 2, MidpointRounding.AwayFromZero);
        result = negative ? -v : v;
        return true;
    }

    public static bool TryInt(object? value, out int result)
    {
        switch (value)
        {
            case double d when double.IsFinite(d) && d == Math.Floor(d) && Math.Abs(d) < int.MaxValue:
                result = (int)d;
                return true;
            case int i:
                result = i;
                return true;
            case long l when l is >= int.MinValue and <= int.MaxValue:
                result = (int)l;
                return true;
            case string s:
                return int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, Inv, out result);
        }
        result = 0;
        return false;
    }

    public static bool TryDate(object? value, out DateOnly date)
    {
        switch (value)
        {
            case DateTime dt:
                date = DateOnly.FromDateTime(dt);
                return date.Year is >= 1990 and <= 2100;
            case DateOnly d:
                date = d;
                return true;
            case double serial when serial is >= 32874 and <= 73051: // 1990-01-01 .. 2100-01-01 as Excel serials
                date = DateOnly.FromDateTime(DateTime.FromOADate(serial));
                return true;
            case string s:
                return TryDate(s, out date);
        }
        date = default;
        return false;
    }

    public static bool TryDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        int cut = s.IndexOfAny([' ', 'T']);
        if (cut > 0) s = s[..cut];
        s = s.TrimEnd('.', 'г', 'Г');
        if (!DateOnly.TryParseExact(s, DateFormats, Inv, DateTimeStyles.None, out date)) return false;
        return date.Year is >= 1990 and <= 2100;
    }

    /// <summary>Month from a Bulgarian name ("май", "септ."), or a number 1–12.</summary>
    public static int? ParseMonth(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimEnd('.').ToLowerInvariant();
        if (int.TryParse(s, NumberStyles.None, Inv, out var n)) return n is >= 1 and <= 12 ? n : null;
        for (int i = 0; i < MonthNames.Length; i++)
        {
            if (s == MonthNames[i] || (s.Length >= 3 && MonthNames[i].StartsWith(s, StringComparison.Ordinal)))
                return i + 1;
        }
        return null;
    }

    public static string MonthName(int month) => month is >= 1 and <= 12 ? MonthNames[month - 1] : "";

    /// <summary>
    /// Recognizes a period caption: "5`2025г.", "1`2025г. - 3`2025г.", "Година: 2025; Месец от: 1; Месец до: 3",
    /// "05.2025", "май 2025". For a single period <paramref name="from"/> equals <paramref name="to"/>.
    /// </summary>
    public static bool TryParsePeriodLabel(string? text, out YearMonth from, out YearMonth to)
    {
        from = to = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 120) return false;

        var bt = BacktickPeriodRx().Matches(text);
        if (bt.Count > 0 && TryYm(bt[0], 2, 1, out from) && TryYm(bt[^1], 2, 1, out to)) return Order(ref from, ref to);

        var yft = YearFromToRx().Match(text);
        if (yft.Success)
        {
            int y = int.Parse(yft.Groups[1].Value, Inv);
            if (YearMonth.TryCreate(y, int.Parse(yft.Groups[2].Value, Inv), out from)
                && YearMonth.TryCreate(y, int.Parse(yft.Groups[3].Value, Inv), out to))
            {
                return Order(ref from, ref to);
            }
        }

        var my = MonthYearRx().Match(text);
        if (my.Success && TryYm(my, 2, 1, out from))
        {
            to = from;
            return true;
        }

        var names = MonthNameYearRx().Matches(text);
        if (names.Count > 0)
        {
            var first = names[0];
            var last = names[^1];
            if (ParseMonth(first.Groups[1].Value) is int m1 && ParseMonth(last.Groups[1].Value) is int m2
                && YearMonth.TryCreate(int.Parse(first.Groups[2].Value, Inv), m1, out from)
                && YearMonth.TryCreate(int.Parse(last.Groups[2].Value, Inv), m2, out to))
            {
                return Order(ref from, ref to);
            }
        }

        return false;

        static bool TryYm(Match m, int yearGroup, int monthGroup, out YearMonth ym) =>
            YearMonth.TryCreate(int.Parse(m.Groups[yearGroup].Value, Inv), int.Parse(m.Groups[monthGroup].Value, Inv), out ym);

        static bool Order(ref YearMonth a, ref YearMonth b)
        {
            if (a > b) (a, b) = (b, a);
            return true;
        }
    }
}
