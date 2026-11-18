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

/// <summary>Which side is to be corrected (the other side is taken as correct).</summary>
public enum CorrectionTarget
{
    /// <summary>The diary filed with НАП is correct – list what to change in the accounting software.</summary>
    Accounting,

    /// <summary>The accounting software is correct – list what to correct in the diary for НАП.</summary>
    Nap,
}

/// <param name="Action">What to do, in plain Bulgarian.</param>
/// <param name="NapText">Short description of the НАП side (relevant values only).</param>
/// <param name="AccText">Short description of the accounting side.</param>
public sealed record CorrectionRow(ResultItem Item, string Action, string NapText, string AccText);

/// <param name="Meaning">What the result means.</param>
/// <param name="FixAccounting">What to do if the accounting software is wrong.</param>
/// <param name="FixNap">What to do if the diary filed with НАП is wrong.</param>
public sealed record Explanation(string Meaning, string FixAccounting, string FixNap);

/// <summary>Turns comparison results into plain-language explanations and correction steps for accountants.</summary>
public static class CorrectionAdvisor
{
    public static IReadOnlyList<CorrectionRow> Build(ComparisonResult result, CorrectionTarget target) =>
        result.Items
            .Where(i => i.IsIssue)
            .Select(i => new CorrectionRow(i, Action(i, target), SideText(i, i.Nap), SideText(i, i.Acc)))
            .ToList();

    /// <summary>For the detail view: the meaning already says "probably the same document", so actions are not repeated as a condition.</summary>
    public static Explanation Explain(ResultItem item) =>
        new(Meaning(item), Action(item, CorrectionTarget.Accounting, conditional: false), Action(item, CorrectionTarget.Nap, conditional: false));

    public static string Meaning(ResultItem i)
    {
        var napPeriod = i.Nap?.PeriodText;
        var accPeriod = i.Acc?.PeriodText;
        switch (i.Category)
        {
            case ResultCategory.OnlyNap:
                return i.NapDeclared
                    ? $"Доставчикът е обявил документа в НАП за {napPeriod}, но той не е открит в счетоводството."
                    : $"Документът е подаден в НАП за {napPeriod}, но не е открит в счетоводството.";
            case ResultCategory.OnlyAccounting:
                return i.NapDeclared
                    ? $"Документът е в счетоводството за {accPeriod}, но доставчикът не го е обявил в НАП."
                    : $"Документът е в счетоводството за {accPeriod}, но не е открит в подадения към НАП дневник.";
            case ResultCategory.NotInReport:
                return string.IsNullOrEmpty(i.NotInReportReason)
                    ? $"{NotInReportWhat(i)} – справката на НАП съдържа само продажбите, обявени от регистрирани по ЗДДС доставчици в България, затова документът не се очаква там и не се сравнява."
                    : $"{i.NotInReportReason}, затова документът не може да е в нея и не се сравнява. За да го сравните, заредете и справката за месеца на документа.";
            case ResultCategory.OtherPeriod:
                if (i.NapDeclared)
                    return (i.Nap!.OutOfWindow
                        ? $"Документът е в счетоводството за {accPeriod}, а доставчикът го е обявил за {napPeriod} – извън избрания период."
                        : $"Доставчикът е обявил документа за {napPeriod}, а в счетоводството е записан за {accPeriod} – извън избрания период.") +
                        PeriodReason(i);
                return i.Nap!.OutOfWindow
                    ? $"Документът е в счетоводството за {accPeriod}, а в НАП е подаден за {napPeriod} – извън избрания период."
                    : $"Документът е подаден в НАП за {napPeriod}, а в счетоводството е записан за {accPeriod} – извън избрания период.";
            case ResultCategory.PeriodOnly:
            {
                var rest = i.Differences
                    .Where(d => d.Kind is not (DiffKind.Period or DiffKind.Amount or DiffKind.ColumnDistribution) && !d.VatTreatment)
                    .Select(d => InfoName(i, d)).Distinct().ToList();
                return $"Документът съвпада, различен е само месецът: доставчикът го е обявил за {napPeriod}, в счетоводството е за {accPeriod} – " +
                       "в рамките на допустимото закъснение." + PeriodReason(i) +
                       (i.DifferentVatTreatment ? $" ДДС е третирано различно: {VatTreatmentText(i)} – обикновено е наред, но си струва да се провери." : "") +
                       (rest.Count == 0 ? "" : $" {(rest.Count == 1 ? "Различава се" : "Различават се")} и {JoinAnd(rest)} – това не влияе на сумите.");
            }
            case ResultCategory.Match when i.DifferentVatTreatment:
                return $"Документът съвпада, но ДДС е третирано различно: {VatTreatmentText(i)}. Обикновено е наред, но си струва да се провери.";
            case ResultCategory.Match:
                var info = i.Differences.Select(d => InfoName(i, d)).Distinct().ToList();
                return info.Count == 0
                    ? "Документът е еднакъв в НАП и в счетоводството."
                    : $"Документът съвпада. {(info.Count == 1 ? "Различава се" : "Различават се")} само {JoinAnd(info)} – това не влияе на сумите.";
            case ResultCategory.Probable:
                return i.Method switch
                {
                    MatchMethod.DocNoDiffers => "Вероятно е същият документ: съвпадат контрагентът, датата и сумата, но номерът е различен.",
                    MatchMethod.CounterpartyDiffers => "Вероятно е същият документ: съвпадат номерът, датата и сумата, но ИН на контрагента е различен.",
                    MatchMethod.DocNoSimilar => "Вероятно е същият документ: номерата се различават с една-две цифри (вероятна грешка при въвеждане).",
                    MatchMethod.Weak => "Възможно е да е същият документ: същият контрагент и сума при близки дати, но различни номера. Проверете ръчно.",
                    _ => "Вероятно е същият документ.",
                };
            default:
                var fields = i.Differences.Where(d => d.Severity >= DiffSeverity.Warning).Select(DiffName).Distinct().ToList();
                return fields.Count == 0
                    ? "Документът е открит и в двете страни."
                    : $"Документът е открит и в двете страни, но се различава: {string.Join(", ", fields)}." +
                      (i.Differences.Any(d => d.Kind == DiffKind.Period && d.Severity >= DiffSeverity.Warning) ? PeriodReason(i) : "");
        }
    }

    /// <param name="conditional">For uncertain pairs, phrase the action as "Ако е същият документ: …".</param>
    public static string Action(ResultItem i, CorrectionTarget target, bool conditional = true)
    {
        bool fixAccounting = target == CorrectionTarget.Accounting;
        switch (i.Category)
        {
            case ResultCategory.Match:
            case ResultCategory.PeriodOnly:
            case ResultCategory.NotInReport:
                return "Не е нужно действие.";
            case ResultCategory.OnlyNap:
                if (i.NapDeclared)
                    return fixAccounting
                        ? $"Ако сте получили документа, въведете го в счетоводството – доставчикът го е обявил за {i.Nap!.PeriodText}."
                        : $"Ако не сте получили такъв документ, изяснете с доставчика – той го е обявил като продажба към фирмата за {i.Nap!.PeriodText}.";
                return fixAccounting
                    ? $"Въведете документа в счетоводството за {i.Nap!.PeriodText}."
                    : $"Документът е подаден за {i.Nap!.PeriodText}, но го няма в счетоводството – ако е подаден погрешка, коригирайте дневника към НАП.";
            case ResultCategory.OnlyAccounting:
                if (i.NapDeclared)
                    return fixAccounting
                        ? "Проверете ИН, номера и вида на документа – ако са сгрешени, поправете ги в счетоводството; ако документът не е от този доставчик, премахнете го."
                        : $"Изяснете с доставчика защо не е обявил документа в НАП (в счетоводството е за {i.Acc!.PeriodText}).";
                return fixAccounting
                    ? $"Документът липсва в подадения към НАП дневник – ако не трябва да е в {i.Acc!.PeriodText}, премахнете го или го преместете."
                    : $"Включете документа в дневника към НАП за {i.Acc!.PeriodText}.";
        }

        string Target(Difference d) => fixAccounting ? d.NapValue : d.AccValue;
        var steps = new List<string>();
        foreach (var d in i.Differences.Where(d => d.Severity >= DiffSeverity.Warning))
        {
            switch (d.Kind)
            {
                case DiffKind.Period: steps.Add($"периода на {Target(d)}"); break;
                case DiffKind.DocDate: steps.Add($"датата на {Target(d)}"); break;
                case DiffKind.DocType: steps.Add($"вида на „{Target(d)}“"); break;
                case DiffKind.DocNo: steps.Add($"номера на {Target(d)}"); break;
                case DiffKind.CounterpartyId: steps.Add($"ИН на {Target(d)}"); break;
                case DiffKind.Col8a: steps.Add($"кол. 8а на {Target(d)}"); break;
            }
        }

        var amounts = i.Differences
            .Where(d => d.Kind == DiffKind.Amount && d.Column is not null)
            .Select(d => $"кол. {AmountCols.Label(d.Column!.Value)} → {Target(d)}")
            .ToList();
        if (amounts.Count > 0) steps.Add("сумите: " + string.Join("; ", amounts));

        string text;
        if (!fixAccounting && i.NapDeclared)
        {
            // the supplier's declaration cannot be corrected here: name each difference for the talk with the supplier
            static string Show(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
            var asked = i.Differences
                .Where(d => d.Severity >= DiffSeverity.Warning && d.Kind is not (DiffKind.LineCount or DiffKind.Total or DiffKind.Period))
                .Select(d => $"{DiffName(d)} – обявено {Show(d.NapValue)}, в счетоводството {Show(d.AccValue)}")
                .ToList();
            // the month of booking is the company's (web edition, 2026-11-17) – nothing to ask the supplier about it
            text = asked.Count > 0
                ? $"Изяснете с доставчика: {string.Join("; ", asked)}. Ако доставчикът е сгрешил, той трябва да коригира обявения документ."
                : i.Differences.Any(d => d.Kind == DiffKind.Period && d.Severity >= DiffSeverity.Warning)
                    ? "С доставчика няма какво да се изяснява – месецът на включване е въпрос на счетоводството."
                    : "";
        }
        else
        {
            var where = fixAccounting ? "в счетоводството" : "в дневника към НАП";
            text = steps.Count > 0 ? $"Коригирайте {where} {string.Join(", ", steps)}." : "";
        }

        if (i.HasDiff(DiffKind.LineCount) && i.Nap is { } n && i.Acc is { } a)
        {
            int napLines = n.Lines.Count, accLines = a.Lines.Count;
            if (fixAccounting && accLines > napLines)
                text += $" Документът е въведен {accLines} пъти в счетоводството – премахнете излишния запис.";
            else if (!fixAccounting && napLines > accLines)
                text += i.NapDeclared
                    ? $" Доставчикът е обявил документа {napLines} пъти – изяснете с него."
                    : $" Документът е подаден {napLines} пъти – премахнете излишния ред от дневника.";
            else
                text += $" Броят на редовете се различава (НАП: {napLines}, счетоводство: {accLines}) – проверете.";
        }

        text = text.Trim();
        if (text.Length == 0) text = "Проверете документа.";
        if (conditional && i.Category == ResultCategory.Probable)
            text = (i.Method == MatchMethod.Weak ? "Проверете дали е същият документ. Ако е – " : "Ако е същият документ: ") + LowerFirst(text);
        return text;
    }

    /// <summary>Web edition (2026-11-17): how the VAT treatment differs („Различно ДДС третиране“), or null.</summary>
    public static string? VatTreatmentText(ResultItem i)
    {
        var parts = new List<string>();
        foreach (var d in i.Differences.Where(d => d.VatTreatment))
        {
            if (d.Kind == DiffKind.DocType)
                parts.Add($"касова отчетност само от едната страна – в НАП „{d.NapValue}“, в счетоводството „{d.AccValue}“");
            else
                parts.Add($"обявено с ДДС {Fmt.Money(i.Nap?.VatCredit ?? 0m)}, а в счетоводството е в {d.AccValue}");
        }
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>Web edition (2026-11-17): what is worth checking for a different VAT treatment, or null.</summary>
    public static string? VatTreatmentCheck(ResultItem i)
    {
        var checks = new List<string>();
        foreach (var d in i.Differences.Where(d => d.VatTreatment))
        {
            if (d.Kind == DiffKind.DocType)
                checks.Add("При касова отчетност (чл. 151а и сл. ЗДДС) данъчният кредит възниква с плащането – проверете вида на документа и кога е платен.");
            else if (d.AccValue.Contains("частичен", StringComparison.Ordinal))
                checks.Add("Кредитът е частичен (кол. 12 и 13) – проверете коефициента по чл. 73 ЗДДС.");
            else
                checks.Add("Документът е без право на данъчен кредит (кол. 9) – проверете дали наистина няма право (чл. 70 ЗДДС) или кредитът е пропуснат.");
        }
        return checks.Count == 0 ? null : string.Join(" ", checks.Distinct());
    }

    /// <summary>Web edition (2026-11-17): the reason of the period's severity against NAP's report, as a sentence ("" when none).</summary>
    private static string PeriodReason(ResultItem i) =>
        i.Differences.FirstOrDefault(d => d.Kind == DiffKind.Period)?.Note is { } note ? $" Месецът в счетоводството: {note}." : "";

    /// <summary>Web edition (2026-11-17): what a „не се очаква в НАП“ document is.</summary>
    public static string NotInReportWhat(ResultItem i)
    {
        if (!string.IsNullOrEmpty(i.NotInReportReason)) return i.NotInReportReason;
        var r = i.Main.First;
        if (r.DocKind == DocKind.Customs) return "Митнически документ";
        if (DocKinds.IsSelfAssessed(r.DocKind))
            return r.Counterparty.Kind == CounterpartyIdKind.Foreign
                ? "Протокол за самоначисляване на ДДС (чуждестранен доставчик)"
                : "Протокол за самоначисляване на ДДС";
        return "Документ от чуждестранен доставчик";
    }

    /// <summary>The values of one side that matter for this result (differing fields and the amounts).</summary>
    public static string SideText(ResultItem i, DocGroup? g)
    {
        if (g is null) return "липсва";
        var parts = new List<string>();
        if (i.HasDiff(DiffKind.Period) || i.Category == ResultCategory.OtherPeriod) parts.Add($"период {g.PeriodText}");
        if (i.HasDiff(DiffKind.DocType)) parts.Add(g.First.DocTypeText);
        if (i.HasDiff(DiffKind.DocNo)) parts.Add($"№ {g.First.DocNo}");
        if (i.HasDiff(DiffKind.DocDate)) parts.Add($"дата {Fmt.Date(g.DocDate)}");
        if (i.HasDiff(DiffKind.CounterpartyId)) parts.Add($"ИН {g.First.CounterpartyId}");
        foreach (var c in AmountCols.All)
        {
            if (g[c] != 0m) parts.Add($"кол. {AmountCols.Label(c)}: {Fmt.Money(g[c])}");
        }
        if (g.IsMultiLine) parts.Add($"{g.Lines.Count} реда");
        return string.Join(" · ", parts);
    }

    private static string DiffName(Difference d) => d.Kind switch
    {
        DiffKind.Period => "периодът",
        DiffKind.DocDate => "датата",
        DiffKind.DocType => "видът на документа",
        DiffKind.DocNo => "номерът",
        DiffKind.CounterpartyId => "ИН на контрагента",
        DiffKind.Amount when d.Column is { } c => "кол. " + AmountCols.Label(c),
        DiffKind.Total => "общата сума",
        DiffKind.LineCount => "броят редове",
        DiffKind.Col8a => "кол. 8а",
        _ => d.Field.ToLowerInvariant(),
    };

    /// <summary>Subject form of a difference that does not matter for the amounts ("Различава се само …").</summary>
    private static string InfoName(ResultItem i, Difference d) => d.Kind switch
    {
        DiffKind.CounterpartyIdFormat => i.Nap?.Counterparty.Kind == CounterpartyIdKind.Placeholder ? "заместващият ИН" : "изписването на ИН",
        DiffKind.Name => "наименованието на контрагента",
        DiffKind.Branch => "клонът",
        DiffKind.Description => "описанието на стоката / услугата",
        _ => d.Field.ToLowerInvariant(),
    };

    /// <summary>"a", "a и b", "a, b и c".</summary>
    private static string JoinAnd(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " и " + items[^1];

    private static string LowerFirst(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
