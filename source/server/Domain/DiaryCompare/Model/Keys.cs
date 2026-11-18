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
using System.Text;

namespace DiaryCompare.Core.Model;

/// <summary>Normalization helpers used to build comparison keys.</summary>
public static class Keys
{
    // Cyrillic letters that look like Latin ones. Identifiers typed in the "wrong" alphabet
    // (e.g. "А123" with a Cyrillic А) must still match.
    private static readonly Dictionary<char, char> CyrillicToLatin = new()
    {
        ['А'] = 'A', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H', ['О'] = 'O',
        ['Р'] = 'P', ['С'] = 'C', ['Т'] = 'T', ['Х'] = 'X', ['У'] = 'Y', ['І'] = 'I', ['Ј'] = 'J',
    };

    public static bool IsAllDigits(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
        {
            if (c is < '0' or > '9') return false;
        }
        return true;
    }

    /// <summary>Upper-case, no whitespace, Cyrillic look-alikes folded to Latin.</summary>
    public static string FoldIdentifier(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (var ch0 in raw)
        {
            if (char.IsWhiteSpace(ch0)) continue;
            var ch = char.ToUpperInvariant(ch0);
            if (CyrillicToLatin.TryGetValue(ch, out var lat)) ch = lat;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>Document number key: folded identifier; purely numeric numbers lose their leading zeros.</summary>
    public static string DocNo(string? raw)
    {
        var s = FoldIdentifier(raw);
        if (IsAllDigits(s))
        {
            s = s.TrimStart('0');
            if (s.Length == 0) s = "0";
        }
        return s;
    }

    /// <summary>Digits only, without leading zeros. Used for loose document-number comparisons.</summary>
    public static string Digits(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw)
        {
            if (c is >= '0' and <= '9') sb.Append(c);
        }
        return sb.ToString().TrimStart('0');
    }

    /// <summary>Tolerant text key for names/descriptions: case, punctuation, quotes, spacing and alphabet look-alikes ignored.</summary>
    public static string Text(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool pendingSpace = false;
        foreach (var ch0 in raw)
        {
            if (char.IsLetterOrDigit(ch0))
            {
                if (pendingSpace && sb.Length > 0) sb.Append(' ');
                pendingSpace = false;
                var ch = char.ToUpperInvariant(ch0);
                if (CyrillicToLatin.TryGetValue(ch, out var lat)) ch = lat;
                sb.Append(ch);
            }
            else
            {
                pendingSpace = true;
            }
        }
        return sb.ToString();
    }
}
