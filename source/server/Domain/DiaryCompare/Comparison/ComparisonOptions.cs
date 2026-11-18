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

public sealed class ComparisonOptions
{
    /// <summary>First diary period to inspect (inclusive). Null = no lower bound.</summary>
    public YearMonth? From { get; init; }

    /// <summary>Last diary period to inspect (inclusive). Null = no upper bound.</summary>
    public YearMonth? To { get; init; }

    /// <summary>Maximum absolute difference per amount that is still treated as equal (rounding).</summary>
    public decimal Tolerance { get; init; }

    /// <summary>Report different counterparty names (informational).</summary>
    public bool CompareNames { get; init; } = true;

    /// <summary>Report different "вид стока / услуга" texts (informational).</summary>
    public bool CompareDescriptions { get; init; }

    /// <summary>Allow the weakest matching stage: same counterparty and amount, close dates, different number.</summary>
    public bool WeakMatching { get; init; } = true;

    /// <summary>Max days between document dates for the weak matching stage.</summary>
    public int WeakMatchMaxDays { get; init; } = 20;

    /// <summary>
    /// Web edition (2026-11-17, an accountant's note): against NAP's report, how many months after the document's month the
    /// books may still take it (чл. 72 ЗДДС: the period of the document and the 12 after it). Within it a different month is
    /// information – „Само период“ when it is the only difference; later is a warning; before the document's month is an
    /// error. Not used when the НАП side is a diary (there any period difference is a discrepancy).
    /// </summary>
    public int PeriodDelayMonths { get; init; } = 12;

    /// <summary>
    /// Web edition (2026-11-17): set apart („Не се очакват в НАП“) the accounting documents NAP's report cannot hold –
    /// self-charge protocols, customs documents, foreign suppliers, and unmatched documents dated outside the report's
    /// months. Off by default (the owner): they are then compared like any other document.
    /// </summary>
    public bool SetApartNotInReport { get; init; }

    /// <summary>How column 8а is compared: detected per file (default), always as a code, or always as an amount.</summary>
    public Col8aMode Col8aMode { get; init; } = Col8aMode.Auto;

    public bool InWindow(YearMonth? period) =>
        period is not { } p || ((From is null || p >= From.Value) && (To is null || p <= To.Value));

    public string WindowLabel => YearMonth.FormatRange(From, To);
}
