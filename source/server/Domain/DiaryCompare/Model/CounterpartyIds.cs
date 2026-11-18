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
using System.Text.RegularExpressions;

namespace DiaryCompare.Core.Model;

public enum CounterpartyIdKind
{
    Empty,
    /// <summary>ЕИК / БУЛСТАТ / ЕГН / ЛНЧ, with or without the BG prefix.</summary>
    Bulgarian,
    /// <summary>VAT number of another (mostly EU) country.</summary>
    Foreign,
    /// <summary>Software placeholder such as 99999999999999 or 999999999999999-0001.</summary>
    Placeholder,
    Other,
}

/// <param name="Key">Canonical identifier (Bulgarian: digits only; foreign: upper-case alphanumerics).</param>
/// <param name="Kind">Detected identifier kind.</param>
/// <param name="HasBgPrefix">The raw value started with "BG".</param>
/// <param name="Folded">The raw value, upper-cased and without whitespace.</param>
public readonly record struct CounterpartyKey(string Key, CounterpartyIdKind Kind, bool HasBgPrefix, string Folded)
{
    /// <summary>Key used for matching. Placeholders are interchangeable between programs, so they share one key.</summary>
    public string MatchKey => Kind switch
    {
        CounterpartyIdKind.Placeholder => CounterpartyIds.PlaceholderMatchKey,
        CounterpartyIdKind.Empty => CounterpartyIds.EmptyMatchKey,
        _ => Key,
    };

    /// <summary>A real, identifying counterparty (not empty, not a placeholder).</summary>
    public bool IsReal => Kind is CounterpartyIdKind.Bulgarian or CounterpartyIdKind.Foreign or CounterpartyIdKind.Other;
}

public static partial class CounterpartyIds
{
    public const string PlaceholderMatchKey = "#PLACEHOLDER";
    public const string EmptyMatchKey = "#EMPTY";

    private static readonly HashSet<string> ForeignPrefixes = new(StringComparer.Ordinal)
    {
        "AT", "BE", "CY", "CZ", "DE", "DK", "EE", "EL", "GR", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU",
        "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK", "XI", "EU", "GB", "CH", "NO", "TR", "RS", "MK", "UA",
    };

    [GeneratedRegex(@"^9{9,}\D?\d*$")]
    private static partial Regex PlaceholderRx();

    public static CounterpartyKey Normalize(string? raw)
    {
        var s = Keys.FoldIdentifier(raw);
        if (s.Length == 0) return new CounterpartyKey("", CounterpartyIdKind.Empty, false, "");
        if (PlaceholderRx().IsMatch(s)) return new CounterpartyKey(s, CounterpartyIdKind.Placeholder, false, s);

        if (s.Length > 2 && s.StartsWith("BG", StringComparison.Ordinal) && Keys.IsAllDigits(s[2..]))
            return new CounterpartyKey(s[2..], CounterpartyIdKind.Bulgarian, true, s);

        if (Keys.IsAllDigits(s))
            return new CounterpartyKey(s, s.Length is 9 or 10 or 13 ? CounterpartyIdKind.Bulgarian : CounterpartyIdKind.Other, false, s);

        var alnum = new string(s.Where(char.IsLetterOrDigit).ToArray());
        if (alnum.Length >= 4 && char.IsAsciiLetterUpper(alnum[0]) && char.IsAsciiLetterUpper(alnum[1])
            && ForeignPrefixes.Contains(alnum[..2]))
        {
            return new CounterpartyKey(alnum, CounterpartyIdKind.Foreign, false, s);
        }

        return new CounterpartyKey(alnum.Length > 0 ? alnum : s, CounterpartyIdKind.Other, false, s);
    }

    /// <summary>
    /// Validates a Bulgarian identifier by its check digit: 9-digit ЕИК, 13-digit БУЛСТАТ, 10-digit ЕГН or ЛНЧ.
    /// </summary>
    public static bool IsValidBulgarian(string digits) => digits.Length switch
    {
        9 => IsValidEik9(digits),
        13 => IsValidEik9(digits[..9]) && IsValidEik13(digits),
        10 => IsValidEgn(digits) || IsValidLnch(digits),
        _ => false,
    };

    public static bool IsValidEik9(string d)
    {
        if (d.Length != 9 || !Keys.IsAllDigits(d)) return false;
        int sum = 0;
        for (int i = 0; i < 8; i++) sum += (d[i] - '0') * (i + 1);
        int r = sum % 11;
        if (r == 10)
        {
            sum = 0;
            for (int i = 0; i < 8; i++) sum += (d[i] - '0') * (i + 3);
            r = sum % 11;
            if (r == 10) r = 0;
        }
        return r == d[8] - '0';
    }

    public static bool IsValidEik13(string d)
    {
        if (d.Length != 13 || !Keys.IsAllDigits(d)) return false;
        int[] w1 = [2, 7, 3, 5];
        int[] w2 = [4, 9, 5, 7];
        int sum = 0;
        for (int i = 0; i < 4; i++) sum += (d[8 + i] - '0') * w1[i];
        int r = sum % 11;
        if (r == 10)
        {
            sum = 0;
            for (int i = 0; i < 4; i++) sum += (d[8 + i] - '0') * w2[i];
            r = sum % 11;
            if (r == 10) r = 0;
        }
        return r == d[12] - '0';
    }

    public static bool IsValidEgn(string d)
    {
        if (d.Length != 10 || !Keys.IsAllDigits(d)) return false;
        int[] w = [2, 4, 8, 5, 10, 9, 7, 3, 6];
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += (d[i] - '0') * w[i];
        int r = sum % 11;
        if (r == 10) r = 0;
        return r == d[9] - '0';
    }

    public static bool IsValidLnch(string d)
    {
        if (d.Length != 10 || !Keys.IsAllDigits(d)) return false;
        int[] w = [21, 19, 17, 13, 11, 9, 7, 3, 1];
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += (d[i] - '0') * w[i];
        return sum % 10 == d[9] - '0';
    }
}
