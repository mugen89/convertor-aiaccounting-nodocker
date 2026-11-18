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

public enum IssueKind
{
    InvalidBulgarianId,
    MissingCounterpartyId,
    MissingDocNo,
    MissingDate,
    UnknownDocType,
    DocDateAfterPeriod,
    DocOlderThan12Periods,
    UnusualVatRate,
    VatWithoutBase,
    NegativeInvoice,
    PositiveCreditNote,
    DuplicateDocument,
}

/// <summary>A data-quality finding on a single record (independent of the other side).</summary>
public sealed record RecordIssue(DiaryRecord Record, IssueKind Kind, DiffSeverity Severity, string Message)
{
    public string KindText => RecordChecks.KindText(Kind);
}

/// <summary>Record-level checks that catch errors even when both diaries agree with each other.</summary>
public static class RecordChecks
{
    private static readonly decimal[] VatRates = [0.20m, 0.09m, 0m];

    public static IReadOnlyList<RecordIssue> Run(
        IEnumerable<DiaryRecord> napIn,
        IEnumerable<DiaryRecord> accIn,
        IEnumerable<DocGroup> napGroups,
        IEnumerable<DocGroup> accGroups)
    {
        var list = new List<RecordIssue>();
        foreach (var r in napIn.Concat(accIn)) Check(r, list);

        foreach (var g in napGroups.Concat(accGroups).Where(g => g.IsMultiLine))
        {
            var rows = string.Join(", ", g.Lines.Select(l => l.SourceRow));
            list.Add(new RecordIssue(g.First, IssueKind.DuplicateDocument, DiffSeverity.Warning,
                $"Документът е записан {g.Lines.Count} пъти в {Fmt.Side(g.Side)} (периоди: {g.PeriodText}; редове във файла: {rows})."));
        }

        return list
            .OrderBy(i => i.Record.Side)
            .ThenByDescending(i => i.Severity)
            .ThenBy(i => i.Record.EffectivePeriod?.Index ?? 0)
            .ThenBy(i => i.Record.SourceRow)
            .ToList();
    }

    private static void Check(DiaryRecord r, List<RecordIssue> list)
    {
        void Add(IssueKind kind, DiffSeverity severity, string message) => list.Add(new RecordIssue(r, kind, severity, message));

        var cp = r.Counterparty;
        if (cp.Kind == CounterpartyIdKind.Empty)
        {
            Add(IssueKind.MissingCounterpartyId, DiffSeverity.Warning, "Липсва идентификационен номер на контрагента.");
        }
        else if (cp.Kind == CounterpartyIdKind.Bulgarian && !CounterpartyIds.IsValidBulgarian(cp.Key))
        {
            Add(IssueKind.InvalidBulgarianId, DiffSeverity.Warning, cp.Key.Length is 9 or 10 or 13
                ? $"„{r.CounterpartyId}“ – невалидна контролна цифра на ЕИК/ЕГН."
                : $"„{r.CounterpartyId}“ – невалидна дължина за ЕИК/ЕГН ({cp.Key.Length} цифри).");
        }

        if (r.DocNoKey.Length == 0) Add(IssueKind.MissingDocNo, DiffSeverity.Warning, "Липсва номер на документа.");
        if (r.DocKind == DocKind.Unknown) Add(IssueKind.UnknownDocType, DiffSeverity.Info, $"Неразпознат вид документ „{r.DocTypeText}“.");

        if (r.DocDate is not { } date)
        {
            Add(IssueKind.MissingDate, DiffSeverity.Warning, "Липсва или е невалидна датата на документа.");
        }
        else if (r.HasKnownPeriod && r.Period is { } period)
        {
            if (date > period.LastDay)
            {
                Add(IssueKind.DocDateAfterPeriod, DocKinds.IsSelfAssessed(r.DocKind) ? DiffSeverity.Info : DiffSeverity.Warning,
                    $"Датата на документа {Fmt.Date(date)} е след края на периода {period}.");
            }
            else
            {
                int lag = YearMonth.MonthsBetween(YearMonth.From(date), period);
                if (lag > 12)
                {
                    Add(IssueKind.DocOlderThan12Periods, DiffSeverity.Warning,
                        $"Документ от {Fmt.Date(date)}, включен в {period} – {lag} периода по-късно (над 12, чл. 72 ЗДДС).");
                }
            }
        }

        var b = r[AmountCol.C10];
        var v = r[AmountCol.C11];
        if (b != 0m)
        {
            var tolerance = 0.02m + Math.Abs(b) * 0.00005m;
            bool rateOk = VatRates.Any(rate => Math.Abs(v - Math.Round(b * rate, 2, MidpointRounding.AwayFromZero)) <= tolerance);
            if (!rateOk)
            {
                var pct = (v / b * 100m).ToString("0.##", Fmt.Bg);
                Add(IssueKind.UnusualVatRate, DiffSeverity.Info,
                    $"ДДС {Fmt.Money(v)} е {pct}% от ДО {Fmt.Money(b)} (очаквано 20% или 9%).");
            }
        }
        else if (v != 0m)
        {
            Add(IssueKind.VatWithoutBase, DiffSeverity.Warning, $"ДДС {Fmt.Money(v)} в кол. 11 без данъчна основа в кол. 10.");
        }

        if (DocKinds.IsInvoice(r.DocKind) && r.Total < 0)
            Add(IssueKind.NegativeInvoice, DiffSeverity.Info, "Фактура с отрицателна сума (корекциите се правят с кредитно известие).");
        if (DocKinds.IsCreditNote(r.DocKind) && r.Total > 0)
            Add(IssueKind.PositiveCreditNote, DiffSeverity.Info, "Кредитно известие с положителна сума.");
    }

    public static string KindText(IssueKind kind) => kind switch
    {
        IssueKind.InvalidBulgarianId => "Невалиден ЕИК/ЕГН",
        IssueKind.MissingCounterpartyId => "Липсва ИН",
        IssueKind.MissingDocNo => "Липсва номер",
        IssueKind.MissingDate => "Липсва дата",
        IssueKind.UnknownDocType => "Неразпознат вид",
        IssueKind.DocDateAfterPeriod => "Дата след периода",
        IssueKind.DocOlderThan12Periods => "Над 12 периода",
        IssueKind.UnusualVatRate => "Нестандартна ставка",
        IssueKind.VatWithoutBase => "ДДС без основа",
        IssueKind.NegativeInvoice => "Отрицателна фактура",
        IssueKind.PositiveCreditNote => "Положително КИ",
        IssueKind.DuplicateDocument => "Дублиран документ",
        _ => kind.ToString(),
    };
}
