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
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Comparison;

/// <summary>Field-by-field comparison of two paired document groups.</summary>
internal static class DiffEngine
{
    public static List<Difference> Compare(DocGroup n, DocGroup a, ComparisonOptions o)
    {
        var list = new List<Difference>();
        var nf = n.First;
        var af = a.First;
        // Web edition (2026-11-17): a supplier's declaration from NAP's report, not a diary the company filed
        bool declared = nf.Declared;

        if (n.PeriodKnown && a.PeriodKnown && !n.Periods.SequenceEqual(a.Periods))
        {
            var (severity, note) = declared ? DeclaredPeriod(n, a, o) : (DiffSeverity.Critical, null);
            list.Add(new Difference(DiffKind.Period, severity, "Период", n.PeriodText, a.PeriodText) { Note = note });
        }

        if (n.TypeKey != a.TypeKey)
        {
            // web edition (2026-11-17): against NAP's report, cash accounting on one side only (11 / 12 / 13 against
            // 01 / 02 / 03) is a different VAT treatment of the same document – information, listed apart
            bool cash = declared && DocKinds.CashCounterparts(nf.DocKind, af.DocKind);
            list.Add(new Difference(DiffKind.DocType, cash ? DiffSeverity.Info : DiffSeverity.Warning, "Вид документ", nf.DocTypeText, af.DocTypeText)
            {
                VatTreatment = cash,
            });
        }

        if (n.DocNoKey != a.DocNoKey)
            list.Add(new Difference(DiffKind.DocNo, DiffSeverity.Warning, "Номер", nf.DocNo, af.DocNo));

        var nc = n.Counterparty;
        var ac = a.Counterparty;
        if (nc.MatchKey != ac.MatchKey)
        {
            list.Add(new Difference(DiffKind.CounterpartyId, DiffSeverity.Warning, "ИН", nf.CounterpartyId, af.CounterpartyId));
        }
        else if (nc.Folded != ac.Folded && !declared) // NAP's report writes the ИН without „BG“
        {
            var note = nc.Kind == CounterpartyIdKind.Placeholder ? "ИН (заместващ)" : "ИН (запис)";
            list.Add(new Difference(DiffKind.CounterpartyIdFormat, DiffSeverity.Info, note, nf.CounterpartyId, af.CounterpartyId));
        }

        if (n.DocDate != a.DocDate)
            list.Add(new Difference(DiffKind.DocDate, DiffSeverity.Warning, "Дата", Fmt.Date(n.DocDate), Fmt.Date(a.DocDate)));

        // a declaration knows the base and the VAT, not the credit the company takes: the same amounts booked without
        // credit (кол. 9) or with partial credit (кол. 12 / 13) are a matter of the company's books
        var creditBooking = declared ? DeclaredCreditBooking(n, a, o.Tolerance) : null;
        var columnSeverity = creditBooking is null ? DiffSeverity.Critical : DiffSeverity.Info;
        bool columnDiff = false;
        foreach (var c in AmountCols.All)
        {
            var dn = n[c];
            var da = a[c];
            if (Math.Abs(da - dn) > o.Tolerance)
            {
                columnDiff = true;
                list.Add(new Difference(DiffKind.Amount, columnSeverity, "Кол. " + AmountCols.Label(c),
                    Fmt.Money(dn), Fmt.Money(da), da - dn, c));
            }
        }

        var totalDelta = a.Total - n.Total;
        if (Math.Abs(totalDelta) > o.Tolerance)
        {
            list.Add(new Difference(DiffKind.Total, DiffSeverity.Critical, "Общо", Fmt.Money(n.Total), Fmt.Money(a.Total), totalDelta));
        }
        else if (columnDiff)
        {
            list.Add(new Difference(DiffKind.ColumnDistribution, DiffSeverity.Info, "Разпределение",
                creditBooking is null ? "Общата сума съвпада" : "обявено с ДДС", creditBooking ?? "разлика по колони", 0m)
            {
                VatTreatment = creditBooking is not null,
            });
        }

        if (n.Lines.Count != a.Lines.Count)
        {
            list.Add(new Difference(DiffKind.LineCount, DiffSeverity.Warning, "Брой редове",
                n.Lines.Count.ToString(CultureInfo.InvariantCulture), a.Lines.Count.ToString(CultureInfo.InvariantCulture)));
        }

        // NAP's report has no 8а and no branch
        if (!declared && Compare8a(n, a, o) is { } diff8a) list.Add(diff8a);

        if (!declared && NormBranch(nf.Branch) != NormBranch(af.Branch))
            list.Add(new Difference(DiffKind.Branch, DiffSeverity.Info, "Клон", nf.Branch, af.Branch));

        if (o.CompareNames && !SameName(nf, af))
            list.Add(new Difference(DiffKind.Name, DiffSeverity.Info, "Контрагент", nf.CounterpartyName, af.CounterpartyName));

        if (o.CompareDescriptions && Keys.Text(nf.Description) != Keys.Text(af.Description))
            list.Add(new Difference(DiffKind.Description, DiffSeverity.Info, "Вид стока / услуга", nf.Description, af.Description));

        return list;
    }

    /// <summary>
    /// Column 8а: compared as an amount when either side holds an amount (with the tolerance), otherwise as a code
    /// ("01" = "1"). Amounts in 8а are not part of the total, so they are reported on their own.
    /// </summary>
    private static Difference? Compare8a(DocGroup n, DocGroup a, ComparisonOptions o)
    {
        var kn = Strongest8a(n, o.Col8aMode);
        var ka = Strongest8a(a, o.Col8aMode);
        if (kn == Col8aKind.Empty && ka == Col8aKind.Empty) return null;

        if (kn == Col8aKind.Amount || ka == Col8aKind.Amount)
        {
            // Once either side holds an amount, every numeric value is read as an amount ("50" = "50,00").
            var vn = SumNumeric8a(n);
            var va = SumNumeric8a(a);
            if (Math.Abs(va - vn) <= o.Tolerance) return null;
            return new Difference(DiffKind.Col8a, DiffSeverity.Critical, "Кол. 8а", Fmt.Money(vn), Fmt.Money(va), va - vn);
        }

        var cn = Codes8a(n);
        var ca = Codes8a(a);
        return cn == ca ? null : new Difference(DiffKind.Col8a, DiffSeverity.Warning, "Кол. 8а (код)", Raw8a(n), Raw8a(a));
    }

    /// <summary>Amount wins over code, code over empty.</summary>
    internal static Col8aKind Strongest8a(DocGroup g, Col8aMode mode)
    {
        var best = Col8aKind.Empty;
        foreach (var line in g.Lines)
        {
            var k = Col8aValues.Effective(line, mode);
            if (k == Col8aKind.Amount) return k;
            if (k == Col8aKind.Code) best = k;
        }
        return best;
    }

    private static decimal SumNumeric8a(DocGroup g) => g.Lines.Sum(Col8aValues.Amount);

    private static string Codes8a(DocGroup g) =>
        string.Join(",", g.Lines.Select(l => Col8aValues.NormalizeCode(l.Col8a)).Where(c => c.Length > 0 && c != "0").Distinct().OrderBy(c => c, StringComparer.Ordinal));

    private static string Raw8a(DocGroup g) =>
        string.Join(", ", g.Lines.Select(l => l.Col8a.Trim()).Where(c => c.Length > 0).Distinct());


    /// <summary>
    /// Web edition (2026-11-17, an accountant's note: "we are allowed to process a document up to some months after; a real
    /// issue is if that period is before the document date"). The books may take a document in the month of its date or up
    /// to <see cref="ComparisonOptions.PeriodDelayMonths"/> after it – information (the supplier's own month does not matter
    /// here); later is a warning; a month before the document's date makes no sense – critical. The document's date is the
    /// earlier of the two sides' dates (a differing date is its own difference), else the declared period.
    /// </summary>
    private static (DiffSeverity Severity, string? Note) DeclaredPeriod(DocGroup n, DocGroup a, ComparisonOptions o)
    {
        if (a.Periods.Count == 0) return (DiffSeverity.Warning, null);
        DateOnly? date = n.DocDate is { } nd && a.DocDate is { } ad ? (nd < ad ? nd : ad) : n.DocDate ?? a.DocDate;
        YearMonth? docMonth = date is { } d ? YearMonth.From(d) : n.Periods.Count > 0 ? n.Periods[0] : null;
        if (docMonth is not { } month) return (DiffSeverity.Warning, null);
        int delay = YearMonth.MonthsBetween(month, a.Periods[0]);
        if (delay < 0)
            return (DiffSeverity.Critical, date is { } dd ? $"преди датата на документа {Fmt.Date(dd)}" : $"преди месеца на документа {month}");
        if (delay == 0) return (DiffSeverity.Info, "в месеца на документа");
        string note = $"+{delay} мес. след датата на документа, допустимо до {o.PeriodDelayMonths}";
        return (delay <= o.PeriodDelayMonths ? DiffSeverity.Info : DiffSeverity.Warning, note);
    }

    /// <summary>
    /// Web edition (2026-11-17): how the accounting side books exactly the declared amounts without full credit –
    /// everything in кол. 9 (no credit), or the base in кол. 12 and the VAT in кол. 13 (partial credit); null otherwise.
    /// </summary>
    private static string? DeclaredCreditBooking(DocGroup n, DocGroup a, decimal tolerance)
    {
        bool Eq(decimal x, decimal y) => Math.Abs(x - y) <= tolerance;
        if (!Eq(a.Total, n.Total) || !Eq(a[AmountCol.C14], 0m) || !Eq(a[AmountCol.C15], 0m)) return null;
        if (Eq(a[AmountCol.C10], 0m) && Eq(a[AmountCol.C11], 0m) && Eq(a[AmountCol.C12], 0m) && Eq(a[AmountCol.C13], 0m))
            return "кол. 9 – без право на данъчен кредит";
        if (Eq(a[AmountCol.C9], 0m) && Eq(a[AmountCol.C10], 0m) && Eq(a[AmountCol.C11], 0m)
            && Eq(a[AmountCol.C12], n[AmountCol.C9] + n[AmountCol.C10]) && Eq(a[AmountCol.C13], n[AmountCol.C11]))
            return "кол. 12 и 13 – частичен данъчен кредит";
        return null;
    }

    /// <summary>
    /// The names, tolerant as before (case, punctuation, alphabet look-alikes); web edition (2026-11-30): a name cut at its
    /// field's width (<see cref="DiaryRecord.NameCut"/>, ПОКУПКИ.TXT) is the same as a full name that begins with it.
    /// </summary>
    private static bool SameName(DiaryRecord n, DiaryRecord a)
    {
        var kn = Keys.Text(n.CounterpartyName);
        var ka = Keys.Text(a.CounterpartyName);
        if (kn == ka) return true;
        return (a.NameCut && ka.Length > 0 && kn.StartsWith(ka, StringComparison.Ordinal))
               || (n.NameCut && kn.Length > 0 && ka.StartsWith(kn, StringComparison.Ordinal));
    }

    private static string NormBranch(string s)
    {
        var t = s.Trim();
        return t.Length == 0 ? "0" : t.TrimStart('0') is { Length: > 0 } x ? x : "0";
    }
}
