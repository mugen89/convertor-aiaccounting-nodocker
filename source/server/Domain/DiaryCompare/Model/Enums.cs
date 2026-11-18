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

/// <summary>Which side of the comparison a record comes from.</summary>
public enum DiarySide
{
    /// <summary>The diary as submitted to / received from НАП (the reference).</summary>
    Nap,

    /// <summary>The diary exported from the accounting software.</summary>
    Accounting,
}

/// <summary>Where a record's diary period came from.</summary>
public enum PeriodSource
{
    /// <summary>The period is stated on the row itself (e.g. Год.|Месец columns).</summary>
    Row,

    /// <summary>The period comes from the file/block header (e.g. "5`2025г.").</summary>
    FileHeader,

    /// <summary>The period is unknown and was derived from the document date.</summary>
    DocumentDate,
}

/// <summary>Amount columns of the VAT purchase diary (Дневник за покупките).</summary>
public enum AmountCol
{
    C9 = 0,
    C10,
    C11,
    C12,
    C13,
    C14,
    C15,
}

public static class AmountCols
{
    public const int Count = 7;

    public static readonly AmountCol[] All =
    [
        AmountCol.C9, AmountCol.C10, AmountCol.C11, AmountCol.C12, AmountCol.C13, AmountCol.C14, AmountCol.C15,
    ];

    /// <summary>Column number as printed in the diary ("9" … "15").</summary>
    public static string Label(AmountCol c) => ((int)c + 9).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static string Description(AmountCol c) => c switch
    {
        AmountCol.C9 => "ДО и данък без право на данъчен кредит",
        AmountCol.C10 => "ДО с право на пълен данъчен кредит",
        AmountCol.C11 => "ДДС с право на пълен данъчен кредит",
        AmountCol.C12 => "ДО с право на частичен данъчен кредит",
        AmountCol.C13 => "ДДС с право на частичен данъчен кредит",
        AmountCol.C14 => "Годишна корекция по чл. 73, ал. 8 ЗДДС",
        AmountCol.C15 => "ДО на стоки от посредник в тристранна операция",
        _ => "",
    };

    public static string ShortDescription(AmountCol c) => c switch
    {
        AmountCol.C9 => "без право на ДК",
        AmountCol.C10 => "ДО пълен ДК",
        AmountCol.C11 => "ДДС пълен ДК",
        AmountCol.C12 => "ДО частичен ДК",
        AmountCol.C13 => "ДДС частичен ДК",
        AmountCol.C14 => "годишна корекция",
        AmountCol.C15 => "тристранна операция",
        _ => "",
    };
}
