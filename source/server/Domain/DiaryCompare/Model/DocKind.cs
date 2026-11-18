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
using System.Globalization;
using System.Text.RegularExpressions;

namespace DiaryCompare.Core.Model;

/// <summary>VAT document type codes (ППЗДДС).</summary>
public enum DocKind
{
    Unknown = 0,
    Invoice = 1,
    DebitNote = 2,
    CreditNote = 3,
    Customs = 7,
    Protocol = 9,
    InvoiceCash = 11,
    DebitNoteCash = 12,
    CreditNoteCash = 13,
    Protocol91 = 91,
    Protocol92 = 92,
    Protocol93 = 93,
    Protocol94 = 94,
    Protocol95 = 95,
}

public static partial class DocKinds
{
    [GeneratedRegex(@"^0?(\d{1,2})(?!\d)")]
    private static partial Regex LeadingCodeRx();

    /// <summary>Parses a document type from its name ("Кредитно известие") or code ("03", "03 - Кредитно известие").</summary>
    public static DocKind Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DocKind.Unknown;
        var s = text.Trim().ToLowerInvariant();

        var m = LeadingCodeRx().Match(s);
        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var code)
                      && code != 0 && Enum.IsDefined(typeof(DocKind), code))
        {
            return (DocKind)code;
        }

        bool cash = s.Contains("касов", StringComparison.Ordinal);
        if (s.Contains("кредитно", StringComparison.Ordinal)) return cash ? DocKind.CreditNoteCash : DocKind.CreditNote;
        if (s.Contains("дебитно", StringComparison.Ordinal)) return cash ? DocKind.DebitNoteCash : DocKind.DebitNote;
        if (s.Contains("митни", StringComparison.Ordinal)) return DocKind.Customs;
        if (s.Contains("протокол", StringComparison.Ordinal))
        {
            if (s.Contains("151г", StringComparison.Ordinal)) return DocKind.Protocol92;
            if (s.Contains("151в", StringComparison.Ordinal)) return DocKind.Protocol91;
            return DocKind.Protocol;
        }
        if (s.Contains("фактура", StringComparison.Ordinal)) return cash ? DocKind.InvoiceCash : DocKind.Invoice;
        if (s.Contains("друг документ", StringComparison.Ordinal)) return DocKind.Protocol;
        return DocKind.Unknown;
    }

    /// <summary>Web edition (2026-11-17): the same kind of document, one under cash accounting (11 / 12 / 13), the other not.</summary>
    public static bool CashCounterparts(DocKind x, DocKind y) =>
        (x, y) is (DocKind.Invoice, DocKind.InvoiceCash) or (DocKind.InvoiceCash, DocKind.Invoice)
            or (DocKind.DebitNote, DocKind.DebitNoteCash) or (DocKind.DebitNoteCash, DocKind.DebitNote)
            or (DocKind.CreditNote, DocKind.CreditNoteCash) or (DocKind.CreditNoteCash, DocKind.CreditNote);

    public static string Code(DocKind kind) =>
        kind == DocKind.Unknown ? "??" : ((int)kind).ToString("00", CultureInfo.InvariantCulture);

    public static string Name(DocKind kind) => kind switch
    {
        DocKind.Invoice => "Фактура",
        DocKind.DebitNote => "Дебитно известие",
        DocKind.CreditNote => "Кредитно известие",
        DocKind.Customs => "Митнически документ",
        DocKind.Protocol => "Протокол / друг документ",
        DocKind.InvoiceCash => "Фактура (касова отчетност)",
        DocKind.DebitNoteCash => "Дебитно известие (касова отчетност)",
        DocKind.CreditNoteCash => "Кредитно известие (касова отчетност)",
        DocKind.Protocol91 => "Протокол по чл. 151в, ал. 3",
        DocKind.Protocol92 => "Протокол по чл. 151г, ал. 8",
        DocKind.Protocol93 => "Протокол по чл. 151в, ал. 7",
        DocKind.Protocol94 => "Протокол по чл. 151в, ал. 7 (спец. режим)",
        DocKind.Protocol95 => "Протокол за безвъзмездно предоставени храни",
        _ => "Неизвестен",
    };

    public static bool IsCreditNote(DocKind kind) => kind is DocKind.CreditNote or DocKind.CreditNoteCash;

    public static bool IsInvoice(DocKind kind) => kind is DocKind.Invoice or DocKind.InvoiceCash;

    /// <summary>Self-issued documents (protocols, customs) whose date may legitimately fall after the period.</summary>
    public static bool IsSelfAssessed(DocKind kind) =>
        kind is DocKind.Protocol or DocKind.Customs or DocKind.Protocol91 or DocKind.Protocol92
            or DocKind.Protocol93 or DocKind.Protocol94 or DocKind.Protocol95;
}
