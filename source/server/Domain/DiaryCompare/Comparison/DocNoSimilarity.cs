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
namespace DiaryCompare.Core.Comparison;

/// <summary>Detects document numbers that are probably the same number typed differently.</summary>
public static class DocNoSimilarity
{
    /// <param name="a">Normalized number (see <see cref="Model.Keys.DocNo"/>).</param>
    /// <param name="b">Normalized number.</param>
    public static bool IsSimilar(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0 || a == b) return false;

        // Same digits once prefixes/separators/leading zeros are ignored: "INV-0012345" vs "12345".
        var da = Model.Keys.Digits(a);
        var db = Model.Keys.Digits(b);
        if (da.Length >= 4 && da == db) return true;

        // One number is the tail of the other ("ABC12345" vs "12345"); at least 5 characters must overlap.
        int min = Math.Min(a.Length, b.Length);
        if (min >= 5 && (a.EndsWith(b, StringComparison.Ordinal) || b.EndsWith(a, StringComparison.Ordinal))) return true;

        // Typos: one edit (or adjacent transposition) for short numbers, two for long ones.
        int max = Math.Max(a.Length, b.Length);
        if (max < 4) return false;
        int allowed = max >= 8 ? 2 : 1;
        return Distance(a, b, allowed) <= allowed;
    }

    /// <summary>Optimal-string-alignment distance (Levenshtein + adjacent transpositions), capped at limit+1.</summary>
    public static int Distance(string a, string b, int limit = int.MaxValue)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int rowMin = int.MaxValue;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                rowMin = Math.Min(rowMin, v);
            }
            if (rowMin > limit) return limit + 1;
        }
        return d[a.Length, b.Length];
    }
}
