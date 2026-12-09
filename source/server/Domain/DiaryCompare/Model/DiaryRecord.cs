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
namespace DiaryCompare.Core.Model;

/// <summary>
/// One line of a VAT purchase diary, normalized from any supported source format.
/// </summary>
public sealed class DiaryRecord
{
    private DocKind? _docKind;
    private string? _docNoKey;
    private CounterpartyKey? _counterparty;
    private string? _typeKey;
    private Col8aKind? _col8aKind;

    /// <summary>Unique id within a loaded session (assigned by the importer).</summary>
    public int Id { get; set; }

    public required DiarySide Side { get; init; }

    /// <summary>File name the record was read from.</summary>
    public required string SourceFile { get; init; }

    /// <summary>1-based row / line number in the source file.</summary>
    public int SourceRow { get; init; }

    /// <summary>Diary (tax) period. Null when the source does not state it.</summary>
    public YearMonth? Period { get; init; }

    public PeriodSource PeriodSource { get; init; }

    /// <summary>"№" – sequence number of the line in the diary.</summary>
    public int? LineNo { get; init; }

    /// <summary>"Клон" – branch number.</summary>
    public string Branch { get; init; } = "";

    /// <summary>Document type as written in the source.</summary>
    public string DocTypeText { get; init; } = "";

    public string DocNo { get; init; } = "";

    public DateOnly? DocDate { get; init; }

    /// <summary>"ИН по ЗДДС" / ЕИК of the supplier as written in the source.</summary>
    public string CounterpartyId { get; init; } = "";

    public string CounterpartyName { get; init; } = "";

    /// <summary>
    /// Web edition (2026-11-30): the name filled its fixed-width field (ПОКУПКИ.TXT: 50 characters) and may be cut short –
    /// a name on the other side that begins with it is the same name.
    /// </summary>
    public bool NameCut { get; init; }

    /// <summary>"Вид на стоката / услугата".</summary>
    public string Description { get; init; } = "";

    /// <summary>Column 8а exactly as written in the source – a code or an amount, see <see cref="Col8aValues"/>.</summary>
    public string Col8a { get; init; } = "";

    /// <summary>
    /// How 8а is understood for this record. The importer sets it per file (all values of a file are read the same way);
    /// otherwise it is derived from the value itself.
    /// </summary>
    public Col8aKind Col8aKind
    {
        get => _col8aKind ??= Col8aValues.Classify(Col8a);
        set => _col8aKind = value;
    }

    /// <summary>Amounts for columns 9–15, indexed by <see cref="AmountCol"/>.</summary>
    public decimal[] Amounts { get; init; } = new decimal[AmountCols.Count];

    /// <summary>
    /// Web edition (2026-11-17): a supplier's declaration from NAP's „Справка за обявени продажби от регистрирани по ЗДДС
    /// лица към ЗЛ“ – a base and a VAT amount only (no 8а, branch or credit split); the period is the supplier's.
    /// </summary>
    public bool Declared { get; init; }

    public decimal this[AmountCol column] => Amounts[(int)column];

    /// <summary>Sum of columns 9–15 (same definition as the original VBA tool).</summary>
    public decimal Total
    {
        get
        {
            decimal sum = 0;
            foreach (var a in Amounts) sum += a;
            return sum;
        }
    }

    /// <summary>VAT claimed as tax credit: column 11 + column 13.</summary>
    public decimal VatCredit => Amounts[(int)AmountCol.C11] + Amounts[(int)AmountCol.C13];

    /// <summary>Tax base with tax-credit right: column 10 + column 12.</summary>
    public decimal TaxBase => Amounts[(int)AmountCol.C10] + Amounts[(int)AmountCol.C12];

    public DocKind DocKind => _docKind ??= DocKinds.Parse(DocTypeText);

    public string DocNoKey => _docNoKey ??= Keys.DocNo(DocNo);

    public CounterpartyKey Counterparty => _counterparty ??= CounterpartyIds.Normalize(CounterpartyId);

    /// <summary>Document type key: the numeric code, or the raw text for unknown types.</summary>
    public string TypeKey => _typeKey ??= DocKind == DocKind.Unknown
        ? "?" + Keys.Text(DocTypeText)
        : DocKinds.Code(DocKind);

    /// <summary>The period used for filtering: the diary period, or the document month when the period is unknown.</summary>
    public YearMonth? EffectivePeriod => Period ?? (DocDate is { } d ? YearMonth.From(d) : null);

    /// <summary>True when the diary period is really known (not derived from the document date).</summary>
    public bool HasKnownPeriod => Period is not null && PeriodSource != PeriodSource.DocumentDate;

    public string SourceRef => $"{SourceFile}: ред {SourceRow}";

    /// <summary>Computes the cached keys up-front, so the record can safely be read from several threads afterwards.</summary>
    public void PrepareKeys()
    {
        _ = DocKind;
        _ = DocNoKey;
        _ = Counterparty;
        _ = TypeKey;
        _ = Col8aKind;
    }

    public override string ToString() =>
        $"{Side} {EffectivePeriod} {DocTypeText} {DocNo} {DocDate} {CounterpartyId} {Total}";
}
