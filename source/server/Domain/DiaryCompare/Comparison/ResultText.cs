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

/// <summary>Bulgarian texts for categories, methods and differences.</summary>
public static class ResultText
{
    public static string Category(ResultCategory c) => c switch
    {
        ResultCategory.Match => "Съвпада",
        ResultCategory.Different => "Разлики",
        ResultCategory.Probable => "Вероятно",
        ResultCategory.OtherPeriod => "Друг период",
        ResultCategory.OnlyNap => "Само в НАП",
        ResultCategory.OnlyAccounting => "Само в счет.",
        ResultCategory.NotInReport => "Не се очаква",
        ResultCategory.PeriodOnly => "Само период",
        _ => "",
    };

    public static string CategoryLong(ResultCategory c) => c switch
    {
        ResultCategory.Match => "Съвпадат",
        ResultCategory.Different => "С разлики",
        ResultCategory.Probable => "Вероятни съвпадения",
        ResultCategory.OtherPeriod => "В друг период",
        ResultCategory.OnlyNap => "Само в НАП",
        ResultCategory.OnlyAccounting => "Само в счетоводството",
        ResultCategory.NotInReport => "Не се очакват в НАП",
        ResultCategory.PeriodOnly => "Само разлика в периода",
        _ => "",
    };

    public static string Method(MatchMethod m) => m switch
    {
        MatchMethod.Exact => "по ИН, номер и вид",
        MatchMethod.DocTypeDiffers => "по ИН и номер",
        MatchMethod.DocNoDiffers => "по ИН, дата и сума",
        MatchMethod.CounterpartyDiffers => "по номер, дата и сума",
        MatchMethod.DocNoSimilar => "по сходен номер",
        MatchMethod.Weak => "по ИН и сума",
        MatchMethod.OtherPeriod => "в друг месец",
        _ => "не е открит",
    };

    /// <summary>One or two plain sentences describing the whole comparison.</summary>
    public static string Overview(ComparisonResult r)
    {
        var text = OverviewCore(r);
        int n = r.Count(ResultCategory.NotInReport);
        if (n > 0)
            text += $" {Fmt.Count(n)} {(n == 1 ? "документ" : "документа")} от счетоводството не се {(n == 1 ? "очаква" : "очакват")} в справката на НАП " +
                    "(протоколи за самоначисляване, митнически документи, чуждестранни доставчици, документи от месеци извън справката) и не се сравняват.";
        return text;
    }

    private static string OverviewCore(ComparisonResult r)
    {
        int total = r.Items.Count(i => i.Category != ResultCategory.NotInReport);
        string period = r.Options.From is null && r.Options.To is null ? "" : $" за {r.WindowLabel}";
        if (total == 0) return $"Няма документи{period} за сравнение.";
        int match = r.Count(ResultCategory.Match);
        int periodOnly = r.Count(ResultCategory.PeriodOnly);
        int issues = r.IssueCount;
        string docs = total == 1 ? "документ" : "документа";
        string vat = $"Разлика в ДДС кредита (счетоводство − НАП): {Fmt.Signed(r.DeltaVat)}.";
        // web edition (2026-11-17): documents that differ only in the month, within the allowed delay
        int delay = r.Options.PeriodDelayMonths;
        string late = $"{Fmt.Count(periodOnly)} {(periodOnly == 1 ? "се различава" : "се различават")} само по месеца " +
                      (delay == 0 ? "(в месеца на документа)" : $"(до {(delay == 1 ? "1 месец" : $"{delay} месеца")} след датата на документа)");
        if (issues == 0 && periodOnly > 0)
            return $"Няма документи за преглед{period}: {Fmt.Count(match)} {(match == 1 ? "съвпада" : "съвпадат")}, {late}. {vat}";
        if (issues == 0) return total == 1 ? $"Документът{period} съвпада. {vat}" : $"Всички {Fmt.Count(total)} {docs}{period} съвпадат. {vat}";

        var parts = new List<string>();
        void Add(ResultCategory c, string one, string many)
        {
            int n = r.Count(c);
            if (n > 0) parts.Add($"{Fmt.Count(n)} {(n == 1 ? one : many)}");
        }
        Add(ResultCategory.Different, "с разлики", "с разлики");
        Add(ResultCategory.Probable, "вероятно с грешен номер или ИН", "вероятно с грешен номер или ИН");
        Add(ResultCategory.OtherPeriod, "в друг месец", "в друг месец");
        Add(ResultCategory.OnlyNap, "липсва в счетоводството", "липсват в счетоводството");
        Add(ResultCategory.OnlyAccounting, "липсва в НАП", "липсват в НАП");

        var text = $"От {Fmt.Count(total)} {docs}{period} {Fmt.Count(match)} {(match == 1 ? "съвпада" : "съвпадат")}, " +
                   (periodOnly > 0 ? late + ", " : "") +
                   $"{Fmt.Count(issues)} {(issues == 1 ? "изисква" : "изискват")} внимание: {string.Join(", ", parts)}. {vat}";
        if (match + periodOnly == 0)
            text += " Нито един документ не съвпада – проверете дали файловете са на една и съща фирма и дали периодът е правилен.";
        return text;
    }

    public static string MethodExplanation(MatchMethod m) => m switch
    {
        MatchMethod.Exact => "Свързани по ИН, номер и вид на документа.",
        MatchMethod.DocTypeDiffers => "Свързани по ИН и номер – видът на документа е различен.",
        MatchMethod.DocNoDiffers => "Свързани по ИН, дата и сума – вероятно грешен номер на документа.",
        MatchMethod.CounterpartyDiffers => "Свързани по номер, дата и сума – вероятно грешен ИН на контрагента.",
        MatchMethod.DocNoSimilar => "Свързани по ИН и сходен номер (правописна грешка) при същата сума или дата.",
        MatchMethod.Weak => "Свързани по ИН и сума при близки дати – проверете ръчно.",
        MatchMethod.OtherPeriod => "Документът е намерен от другата страна, но в период извън избрания.",
        _ => "Документът не е открит от другата страна.",
    };

    public static string Summarize(ResultItem item)
    {
        var text = item.Category switch
        {
            ResultCategory.OnlyNap => "Липсва в счетоводството",
            ResultCategory.OnlyAccounting => "Липсва в НАП",
            ResultCategory.NotInReport => CorrectionAdvisor.NotInReportWhat(item) + " – не се очаква в НАП",
            _ => JoinDifferences(item),
        };
        if (item.HasDuplicates) text += " · дублиран запис";
        if (!string.IsNullOrEmpty(item.Hint)) text += " · " + item.Hint;
        return text;
    }

    private static string JoinDifferences(ResultItem item)
    {
        var relevant = item.Differences.Where(d => d.Severity >= DiffSeverity.Warning).ToList();
        if (relevant.Count == 0) relevant = item.Differences;
        return relevant.Count == 0 ? "OK" : string.Join("; ", relevant.Select(Short));
    }

    public static string Short(Difference d) => d.Kind switch
    {
        DiffKind.Amount => $"{d.Field}: {d.NapValue} → {d.AccValue}",
        DiffKind.Total => $"Общо Δ {Fmt.Signed(d.Delta ?? 0m)}",
        DiffKind.ColumnDistribution when d.VatTreatment => $"различно ДДС третиране: {d.AccValue}",
        DiffKind.ColumnDistribution => "общата сума съвпада, различни колони",
        DiffKind.Period when d.Note is not null => $"{d.Field}: {Show(d.NapValue)} → {Show(d.AccValue)} · {d.Note}",
        _ => $"{d.Field}: {Show(d.NapValue)} → {Show(d.AccValue)}",
    };

    private static string Show(string s) => string.IsNullOrWhiteSpace(s) ? "∅" : s;
}
