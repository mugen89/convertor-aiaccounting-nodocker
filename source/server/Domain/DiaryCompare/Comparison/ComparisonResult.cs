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

namespace DiaryCompare.Core.Comparison;

public sealed class ComparisonResult
{
    public ComparisonResult(
        ComparisonOptions options,
        IReadOnlyList<ResultItem> items,
        IReadOnlyList<DiaryRecord> napInWindow,
        IReadOnlyList<DiaryRecord> accInWindow,
        int napLoadedCount,
        int accLoadedCount,
        IReadOnlyList<RecordIssue> issues,
        TimeSpan elapsed)
    {
        Options = options;
        Items = items;
        NapInWindow = napInWindow;
        AccInWindow = accInWindow;
        NapLoadedCount = napLoadedCount;
        AccLoadedCount = accLoadedCount;
        Issues = issues;
        Elapsed = elapsed;
        Periods = SummaryBuilder.ByPeriod(napInWindow, accInWindow, items, options.Col8aMode);
        Counterparties = SummaryBuilder.ByCounterparty(napInWindow, accInWindow, items);
    }

    public ComparisonOptions Options { get; }
    public IReadOnlyList<ResultItem> Items { get; }
    public IReadOnlyList<DiaryRecord> NapInWindow { get; }
    public IReadOnlyList<DiaryRecord> AccInWindow { get; }
    public int NapLoadedCount { get; }
    public int AccLoadedCount { get; }
    public IReadOnlyList<RecordIssue> Issues { get; }
    public IReadOnlyList<PeriodSummaryRow> Periods { get; }
    public IReadOnlyList<CounterpartySummaryRow> Counterparties { get; }
    public TimeSpan Elapsed { get; }
    public DateTime CreatedAt { get; } = DateTime.Now;

    public string WindowLabel => Options.WindowLabel;

    /// <summary>Column 8а holds amounts somewhere in the window (then it gets its own columns in the summaries).</summary>
    public bool Has8aAmounts => Periods.Any(p => p.Nap8a != 0m || p.Acc8a != 0m);

    public int Count(ResultCategory category) => Items.Count(i => i.Category == category);
    public int IssueCount => Items.Count(i => i.IsIssue);
    public int DuplicateCount => Items.Count(i => i.HasDuplicates);

    public decimal NapVat => NapInWindow.Sum(r => r.VatCredit);
    public decimal AccVat => AccInWindow.Sum(r => r.VatCredit);
    public decimal DeltaVat => AccVat - NapVat;
    public decimal NapBase => NapInWindow.Sum(r => r.TaxBase);
    public decimal AccBase => AccInWindow.Sum(r => r.TaxBase);
    public decimal DeltaBase => AccBase - NapBase;
    public decimal NapTotal => NapInWindow.Sum(r => r.Total);
    public decimal AccTotal => AccInWindow.Sum(r => r.Total);
    public decimal DeltaTotal => AccTotal - NapTotal;
}

/// <summary>Per-period totals of both sides (null period = grand total row).</summary>
public sealed class PeriodSummaryRow
{
    public YearMonth? Period { get; init; }
    public string Label => Period?.ToString() ?? "Общо";
    public bool IsTotal => Period is null;
    public int NapCount { get; set; }
    public int AccCount { get; set; }
    public decimal[] Nap { get; } = new decimal[AmountCols.Count];
    public decimal[] Acc { get; } = new decimal[AmountCols.Count];

    public decimal NapTotal => Nap.Sum();
    public decimal AccTotal => Acc.Sum();
    public decimal DeltaTotal => AccTotal - NapTotal;
    public decimal NapVat => Nap[(int)AmountCol.C11] + Nap[(int)AmountCol.C13];
    public decimal AccVat => Acc[(int)AmountCol.C11] + Acc[(int)AmountCol.C13];
    public decimal DeltaVat => AccVat - NapVat;
    public decimal NapBase => Nap[(int)AmountCol.C10] + Nap[(int)AmountCol.C12];
    public decimal AccBase => Acc[(int)AmountCol.C10] + Acc[(int)AmountCol.C12];
    public decimal DeltaBase => AccBase - NapBase;
    public decimal Delta(AmountCol c) => Acc[(int)c] - Nap[(int)c];

    /// <summary>Amounts in column 8а (only when 8а holds amounts; not part of the totals).</summary>
    public decimal Nap8a { get; set; }
    public decimal Acc8a { get; set; }
    public decimal Delta8a => Acc8a - Nap8a;

    public int Issues { get; set; }
    public int Different { get; set; }
    public int Probable { get; set; }
    public int OtherPeriod { get; set; }
    public int OnlyNap { get; set; }
    public int OnlyAccounting { get; set; }
}

/// <summary>Per-supplier totals of both sides.</summary>
public sealed class CounterpartySummaryRow
{
    public required string Key { get; init; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int NapCount { get; set; }
    public int AccCount { get; set; }
    public decimal NapTotal { get; set; }
    public decimal AccTotal { get; set; }
    public decimal NapVat { get; set; }
    public decimal AccVat { get; set; }
    public decimal DeltaTotal => AccTotal - NapTotal;
    public decimal DeltaVat => AccVat - NapVat;
    public int Issues { get; set; }
}

internal static class SummaryBuilder
{
    public static IReadOnlyList<PeriodSummaryRow> ByPeriod(IReadOnlyList<DiaryRecord> napIn, IReadOnlyList<DiaryRecord> accIn,
        IReadOnlyList<ResultItem> items, Col8aMode mode8a)
    {
        var rows = new SortedDictionary<YearMonth, PeriodSummaryRow>();
        var total = new PeriodSummaryRow { Period = null };

        PeriodSummaryRow Row(YearMonth p) => rows.TryGetValue(p, out var row) ? row : rows[p] = new PeriodSummaryRow { Period = p };

        foreach (var r in napIn)
        {
            if (r.EffectivePeriod is not { } p) continue;
            Add(Row(p), r, nap: true);
            Add(total, r, nap: true);
        }
        foreach (var r in accIn)
        {
            if (r.EffectivePeriod is not { } p) continue;
            Add(Row(p), r, nap: false);
            Add(total, r, nap: false);
        }

        foreach (var item in items.Where(i => i.IsIssue))
        {
            var periods = (item.Nap?.Periods ?? []).Concat(item.Acc?.Periods ?? []).Distinct();
            foreach (var p in periods)
            {
                if (rows.TryGetValue(p, out var row)) Count(row, item);
            }
            Count(total, item);
        }

        return rows.Values.Append(total).ToList();

        void Add(PeriodSummaryRow row, DiaryRecord r, bool nap)
        {
            var target = nap ? row.Nap : row.Acc;
            for (int i = 0; i < target.Length; i++) target[i] += r.Amounts[i];
            var amount8a = Col8aValues.Effective(r, mode8a) == Col8aKind.Amount ? Col8aValues.Amount(r) : 0m;
            if (nap)
            {
                row.NapCount++;
                row.Nap8a += amount8a;
            }
            else
            {
                row.AccCount++;
                row.Acc8a += amount8a;
            }
        }

        static void Count(PeriodSummaryRow row, ResultItem item)
        {
            row.Issues++;
            switch (item.Category)
            {
                case ResultCategory.Different: row.Different++; break;
                case ResultCategory.Probable: row.Probable++; break;
                case ResultCategory.OtherPeriod: row.OtherPeriod++; break;
                case ResultCategory.OnlyNap: row.OnlyNap++; break;
                case ResultCategory.OnlyAccounting: row.OnlyAccounting++; break;
            }
        }
    }

    public static IReadOnlyList<CounterpartySummaryRow> ByCounterparty(IReadOnlyList<DiaryRecord> napIn, IReadOnlyList<DiaryRecord> accIn, IReadOnlyList<ResultItem> items)
    {
        var rows = new Dictionary<string, CounterpartySummaryRow>(StringComparer.Ordinal);

        CounterpartySummaryRow Row(DiaryRecord r)
        {
            var key = GroupKey(r);
            if (!rows.TryGetValue(key, out var row))
                rows[key] = row = new CounterpartySummaryRow { Key = key, Id = r.CounterpartyId, Name = r.CounterpartyName };
            return row;
        }

        foreach (var r in napIn)
        {
            var row = Row(r);
            row.NapCount++;
            row.NapTotal += r.Total;
            row.NapVat += r.VatCredit;
        }
        foreach (var r in accIn)
        {
            var row = Row(r);
            row.AccCount++;
            row.AccTotal += r.Total;
            row.AccVat += r.VatCredit;
        }

        foreach (var item in items.Where(i => i.IsIssue))
        {
            var keys = new[] { item.Nap?.First, item.Acc?.First }.OfType<DiaryRecord>().Select(GroupKey).Distinct();
            foreach (var k in keys)
            {
                if (rows.TryGetValue(k, out var row)) row.Issues++;
            }
        }

        return rows.Values
            .OrderByDescending(r => Math.Abs(r.DeltaVat))
            .ThenByDescending(r => Math.Abs(r.DeltaTotal))
            .ThenByDescending(r => r.Issues)
            .ThenBy(r => r.Name, StringComparer.Create(Fmt.Bg, ignoreCase: true)) // fixed culture: same order on every PC
            .ToList();
    }

    /// <summary>Real identifiers group by ИН; placeholders (foreign suppliers without ИН) group by name.</summary>
    public static string GroupKey(DiaryRecord r) =>
        r.Counterparty.IsReal ? r.Counterparty.MatchKey : "#" + Keys.Text(r.CounterpartyName);
}
