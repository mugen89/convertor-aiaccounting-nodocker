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

public enum ResultCategory
{
    /// <summary>Same document on both sides, no relevant differences.</summary>
    Match,

    /// <summary>Same document (by key), but with differences in amounts, date, period, type…</summary>
    Different,

    /// <summary>Paired by a fallback rule (wrong number / ИН / similar number…). Needs a human look.</summary>
    Probable,

    /// <summary>The counterpart exists on the other side, but in a period outside the selected window.</summary>
    OtherPeriod,

    OnlyNap,
    OnlyAccounting,
    /// <summary>
    /// Web edition (2026-11-17): in the accounting diary, but NAP's report of the suppliers' declarations cannot hold it –
    /// a self-charge protocol, a customs document, a foreign supplier. Listed apart: not an issue, not in the totals.
    /// </summary>
    NotInReport,

    /// <summary>
    /// Web edition (2026-11-17, an accountant's note): the same document, and the only difference that matters is the month –
    /// booked within the allowed delay after the document's date (<see cref="ComparisonOptions.PeriodDelayMonths"/>). Not an
    /// issue; listed apart so that the main list can leave it out.
    /// </summary>
    PeriodOnly,
}

/// <summary>How a pair was found – ordered from the most common to the most obscure case.</summary>
public enum MatchMethod
{
    None,
    /// <summary>ИН + номер + вид документ.</summary>
    Exact,
    /// <summary>ИН + номер, different document type.</summary>
    DocTypeDiffers,
    /// <summary>ИН + дата + сума, different document number.</summary>
    DocNoDiffers,
    /// <summary>Номер + дата + сума, different counterparty ИН.</summary>
    CounterpartyDiffers,
    /// <summary>Same ИН, similar number (typo) and same amount or date.</summary>
    DocNoSimilar,
    /// <summary>Same ИН and amount, close dates.</summary>
    Weak,
    /// <summary>Found outside the selected period window.</summary>
    OtherPeriod,
}

public enum DiffKind
{
    Period,
    DocDate,
    DocType,
    DocNo,
    CounterpartyId,
    CounterpartyIdFormat,
    Amount,
    Total,
    ColumnDistribution,
    LineCount,
    Col8a,
    Branch,
    Name,
    Description,
}

public enum DiffSeverity
{
    Info,
    Warning,
    Critical,
}

/// <param name="Delta">Accounting − НАП, for amounts.</param>
public sealed record Difference(
    DiffKind Kind,
    DiffSeverity Severity,
    string Field,
    string NapValue,
    string AccValue,
    decimal? Delta = null,
    AmountCol? Column = null)
{
    /// <summary>Web edition (2026-11-17): why the difference has its severity – for a period, e.g. „+2 мес. след датата на документа, допустимо до 12“.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// Web edition (2026-11-17): the difference is a different VAT treatment of the same document – the declared VAT booked
    /// without credit (кол. 9) or with partial credit (кол. 12 / 13), or cash accounting on one side only. Information;
    /// such documents keep their status and are listed apart („Различно ДДС третиране“).
    /// </summary>
    public bool VatTreatment { get; init; }
}

/// <summary>All in-scope lines of one side that share the same document key (normally a single line).</summary>
public sealed class DocGroup
{
    public DocGroup(DiarySide side, IReadOnlyList<DiaryRecord> lines, bool outOfWindow)
    {
        if (lines.Count == 0) throw new ArgumentException("Empty group.", nameof(lines));
        Side = side;
        Lines = lines;
        OutOfWindow = outOfWindow;

        Amounts = new decimal[AmountCols.Count];
        foreach (var line in lines)
        {
            for (int i = 0; i < Amounts.Length; i++) Amounts[i] += line.Amounts[i];
        }
        Total = Amounts.Sum();
        VatCredit = Amounts[(int)AmountCol.C11] + Amounts[(int)AmountCol.C13];
        TaxBase = Amounts[(int)AmountCol.C10] + Amounts[(int)AmountCol.C12];
        Periods = lines.Select(l => l.EffectivePeriod).OfType<YearMonth>().Distinct().OrderBy(p => p).ToList();
        PeriodKnown = lines.All(l => l.HasKnownPeriod);
        Order = lines.Min(l => l.Id);

        var first = lines[0];
        Counterparty = first.Counterparty;
        CpMatchKey = first.Counterparty.MatchKey;
        DocNoKey = first.DocNoKey;
        TypeKey = first.TypeKey;
        DocDate = first.DocDate;
        StrictKey = KeyOf(first);
    }

    public static string KeyOf(DiaryRecord r) => $"{r.Counterparty.MatchKey}|{r.DocNoKey}|{r.TypeKey}";

    public DiarySide Side { get; }
    public IReadOnlyList<DiaryRecord> Lines { get; }
    public DiaryRecord First => Lines[0];
    public bool OutOfWindow { get; }
    public decimal[] Amounts { get; }
    public decimal this[AmountCol c] => Amounts[(int)c];
    public decimal Total { get; }
    public decimal VatCredit { get; }
    public decimal TaxBase { get; }
    public IReadOnlyList<YearMonth> Periods { get; }
    public bool PeriodKnown { get; }
    public int Order { get; }
    public CounterpartyKey Counterparty { get; }
    public string CpMatchKey { get; }
    public string DocNoKey { get; }
    public string TypeKey { get; }
    public DateOnly? DocDate { get; }
    public string StrictKey { get; }
    public bool IsMultiLine => Lines.Count > 1;
    public bool Matched { get; set; }

    public string PeriodText => YearMonth.FormatList(Periods);
}

/// <summary>One row of the comparison result: a pair of document groups, or a document found on one side only.</summary>
public sealed class ResultItem
{
    public int Id { get; set; }
    public ResultCategory Category { get; set; }
    public MatchMethod Method { get; init; }
    public DocGroup? Nap { get; init; }
    public DocGroup? Acc { get; init; }
    public List<Difference> Differences { get; } = [];

    /// <summary>Extra explanation (e.g. "the same number exists for another supplier").</summary>
    public string? Hint { get; set; }

    /// <summary>Short Bulgarian description of the differences.</summary>
    public string Summary { get; set; } = "";

    /// <summary>Web edition: the НАП side is NAP's report of the suppliers' declarations ("the supplier declared …").</summary>
    public bool NapDeclared { get; set; }

    /// <summary>Web edition: why a <see cref="ResultCategory.NotInReport"/> document cannot be in NAP's report, when it is not its kind.</summary>
    public string? NotInReportReason { get; set; }

    public DocGroup Main => (Nap ?? Acc)!;
    public DiaryRecord Reference => Main.First;

    public decimal NapTotal => Nap?.Total ?? 0m;
    public decimal AccTotal => Acc?.Total ?? 0m;
    public decimal DeltaTotal => AccTotal - NapTotal;
    public decimal NapVat => Nap?.VatCredit ?? 0m;
    public decimal AccVat => Acc?.VatCredit ?? 0m;
    public decimal DeltaVat => AccVat - NapVat;

    /// <summary>
    /// Effect on the selected period window: in-window accounting VAT − in-window НАП VAT.
    /// Summed over all items this equals the difference of the window totals.
    /// </summary>
    public decimal WindowDeltaVat =>
        (Acc is { OutOfWindow: false } a ? a.VatCredit : 0m) - (Nap is { OutOfWindow: false } n ? n.VatCredit : 0m);

    public bool HasDuplicates => (Nap?.IsMultiLine ?? false) || (Acc?.IsMultiLine ?? false);

    /// <summary>Web edition (2026-11-17): „Различно ДДС третиране“ – see <see cref="Difference.VatTreatment"/>.</summary>
    public bool DifferentVatTreatment => Differences.Any(d => d.VatTreatment);
    public bool HasDiff(DiffKind kind) => Differences.Any(d => d.Kind == kind);
    public DiffSeverity? MaxSeverity => Differences.Count == 0 ? null : Differences.Max(d => d.Severity);
    public bool IsIssue => Category is not (ResultCategory.Match or ResultCategory.PeriodOnly or ResultCategory.NotInReport);

    public YearMonth? SortPeriod => Main.Periods.Count > 0 ? Main.Periods[0] : null;

    public bool Touches(YearMonth period) =>
        (Nap?.Periods.Contains(period) ?? false) || (Acc?.Periods.Contains(period) ?? false);
}
