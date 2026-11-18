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
using DiaryCompare.Core.Parsing;

namespace DiaryCompare.Core.Model;

/// <summary>How the content of column 8а is understood.</summary>
public enum Col8aKind
{
    Empty,

    /// <summary>A short code, possibly with leading zeros ("01", "02").</summary>
    Code,

    /// <summary>An amount.</summary>
    Amount,
}

/// <summary>User setting for column 8а.</summary>
public enum Col8aMode
{
    /// <summary>Decide per file from the values found (default).</summary>
    Auto,

    /// <summary>Always compare 8а as a code.</summary>
    Code,

    /// <summary>Always compare 8а as an amount.</summary>
    Amount,
}

/// <summary>
/// Column 8а is filled only in special cases (e.g. supplies of grain or metals, чл. 163а ЗДДС) and its content is not
/// the same in every program: it may be a code with leading zeros or an amount. These helpers decide which one it is.
/// </summary>
public static class Col8aValues
{
    /// <summary>
    /// One value: blank, "0" or "0,00" → <see cref="Col8aKind.Empty"/>; a positive whole number of 1–2 digits or written
    /// with leading zeros ("01", "2", "001") → <see cref="Col8aKind.Code"/>; any other number ("150", "12,50", "-3") →
    /// <see cref="Col8aKind.Amount"/>; text ("А1") → <see cref="Col8aKind.Code"/>.
    /// </summary>
    public static Col8aKind Classify(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return Col8aKind.Empty;
        if (!ValueParsers.TryDecimal(s, out var value)) return Col8aKind.Code;
        if (value == 0m) return Col8aKind.Empty;
        bool hasSeparator = s.IndexOfAny([',', '.']) >= 0;
        int digits = s.Count(char.IsAsciiDigit);
        bool zeroPadded = s.Length > 1 && s[0] == '0'; // "001", "0100": amounts are not written with leading zeros
        return !hasSeparator && value > 0m && (digits <= 2 || zeroPadded) ? Col8aKind.Code : Col8aKind.Amount;
    }

    /// <summary>
    /// Decision for a whole file: a single amount-like value makes the column "amounts"
    /// (then small whole numbers in the same file are amounts too); otherwise it holds codes.
    /// </summary>
    public static (Col8aKind Kind, int Filled, bool Mixed) Detect(IEnumerable<string> values)
    {
        int codes = 0, amounts = 0;
        foreach (var v in values)
        {
            switch (Classify(v))
            {
                case Col8aKind.Code: codes++; break;
                case Col8aKind.Amount: amounts++; break;
            }
        }
        int filled = codes + amounts;
        if (filled == 0) return (Col8aKind.Empty, 0, false);
        return amounts > 0 ? (Col8aKind.Amount, filled, codes > 0) : (Col8aKind.Code, filled, false);
    }

    /// <summary>The kind used when comparing: the user's setting, or the per-file decision in automatic mode.</summary>
    public static Col8aKind Effective(DiaryRecord record, Col8aMode mode)
    {
        var own = Classify(record.Col8a);
        if (own == Col8aKind.Empty) return Col8aKind.Empty;
        return mode switch
        {
            Col8aMode.Code => Col8aKind.Code,
            Col8aMode.Amount => ValueParsers.TryDecimal(record.Col8a, out _) ? Col8aKind.Amount : Col8aKind.Code,
            _ => record.Col8aKind == Col8aKind.Empty ? own : record.Col8aKind,
        };
    }

    public static decimal Amount(DiaryRecord record) => ValueParsers.TryDecimal(record.Col8a, out var v) ? v : 0m;

    /// <summary>Code key: upper case, no spaces, no leading zeros ("01" = "1").</summary>
    public static string NormalizeCode(string? raw)
    {
        var s = Keys.FoldIdentifier(raw);
        var trimmed = s.TrimStart('0');
        return trimmed.Length == 0 && s.Length > 0 ? "0" : trimmed;
    }

    public static string KindText(Col8aKind kind) => kind switch
    {
        Col8aKind.Code => "код",
        Col8aKind.Amount => "сума",
        _ => "празна",
    };

    public static string ModeText(Col8aMode mode) => mode switch
    {
        Col8aMode.Code => "винаги код",
        Col8aMode.Amount => "винаги сума",
        _ => "автоматично",
    };
}
