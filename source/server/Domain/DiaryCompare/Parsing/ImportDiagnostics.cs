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
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

public sealed record CrossFileMessage(DiarySide Side, MessageLevel Level, string Text);

/// <summary>File-level sanity checks.</summary>
public static class ImportDiagnostics
{
    /// <summary>Line numbers ("№") within each period must run 1…n; gaps hint at deleted or unread lines.</summary>
    public static void CheckNumbering(ImportResult res)
    {
        // Only positive numbers count: 0 or a negative "№" is a typo, not a reason to fail the file.
        foreach (var group in res.Records.Where(r => r.LineNo is > 0 && r.Period is not null).GroupBy(r => r.Period!.Value))
        {
            var numbers = group.Select(r => r.LineNo!.Value).ToList();
            var distinct = numbers.Distinct().OrderBy(n => n).ToList();
            int missingCount = distinct[^1] - distinct.Count;
            int duplicates = numbers.Count - distinct.Count;

            if (missingCount > 0)
            {
                // Walk the gaps between consecutive numbers: a typo like 1000000 must not build a million-item list.
                var first = new List<int>();
                int previous = 0;
                foreach (var n in distinct)
                {
                    for (int m = previous + 1; m < n && first.Count < 15; m++) first.Add(m);
                    if (first.Count >= 15) break;
                    previous = n;
                }
                var shown = string.Join(", ", first) + (missingCount > 15 ? ", …" : "");
                res.Warn(null, $"Период {group.Key}: номерацията на редовете има пропуски (липсват № {shown}).");
            }
            if (duplicates > 0)
                res.Warn(null, $"Период {group.Key}: {duplicates} повтарящи се поредни номера.");
        }
    }

    /// <summary>
    /// Cross-file checks: the same period loaded from several files on one side (double counting),
    /// and files that belong to different companies.
    /// </summary>
    public static IReadOnlyList<CrossFileMessage> CheckOverlaps(IEnumerable<ImportResult> imports)
    {
        var list = imports.Where(i => !i.Failed).ToList();
        var messages = new List<CrossFileMessage>();

        var companies = ByCompany(list.Where(i => !string.IsNullOrWhiteSpace(i.CompanyName)));
        if (companies.Count > 1)
        {
            var details = string.Join("; ", companies.Select(g =>
                $"{g.First().CompanyName} ({string.Join(", ", g.Select(i => $"{Fmt.SideShort(i.Side)}: {i.FileName}"))})"));
            messages.Add(new CrossFileMessage(list[0].Side, MessageLevel.Warning, "Файловете са на различни фирми: " + details + "."));
        }

        // Web edition (2026-11-30): ПОКУПКИ.TXT names the company only by its ИН по ЗДДС – compared with the ЕИК of NAP's
        // report („BG123456789“ = „123456789“) and with the other such files.
        var ids = list
            .Select(i => (Import: i, Key: CompanyIdKey(i.CompanyId)))
            .Where(x => x.Key.Length > 0)
            .GroupBy(x => x.Key)
            .ToList();
        if (ids.Count > 1)
        {
            var details = string.Join("; ", ids.Select(g =>
                $"ЕИК {g.Key} ({string.Join(", ", g.Select(x => $"{Fmt.SideShort(x.Import.Side)}: {x.Import.FileName}"))})"));
            messages.Add(new CrossFileMessage(ids[0].First().Import.Side, MessageLevel.Warning, "Файловете са на различни фирми: " + details + "."));
        }

        foreach (var side in list.GroupBy(i => i.Side))
        {
            // Keyed by the import itself (not the file name): two different exports may share a name.
            var byPeriod = side
                .SelectMany(i => i.Records.Where(r => r.HasKnownPeriod).Select(r => r.Period!.Value).Distinct().Select(p => (Period: p, Import: i)))
                .GroupBy(x => x.Period)
                .Where(g => g.Count() > 1)
                .OrderBy(g => g.Key);

            foreach (var g in byPeriod)
            {
                messages.Add(new CrossFileMessage(side.Key, MessageLevel.Warning,
                    $"Период {g.Key} присъства в няколко файла ({string.Join(", ", g.Select(x => x.Import.FileName))}) – възможно двойно отчитане."));
            }
        }
        return messages;
    }

    /// <summary>
    /// The files that name their company, one group per company: the same name, or – web edition (2026-12-16) – the same ЕИК.
    /// Microinvest's workbook and NAP's report have both, and two programs may spell one company's name differently.
    /// </summary>
    private static List<List<ImportResult>> ByCompany(IEnumerable<ImportResult> named)
    {
        var companies = new List<List<ImportResult>>();
        foreach (var import in named)
        {
            var same = companies.Where(c => c.Any(other => SameCompany(other, import))).ToList();
            if (same.Count == 0)
            {
                companies.Add([import]);
                continue;
            }
            same[0].Add(import);
            foreach (var joined in same.Skip(1)) // this file has the name of one group and the ЕИК of another
            {
                same[0].AddRange(joined);
                companies.Remove(joined);
            }
        }
        return companies;
    }

    private static bool SameCompany(ImportResult x, ImportResult y) =>
        CompanyKey(x.CompanyName) == CompanyKey(y.CompanyName)
        || (CompanyIdKey(x.CompanyId) is { Length: > 0 } id && id == CompanyIdKey(y.CompanyId));

    private static readonly HashSet<string> LegalForms = new(
        new[] { "ЕООД", "ООД", "ЕАД", "АД", "ЕТ", "СД", "КД", "КДА", "ДЗЗД", "EOOD", "OOD", "EAD", "AD", "ET", "LTD", "LLC", "GMBH" }
            .Select(Keys.Text), StringComparer.Ordinal);

    /// <summary>
    /// Web edition (2026-11-17): the company without its legal form – NAP's report names „Примерна Фирма“, the accounting
    /// export „ПРИМЕРНА ФИРМА ЕООД“.
    /// </summary>
    internal static string CompanyKey(string? name) =>
        string.Join(' ', Keys.Text(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !LegalForms.Contains(w)));

    /// <summary>Web edition (2026-11-30): the company's ЕИК without „BG“ – „BG123456789“ and „123456789“ are one company.</summary>
    internal static string CompanyIdKey(string? id)
    {
        var key = CounterpartyIds.Normalize(id);
        return key.Kind == CounterpartyIdKind.Empty ? "" : key.Key;
    }
}
