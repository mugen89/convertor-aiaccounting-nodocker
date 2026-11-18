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
using System.Diagnostics;
using System.Globalization;
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Comparison;

/// <summary>
/// Matches the НАП diary against the accounting diary in stages – from the most common situation to the most obscure:
/// <list type="number">
/// <item>Exact key: ИН + номер + вид документ.</item>
/// <item>ИН + номер, different document type.</item>
/// <item>ИН + дата + сума – the document number differs.</item>
/// <item>Номер + дата + сума – the counterparty ИН differs.</item>
/// <item>Same ИН, similar number (typo), corroborated by the same amount or date.</item>
/// <item>Weak: same ИН and amount, dates a few days apart (optional).</item>
/// <item>The counterpart exists outside the selected period window.</item>
/// </list>
/// Fallback stages only pair candidates that are unambiguous on both sides. What is left is reported as one-sided.
/// </summary>
public sealed class DiaryComparer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public ComparisonResult Compare(IReadOnlyList<DiaryRecord> napRecords, IReadOnlyList<DiaryRecord> accRecords, ComparisonOptions options)
    {
        var stopwatch = Stopwatch.StartNew();
        EnsureUniqueIds(napRecords, accRecords);

        // Web edition (2026-11-17): against NAP's report of the suppliers' declarations, the accounting documents the
        // report cannot hold (self-charge protocols, customs, foreign suppliers) are listed apart, not compared.
        int accLoadedCount = accRecords.Count;
        bool declared = napRecords.Count > 0 && napRecords.All(r => r.Declared);
        var notInReport = declared && options.SetApartNotInReport ? accRecords.Where(NotInReport).ToList() : new List<DiaryRecord>();
        if (notInReport.Count > 0) accRecords = accRecords.Where(r => !NotInReport(r)).ToList();
        var (napIn, napOut) = Split(napRecords, options);
        var (accIn, accOut) = Split(accRecords, options);
        var notInReportIn = notInReport.Where(r => options.InWindow(r.EffectivePeriod)).ToList();

        var napGroups = BuildGroups(napIn, DiarySide.Nap, outOfWindow: false);
        var accGroups = BuildGroups(accIn, DiarySide.Accounting, outOfWindow: false);
        var items = new List<ResultItem>();

        void AddPair(DocGroup nap, DocGroup acc, MatchMethod method)
        {
            nap.Matched = true;
            acc.Matched = true;
            var item = new ResultItem { Method = method, Nap = nap, Acc = acc };
            item.Differences.AddRange(DiffEngine.Compare(nap, acc, options));
            bool serious = item.Differences.Any(d => d.Severity >= DiffSeverity.Warning);
            item.Category = method switch
            {
                // web edition (2026-11-17): the month, within the allowed delay, is the only difference → „Само период“
                MatchMethod.Exact or MatchMethod.DocTypeDiffers or MatchMethod.OtherPeriod when !serious && item.HasDiff(DiffKind.Period) =>
                    ResultCategory.PeriodOnly,
                MatchMethod.Exact or MatchMethod.DocTypeDiffers => serious ? ResultCategory.Different : ResultCategory.Match,
                MatchMethod.OtherPeriod => ResultCategory.OtherPeriod,
                _ => ResultCategory.Probable,
            };
            items.Add(item);
        }

        // 1. ИН + номер + вид
        foreach (var (n, a) in PairUnique(napGroups, accGroups, g => g.StrictKey))
            AddPair(n, a, MatchMethod.Exact);

        // 2. ИН + номер (вид differs)
        foreach (var (n, a) in PairUnique(napGroups, accGroups, g => g.DocNoKey.Length == 0 ? null : g.CpMatchKey + "|" + g.DocNoKey))
            AddPair(n, a, MatchMethod.DocTypeDiffers);

        // 3. ИН + дата + сума (номер differs)
        foreach (var (n, a) in PairUnique(napGroups, accGroups, g =>
                     g.DocDate is { } d && g.CpMatchKey != CounterpartyIds.EmptyMatchKey ? $"{g.CpMatchKey}|{D(d)}|{M(g.Total)}" : null))
            AddPair(n, a, MatchMethod.DocNoDiffers);

        // 4. номер + дата + сума (ИН differs)
        foreach (var (n, a) in PairUnique(napGroups, accGroups, g =>
                     g.DocDate is { } d && g.DocNoKey.Length > 0 ? $"{g.DocNoKey}|{D(d)}|{M(g.Total)}" : null))
            AddPair(n, a, MatchMethod.CounterpartyDiffers);

        // 5. similar number
        foreach (var (n, a) in PairSimilarNumbers(napGroups, accGroups, options))
            AddPair(n, a, MatchMethod.DocNoSimilar);

        // 6. weak: same ИН + amount, close dates
        if (options.WeakMatching)
        {
            foreach (var (n, a) in PairWeak(napGroups, accGroups, options))
                AddPair(n, a, MatchMethod.Weak);
        }

        // 7. counterpart outside the window
        PairOtherPeriod(napGroups, BuildGroups(accOut, DiarySide.Accounting, outOfWindow: true), insideIsNap: true, AddPair);
        PairOtherPeriod(accGroups, BuildGroups(napOut, DiarySide.Nap, outOfWindow: true), insideIsNap: false, AddPair);

        foreach (var g in napGroups.Where(g => !g.Matched))
            items.Add(new ResultItem { Category = ResultCategory.OnlyNap, Method = MatchMethod.None, Nap = g });
        // Web edition (2026-11-17), as the original VBA tool: NAP's report covers the months of its declarations, so an
        // unmatched document dated outside them cannot be there – listed apart, out of the totals.
        var reportSpan = declared && options.SetApartNotInReport ? Span(napRecords) : null;
        var outsideReport = new HashSet<int>();
        foreach (var g in accGroups.Where(g => !g.Matched))
        {
            if (reportSpan is var (from, to) && g.DocDate is { } date && (YearMonth.From(date) < from || YearMonth.From(date) > to))
            {
                items.Add(new ResultItem
                {
                    Category = ResultCategory.NotInReport,
                    Method = MatchMethod.None,
                    Acc = g,
                    NotInReportReason = $"Документ от {YearMonth.From(date)}, а справката на НАП обхваща {YearMonth.FormatRange(from, to)}",
                });
                foreach (var line in g.Lines) outsideReport.Add(line.Id);
            }
            else
            {
                items.Add(new ResultItem { Category = ResultCategory.OnlyAccounting, Method = MatchMethod.None, Acc = g });
            }
        }
        var notInReportGroups = BuildGroups(notInReportIn, DiarySide.Accounting, outOfWindow: false);
        foreach (var g in notInReportGroups)
            items.Add(new ResultItem { Category = ResultCategory.NotInReport, Method = MatchMethod.None, Acc = g });
        if (declared)
        {
            foreach (var item in items) item.NapDeclared = true;
        }

        AddHints(items, napRecords, accRecords);
        foreach (var item in items) item.Summary = ResultText.Summarize(item);

        items = items
            .OrderBy(i => i.SortPeriod?.Index ?? int.MaxValue)
            .ThenBy(i => Keys.Text(i.Reference.CounterpartyName), StringComparer.Ordinal)
            .ThenBy(i => i.Main.DocNoKey, StringComparer.Ordinal)
            .ThenBy(i => i.Main.Order)
            .ToList();
        for (int i = 0; i < items.Count; i++) items[i].Id = i + 1;

        var issues = RecordChecks.Run(napIn, accIn.Concat(notInReportIn), napGroups, accGroups.Concat(notInReportGroups));
        // the totals compare like with like: what the report cannot hold stays out of them
        if (outsideReport.Count > 0) accIn = accIn.Where(r => !outsideReport.Contains(r.Id)).ToList();
        return new ComparisonResult(options, items, napIn, accIn, napRecords.Count, accLoadedCount, issues, stopwatch.Elapsed);
    }

    /// <summary>The first and the last month of the loaded НАП records.</summary>
    private static (YearMonth From, YearMonth To)? Span(IReadOnlyList<DiaryRecord> records)
    {
        var periods = records.Select(r => r.EffectivePeriod).OfType<YearMonth>().ToList();
        return periods.Count == 0 ? null : (periods.Min(), periods.Max());
    }

    /// <summary>
    /// Web edition (2026-11-17): what NAP's report of the suppliers' declarations cannot contain – the company's own
    /// self-charge protocols and customs documents (DocKinds.IsSelfAssessed), and anything from a foreign supplier.
    /// </summary>
    internal static bool NotInReport(DiaryRecord r) =>
        DocKinds.IsSelfAssessed(r.DocKind) || r.Counterparty.Kind == CounterpartyIdKind.Foreign;

    private static string D(DateOnly d) => d.ToString("yyyyMMdd", Inv);

    private static string M(decimal v) => v.ToString("0.00", Inv);

    private static (List<DiaryRecord> In, List<DiaryRecord> Out) Split(IReadOnlyList<DiaryRecord> records, ComparisonOptions options)
    {
        var inside = new List<DiaryRecord>();
        var outside = new List<DiaryRecord>();
        foreach (var r in records) (options.InWindow(r.EffectivePeriod) ? inside : outside).Add(r);
        return (inside, outside);
    }

    private static void EnsureUniqueIds(IReadOnlyList<DiaryRecord> nap, IReadOnlyList<DiaryRecord> acc)
    {
        var seen = new HashSet<int>();
        if (nap.Concat(acc).All(r => r.Id > 0 && seen.Add(r.Id))) return;
        int id = 1;
        foreach (var r in nap.Concat(acc)) r.Id = id++;
    }

    private static List<DocGroup> BuildGroups(IEnumerable<DiaryRecord> records, DiarySide side, bool outOfWindow) =>
        records
            .GroupBy(r => r.DocNoKey.Length == 0 ? "#ROW" + r.Id.ToString(Inv) : DocGroup.KeyOf(r), StringComparer.Ordinal)
            .Select(g => new DocGroup(side, g.OrderBy(r => r.Id).ToList(), outOfWindow))
            .OrderBy(g => g.Order)
            .ToList();

    /// <summary>Pairs groups whose key is unique among the unmatched groups of both sides.</summary>
    private static List<(DocGroup Nap, DocGroup Acc)> PairUnique(List<DocGroup> nap, List<DocGroup> acc, Func<DocGroup, string?> key)
    {
        static Dictionary<string, List<DocGroup>> Index(List<DocGroup> groups, Func<DocGroup, string?> key)
        {
            var index = new Dictionary<string, List<DocGroup>>(StringComparer.Ordinal);
            foreach (var g in groups)
            {
                if (g.Matched) continue;
                var k = key(g);
                if (k is null) continue;
                if (!index.TryGetValue(k, out var list)) index[k] = list = [];
                list.Add(g);
            }
            return index;
        }

        var napIndex = Index(nap, key);
        var accIndex = Index(acc, key);
        var pairs = new List<(DocGroup, DocGroup)>();
        foreach (var (k, napList) in napIndex)
        {
            if (napList.Count == 1 && accIndex.TryGetValue(k, out var accList) && accList.Count == 1)
                pairs.Add((napList[0], accList[0]));
        }
        pairs.Sort((x, y) => x.Item1.Order.CompareTo(y.Item1.Order));
        return pairs;
    }

    private static List<(DocGroup Nap, DocGroup Acc)> PairSimilarNumbers(List<DocGroup> nap, List<DocGroup> acc, ComparisonOptions o)
    {
        bool Candidate(DocGroup n, DocGroup a) =>
            (n.Counterparty.IsReal || n.TypeKey == a.TypeKey)
            && (Math.Abs(n.Total - a.Total) <= o.Tolerance || (n.DocDate is not null && n.DocDate == a.DocDate))
            && DocNoSimilarity.IsSimilar(n.DocNoKey, a.DocNoKey);

        var napOpen = nap.Where(g => !g.Matched && g.DocNoKey.Length > 0).ToList();
        var accOpen = acc.Where(g => !g.Matched && g.DocNoKey.Length > 0).ToList();
        var napByCp = napOpen.ToLookup(g => g.CpMatchKey);
        var accByCp = accOpen.ToLookup(g => g.CpMatchKey);

        var pairs = new List<(DocGroup, DocGroup)>();
        foreach (var n in napOpen)
        {
            var candidates = accByCp[n.CpMatchKey].Where(a => Candidate(n, a)).ToList();
            if (candidates.Count != 1) continue;
            var a = candidates[0];
            if (napByCp[a.CpMatchKey].Count(x => Candidate(x, a)) != 1) continue;
            pairs.Add((n, a));
        }
        return pairs;
    }

    private static List<(DocGroup Nap, DocGroup Acc)> PairWeak(List<DocGroup> nap, List<DocGroup> acc, ComparisonOptions o)
    {
        static string? Key(DocGroup g) => g.Counterparty.IsReal && g.DocDate is not null ? g.CpMatchKey + "|" + M(g.Total) : null;

        bool Close(DocGroup x, DocGroup y) =>
            x.DocDate is { } dx && y.DocDate is { } dy && Math.Abs(dx.DayNumber - dy.DayNumber) <= o.WeakMatchMaxDays;

        var napOpen = nap.Where(g => !g.Matched && Key(g) is not null).ToList();
        var accOpen = acc.Where(g => !g.Matched && Key(g) is not null).ToList();
        var napByKey = napOpen.ToLookup(g => Key(g)!);
        var accByKey = accOpen.ToLookup(g => Key(g)!);

        var pairs = new List<(DocGroup, DocGroup)>();
        foreach (var n in napOpen)
        {
            var k = Key(n)!;
            var candidates = accByKey[k].Where(a => Close(n, a)).ToList();
            if (candidates.Count != 1) continue;
            var a = candidates[0];
            if (napByKey[k].Count(x => Close(x, a)) != 1) continue;
            pairs.Add((n, a));
        }
        return pairs;
    }

    private static void PairOtherPeriod(List<DocGroup> inside, List<DocGroup> outside, bool insideIsNap,
        Action<DocGroup, DocGroup, MatchMethod> addPair)
    {
        if (outside.Count == 0) return;
        var byStrict = outside.ToLookup(g => g.StrictKey);
        var byNumber = outside.Where(g => g.DocNoKey.Length > 0).ToLookup(g => g.CpMatchKey + "|" + g.DocNoKey);

        foreach (var g in inside.Where(x => !x.Matched))
        {
            var candidates = byStrict[g.StrictKey].Where(x => !x.Matched).ToList();
            if (candidates.Count == 0 && g.DocNoKey.Length > 0)
                candidates = byNumber[g.CpMatchKey + "|" + g.DocNoKey].Where(x => !x.Matched).ToList();
            if (candidates.Count == 0) continue;

            var best = candidates.OrderBy(x => PeriodDistance(x, g)).First();
            if (insideIsNap) addPair(g, best, MatchMethod.OtherPeriod);
            else addPair(best, g, MatchMethod.OtherPeriod);
        }
    }

    private static int PeriodDistance(DocGroup a, DocGroup b) =>
        a.Periods.Count == 0 || b.Periods.Count == 0 ? int.MaxValue : Math.Abs(a.Periods[0].Index - b.Periods[0].Index);

    /// <summary>For one-sided documents: point out when the same number exists on the other side (any period, any ИН).</summary>
    private static void AddHints(List<ResultItem> items, IReadOnlyList<DiaryRecord> nap, IReadOnlyList<DiaryRecord> acc)
    {
        var napByNumber = nap.Where(r => r.DocNoKey.Length >= 4).ToLookup(r => r.DocNoKey);
        var accByNumber = acc.Where(r => r.DocNoKey.Length >= 4).ToLookup(r => r.DocNoKey);

        foreach (var item in items)
        {
            if (item.Category == ResultCategory.OnlyNap && accByNumber[item.Nap!.DocNoKey].FirstOrDefault() is { } inAcc)
                item.Hint = $"номер {inAcc.DocNo} има в счетоводството: {Describe(inAcc)}";
            else if (item.Category == ResultCategory.OnlyAccounting && napByNumber[item.Acc!.DocNoKey].FirstOrDefault() is { } inNap)
                item.Hint = $"номер {inNap.DocNo} има в НАП: {Describe(inNap)}";
        }

        static string Describe(DiaryRecord r) =>
            $"{r.CounterpartyName} ({r.CounterpartyId}), {r.EffectivePeriod}, {Fmt.Date(r.DocDate)}, {Fmt.Money(r.Total)}";
    }
}
