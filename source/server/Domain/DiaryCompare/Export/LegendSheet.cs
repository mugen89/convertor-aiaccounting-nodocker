// Web edition only (2026-11-17) - not part of the standalone app "Sravnenie na dnevnici".
// Scheti.Web.csproj has no implicit usings and no nullable context.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
// ---- end of web-edition header ----
using ClosedXML.Excel;
using DiaryCompare.Core.Comparison;
using static DiaryCompare.Core.Export.Xl;

namespace DiaryCompare.Core.Export;

/// <summary>Which report the legend goes into – each shows only what that workbook has.</summary>
public enum LegendFor
{
    /// <summary>The full report: statuses, „Различно ДДС третиране“, the „Разлики / бележки“ column, „Как е свързан“, differences, colours, the checks sheet „Проверки“.</summary>
    FullReport,
    /// <summary>„Само показаните редове“: one results sheet, no checks sheet.</summary>
    Selection,
    /// <summary>The two correction lists: statuses, differences, the checks sheet „Проверки на данните“.</summary>
    Corrections,
}

/// <summary>
/// „Легенда“ – the last sheet of every report (the owner, 2026-11-17: a sheet with a legend of the errors, to give the
/// users more context of what the errors suggest is the issue): what each status, link, difference, colour and data
/// check means and what it usually points to. Texts follow what the engine does (DiffEngine, DiaryComparer,
/// RecordChecks) and the options of the comparison (the allowed delay, „Не се очакват“); the colours are the reports'
/// own. The first sheet of each report links here (<see cref="Point"/>).
/// </summary>
public static class LegendSheet
{
    public const string Name = "Легенда";

    private const string PointerText = "Какво означават статусите, разликите и проверките – вижте лист „Легенда“ (последния).";

    private sealed record Row(string Name, string Meaning, string Action, XLColor? Fill = null);

    /// <summary>
    /// The НАП side is NAP's report of the suppliers' declarations – then every item says so (<see cref="ResultItem.NapDeclared"/>).
    /// Nothing compared → the normal case of the web edition.
    /// </summary>
    public static bool Declared(ComparisonResult result) =>
        result.Items.Count == 0 || result.Items.Any(i => i.NapDeclared);

    /// <summary>The pointer line on a report's first sheet, merged over its first columns (so all of it is clickable), linked to the legend.</summary>
    public static void Point(IXLWorksheet ws, int row, int columns)
    {
        var cell = ws.Cell(row, 1);
        cell.Value = PointerText;
        cell.SetHyperlink(new XLHyperlink($"'{Name}'!A1"));
        cell.Style.Font.FontColor = XLColor.FromArgb(29, 78, 216);
        cell.Style.Font.Underline = XLFontUnderlineValues.Single;
        if (columns > 1) ws.Range(row, 1, row, columns).Merge();
    }

    public static void Add(XLWorkbook wb, ComparisonResult result, LegendFor kind)
    {
        bool declared = Declared(result);
        var o = result.Options;
        var ws = wb.Worksheets.Add(Name);
        Title(ws, "Легенда – какво означават статусите, разликите и проверките",
            declared
                ? "НАП е справката „Обявени продажби от регистрирани по ЗДДС лица към ЗЛ“ – документите, които доставчиците са обявили " +
                  "в дневниците си за продажби като продажби към фирмата. Счетоводството е дневникът за покупките на фирмата " +
                  "(от Счетоводство+, от Microinvest или файловете ПОКУПКИ.TXT за НАП)."
                : "НАП е дневникът, зареден в поле 1; счетоводството е дневникът за покупките от счетоводната програма.",
            "„Разлика“ навсякъде е „счетоводство минус НАП“: положително число – в счетоводството е повече, отрицателно – по-малко.");

        int r = 5;
        r = Section(ws, r, "Статус (колона „Статус“)", "Какво да направите", Statuses(declared, kind, o));
        if (declared && kind != LegendFor.Corrections)
        {
            r = Section(ws, r, "Различно ДДС третиране", "Какво да проверите", VatTreatment(),
                "Документът съвпада и статусът му остава, но ДДС е третирано различно – обикновено е наред, но си струва да се провери. " +
                "Събрани са във филтъра „Различно ДДС третиране“" + (kind == LegendFor.FullReport ? " и в лист „Различно ДДС третиране“." : "."));
        }
        if (kind != LegendFor.Corrections)
        {
            r = Section(ws, r, "Колона „Разлики / бележки“ – как да я четете", "Какво да направите", Notation(declared, o),
                "Изброяват се разликите, които изискват внимание (червени и жълти); ако документът има само бележки за сведение – те.");
            r = Section(ws, r, "Как е свързан документът (колона „Как е свързан“)", "Колко е сигурно", Methods());
        }
        r = Section(ws, r, "Разлики – какво подсказват", "Вероятна причина / какво да проверите", Differences(declared, o.PeriodDelayMonths),
            kind == LegendFor.Corrections
                ? "В списъка разликите са описани в колона „Какво да се направи“, а стойностите – в „В НАП“ и „В счетоводството“."
                : "Цветът е този, с който се оцветяват клетките на документа в лист „Резултати“.");
        r = Section(ws, r, "Цветове", "Какво да направите", Colours(declared, kind));
        if (kind != LegendFor.Selection)
        {
            Section(ws, r, $"Проверки на данните (лист „{(kind == LegendFor.FullReport ? "Проверки" : "Проверки на данните")}“)",
                "Какво да направите", Checks(),
                "Забележки по отделни записи, независимо от другата страна. Колона „Ниво“: Критично / Внимание / Инфо.");
        }

        ws.Column(1).Width = 26;
        ws.Column(2).Width = 62;
        ws.Column(3).Width = 66;
        ws.ShowGridLines = false;
        PrintSetup(ws, 0, fitToWidth: true);
    }

    /// <summary>A heading, an optional note and a three-column table; returns the next free row.</summary>
    private static int Section(IXLWorksheet ws, int row, string heading, string actionTitle, IReadOnlyList<Row> rows, string? note = null)
    {
        ws.Cell(row, 1).Value = heading;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 12;
        if (note is not null)
        {
            row++;
            ws.Cell(row, 1).Value = note;
            ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromArgb(71, 85, 105);
        }
        int header = row + 1;
        int last = WriteTable(ws, header, new List<Col<Row>>
        {
            new("Обозначение", 26, x => x.Name, Wrap: true),
            new("Какво означава", 62, x => x.Meaning, Wrap: true),
            new(actionTitle, 66, x => x.Action, Wrap: true),
        }, rows, autoFilter: false, freeze: false);
        for (int i = 0; i < rows.Count; i++)
        {
            var cell = ws.Cell(header + 1 + i, 1);
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            if (rows[i].Fill is { } fill) cell.Style.Fill.BackgroundColor = fill;
        }
        var body = ws.Range(header + 1, 1, last, 3);
        body.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        body.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        body.Style.Border.OutsideBorderColor = XLColor.FromArgb(203, 213, 225);
        body.Style.Border.InsideBorderColor = XLColor.FromArgb(203, 213, 225);
        return last + 2;
    }

    private static string Months(int n) => n == 1 ? "1 месец" : $"{n} месеца";

    private static IReadOnlyList<Row> Statuses(bool declared, LegendFor kind, ComparisonOptions o)
    {
        var list = new List<Row>
        {
            new(ResultText.Category(ResultCategory.Match),
                "Документът е един и същ в НАП и в счетоводството – ИН, номер, вид, месец и суми." +
                (declared
                    ? " Може да има бележки само за сведение (сини): различно ДДС третиране (вижте по-долу), различно изписване на името."
                    : " Може да има бележки само за сведение (сини), напр. различно изписване на името."),
                "Не е нужно действие.", CategoryFill(ResultCategory.Match)),
        };
        if (declared)
        {
            list.Add(new(ResultText.Category(ResultCategory.PeriodOnly),
                "Документът съвпада, различен е само месецът: в счетоводството е включен в месеца на датата си или до " +
                $"{Months(o.PeriodDelayMonths)} след нея (настройката „Допустимо закъснение в месеци“ – при това сравнение " +
                $"{o.PeriodDelayMonths}), а доставчикът го е обявил в друг месец.",
                "Не е нужно действие. Не влиза в „За преглед“ – изберете филтъра „Само период“, за да ги видите.",
                CategoryFill(ResultCategory.PeriodOnly)));
        }
        list.Add(new(ResultText.Category(ResultCategory.Different),
            "Документът е намерен и в двете страни по ИН и номер, но се различава поне едно от: " +
            (declared
                ? "суми, вид, дата, месец (преди датата на документа или над допустимото закъснение), брой редове."
                : "суми, месец, вид, дата, брой редове, кол. 8а."),
            (kind == LegendFor.Corrections ? "Вижте „Какво да се направи“ и стойностите в „В НАП“ и „В счетоводството“. " : "Вижте „Разлики / бележки“ и оцветените клетки. ") +
            "Ако е грешно в счетоводството – поправете записа; " +
            (declared ? "ако доставчикът е обявил грешно – изяснете с него." : "ако е грешно в НАП – коригирайте дневника, подаден в НАП."),
            CategoryFill(ResultCategory.Different)));
        list.Add(new(ResultText.Category(ResultCategory.Probable),
            "Вероятно е същият документ, но номерът или ИН не съвпадат, затова е свързан по резервно правило: по ИН, дата и сума; " +
            "по номер, дата и сума; по сходен номер; или по ИН и сума при близки дати.",
            "Проверете по оригиналния документ дали е същият и кой номер / ИН е верният; поправете грешната страна.",
            CategoryFill(ResultCategory.Probable)));
        list.Add(new(ResultText.Category(ResultCategory.OtherPeriod),
            declared
                ? "Документът е намерен от другата страна, но в месец извън избрания за проверка период – и месецът е извън " +
                  "допустимото закъснение или има и друга разлика."
                : "Документът е намерен от другата страна, но в месец извън избрания за проверка период.",
            "Проверете в кой месец трябва да е документът, или разширете периода за проверка.",
            CategoryFill(ResultCategory.OtherPeriod)));
        list.Add(new(ResultText.Category(ResultCategory.OnlyNap),
            declared
                ? "Доставчикът е обявил документа като продажба към фирмата, но той не е намерен в счетоводството."
                : "Документът е в дневника от НАП, но не е намерен в счетоводството.",
            declared
                ? "Най-често: документът не е получен или не е въведен; въведен е с друг номер или ИН; включен е в месец извън " +
                  "периода. Ако сте получили документа – въведете го; ако не сте – изяснете с доставчика. Документ с нулеви суми " +
                  "не засяга ДДС кредита."
                : "Въведете документа в счетоводството или, ако е подаден погрешка, коригирайте дневника, подаден в НАП.",
            CategoryFill(ResultCategory.OnlyNap)));
        list.Add(new(ResultText.Category(ResultCategory.OnlyAccounting),
            declared
                ? "Документът е в счетоводството, но доставчикът не го е обявил в НАП (в месеците на справката)."
                : "Документът е в счетоводството, но не е в дневника от НАП.",
            declared
                ? "Проверете ИН, номера и датата по оригинала – при грешка в тях документът не се свързва. Ако са верни – изяснете " +
                  "с доставчика защо не го е обявил." +
                  (o.SetApartNotInReport
                      ? ""
                      : " Протоколите за самоначисляване, митническите документи, документите от чуждестранни доставчици и от " +
                        "месеци извън справката не може да са в нея – за тях не е нужно действие (в „Още настройки“ може да ги " +
                        "отделите като „Не се очаква“).")
                : "Проверете дали документът трябва да е в този месец; ако да – включете го в дневника, подаван в НАП.",
            CategoryFill(ResultCategory.OnlyAccounting)));
        if (declared && o.SetApartNotInReport)
        {
            list.Add(new(ResultText.Category(ResultCategory.NotInReport),
                "Документ, който справката на НАП не може да съдържа: протокол за самоначисляване на ДДС (фирмата сама начислява " +
                "ДДС), митнически документ, документ от чуждестранен доставчик или документ от месец, който заредената справка не " +
                "обхваща. Отделят се само ако е включено в „Още настройки“.",
                "Не е нужно действие – не се сравнява и не влиза в сумите. За документ от друг месец заредете и справката за неговия месец.",
                CategoryFill(ResultCategory.NotInReport)));
        }
        return list;
    }

    private static IReadOnlyList<Row> VatTreatment() =>
    [
        new("Без право на данъчен кредит (кол. 9)",
            "Доставчикът е обявил документа с ДДС, а в счетоводството същите суми са в кол. 9 – без право на данъчен кредит.",
            "Проверете дали наистина няма право на кредит (чл. 70 ЗДДС – напр. представителни разходи) или кредитът е пропуснат.",
            InfoFill),
        new("Частичен данъчен кредит (кол. 12 и 13)",
            "Обявеното ДДС е записано като частичен данъчен кредит.",
            "Проверете коефициента по чл. 73 ЗДДС.",
            InfoFill),
        new("Касова отчетност само от едната страна",
            "Едната страна е с вид „касова отчетност“ (11, 12, 13), другата – с обикновения вид (01, 02, 03).",
            "При касова отчетност (чл. 151а и сл. ЗДДС) данъчният кредит възниква с плащането – проверете вида на документа и кога е платен.",
            InfoFill),
    ];

    private static IReadOnlyList<Row> Notation(bool declared, ComparisonOptions o)
    {
        var list = new List<Row>
        {
            new("Поле: А → Б", "Полето се различава: А е стойността в НАП, Б – в счетоводството. Пример: „Номер: 0000001234 → 1243“.",
                "Сравнете с оригиналния документ коя стойност е вярната."),
        };
        if (declared)
        {
            list.Add(new("Период: А → Б · +2 мес. …",
                "Колко месеца след датата на документа е включен в счетоводството и колко е допустимото закъснение " +
                $"(при това сравнение – {Months(o.PeriodDelayMonths)}); „преди датата на документа“ – месецът е преди датата му.",
                "До допустимото – само за сведение; повече – проверете; преди датата – поправете."));
            list.Add(new("различно ДДС третиране: …", "Същите суми, но ДДС е третирано различно (вижте „Различно ДДС третиране“).",
                "Обикновено е наред – проверете при нужда."));
        }
        list.Add(new("∅", "Празно – полето няма стойност от тази страна.", "—"));
        list.Add(new("Общо Δ", "Разлика в общата сума на документа (кол. 9–15), счетоводство минус НАП.",
            "Положително – в счетоводството е повече; отрицателно – по-малко."));
        list.Add(new("OK", "Няма разлики.", "—"));
        list.Add(new("дублиран запис", "Документът е записан повече от веднъж в едната страна.",
            "Вижте „Брой редове“ – възможно двойно отчитане."));
        list.Add(new("номер … има в счетоводството / в НАП", "Подсказка при „Само в НАП“ / „Само в счет.“: документ със същия номер има от " +
            "другата страна, но не е свързан, защото ИН, месецът или сумата се различават.",
            "Проверете дали не е същият документ, въведен с грешен ИН, дата или сума."));
        list.Add(new("Липсва в счетоводството / Липсва в НАП", "Документът е само от едната страна.", "Вижте статусите „Само в НАП“ и „Само в счет.“."));
        if (declared && o.SetApartNotInReport)
            list.Add(new("… – не се очаква в НАП", "Причината документът да не се сравнява (статус „Не се очаква“).", "Не е нужно действие."));
        return list;
    }

    private static IReadOnlyList<Row> Methods()
    {
        static string Certainty(MatchMethod m) => m switch
        {
            MatchMethod.Exact => "Сигурно.",
            MatchMethod.DocTypeDiffers => "Сигурно – проверете вида на документа.",
            MatchMethod.DocNoDiffers or MatchMethod.DocNoSimilar => "Вероятно – проверете номера.",
            MatchMethod.CounterpartyDiffers => "Вероятно – проверете ИН на контрагента.",
            MatchMethod.Weak => "Несигурно – проверете ръчно дали е същият документ.",
            MatchMethod.OtherPeriod => "Сигурно – документът е в друг месец.",
            _ => "—",
        };
        MatchMethod[] order =
        [
            MatchMethod.Exact, MatchMethod.DocTypeDiffers, MatchMethod.DocNoDiffers, MatchMethod.CounterpartyDiffers,
            MatchMethod.DocNoSimilar, MatchMethod.Weak, MatchMethod.OtherPeriod, MatchMethod.None,
        ];
        return order.Select(m => new Row(ResultText.Method(m), ResultText.MethodExplanation(m), Certainty(m))).ToList();
    }

    private static IReadOnlyList<Row> Differences(bool declared, int delay)
    {
        var list = new List<Row>();
        if (declared)
        {
            list.Add(new($"Период – до {Months(delay)} след датата",
                $"Документът е включен в счетоводството в месеца на датата си или до {Months(delay)} след нея, а доставчикът го е обявил " +
                "в друг месец. Закъснението се брои от датата на документа (настройката „Допустимо закъснение в месеци“).",
                "Само за сведение. Ако е единствената разлика – статус „Само период“.", InfoFill));
            list.Add(new($"Период – над {Months(delay)}",
                $"Документът е включен повече от {Months(delay)} след датата си.",
                "Проверете дали е включен навреме – по закон правото на данъчен кредит се ползва до 12 месеца след месеца на документа " +
                "(чл. 72 ЗДДС).", WarningFill));
            list.Add(new("Период – преди датата на документа",
                "Документът е включен в месец преди датата си – това не е възможно.",
                "Поправете месеца на включване или датата на документа в счетоводството.", CriticalFill));
        }
        else
        {
            list.Add(new("Период",
                "Документът е включен в различен месец в двете страни.",
                "Засяга ДДС кредита за месеца – проверете в кой месец трябва да е.", CriticalFill));
        }
        list.Add(new("Вид документ",
            "Различен вид – напр. фактура от едната страна и кредитно или дебитно известие от другата.",
            "Грешно избран вид при въвеждането " + (declared ? "или при доставчика" : "или в дневника към НАП") +
            ". Видът определя знака на сумите – кредитното известие намалява кредита." +
            (declared ? " Касова отчетност само от едната страна (11 / 01, 12 / 02, 13 / 03) е само за сведение – „Различно ДДС третиране“." : ""),
            WarningFill));
        list.Add(new("Номер",
            "Различен номер на документа (свързан е по резервно правило – статус „Вероятно“).",
            "Най-често грешка при въвеждане: разменени, липсващи или излишни цифри, друга серия или префикс.", WarningFill));
        list.Add(new("ИН",
            "Различен ЕИК / ДДС номер на контрагента (свързан е по номер, дата и сума).",
            "Документът е записан на друг доставчик или номерът е въведен грешно – проверете ЕИК / ДДС номера по оригинала.", WarningFill));
        list.Add(new("Дата",
            "Различна дата на документа.",
            (declared ? "В справката е датата, която е обявил доставчикът. " : "") +
            "Обикновено грешка при въвеждането – проверете по оригинала; датата определя от кой месец може да се ползва кредитът.",
            WarningFill));
        list.Add(new("Кол. 9 … Кол. 15",
            "Различна сума в съответната колона на дневника.",
            declared
                ? "Обявен документ с ДДС се сравнява с кол. 10 (основа) и кол. 11 (ДДС), а без ДДС – с кол. 9. Причини: грешно въведена " +
                  "основа или ДДС, документът е въведен частично, друга ставка. Ако същите суми са записани в кол. 9 (без право на " +
                  "кредит) или в кол. 12 и 13 (частичен кредит), разликата е само за сведение (синьо) – „Различно ДДС третиране“."
                : "Грешно въведена основа или ДДС, документът е въведен частично, друга ставка – проверете по оригинала.",
            CriticalFill));
        list.Add(new("Общо Δ",
            "Различна обща сума на документа (кол. 9–15).",
            "Засяга ДДС кредита. Причини: грешна сума, липсващ или излишен ред, документът е въведен частично или два пъти.",
            CriticalFill));
        list.Add(declared
            ? new("Разпределение",
                "„различно ДДС третиране: …“ – същите суми, но в други колони (без право на кредит или частичен кредит).",
                "Само за сведение – вижте „Различно ДДС третиране“.", InfoFill)
            : new("Разпределение",
                "„общата сума съвпада, различни колони“ – сумата е същата, но е в други колони.",
                "Само за сведение – напр. различно право на кредит в двете страни.", InfoFill));
        list.Add(new("Брой редове",
            "Документът е на различен брой редове в двете страни.",
            "Възможно двойно въвеждане – проверете дали редовете не повтарят един и същ документ" +
            (declared ? "; ако доставчикът го е обявил повече от веднъж – изяснете с него. " : ". ") +
            "Ако документът законно е на няколко реда (напр. различни ставки), не е нужно действие.",
            WarningFill));
        if (!declared)
        {
            list.Add(new("ИН (запис)", "Същият ИН, изписан различно (напр. с или без „BG“).", "Само за сведение.", InfoFill));
            list.Add(new("Кол. 8а", "Различна сума в кол. 8а.", "Проверете сумата по оригиналния документ.", CriticalFill));
            list.Add(new("Кол. 8а (код)", "Различен код в кол. 8а.", "Проверете кода.", WarningFill));
            list.Add(new("Клон", "Различен клон.", "Само за сведение.", InfoFill));
        }
        list.Add(new("Контрагент", "Различно изписване на името на контрагента.",
            "Само за сведение. Показва се, когато в „Още настройки“ е включено сравнението на имената.", InfoFill));
        list.Add(new("Вид стока / услуга", "Различно описание на стоката или услугата.",
            "Само за сведение. Показва се, когато в „Още настройки“ е включено.", InfoFill));
        return list;
    }

    private static IReadOnlyList<Row> Colours(bool declared, LegendFor kind)
    {
        var list = new List<Row>();
        if (kind != LegendFor.Corrections)
        {
            list.Add(new($"{SeverityText(DiffSeverity.Critical)} (червено)",
                declared ? "Разлика в сумите или месец преди датата на документа – засяга ДДС кредита." : "Разлика в сумите или в месеца – засяга ДДС кредита.",
                "Проверете задължително.", CriticalFill));
            list.Add(new($"{SeverityText(DiffSeverity.Warning)} (жълто)",
                declared
                    ? "Разлика в реквизит – месец над допустимото закъснение, дата, номер, вид, ИН, брой редове."
                    : "Разлика в реквизит – дата, номер, вид, ИН, брой редове.",
                "Проверете документа.", WarningFill));
            list.Add(new($"{SeverityText(DiffSeverity.Info)} (синьо)", "Само за сведение – не изисква действие.", "Не е нужно действие.", InfoFill));
        }
        list.Add(new("НАП", "Колоните със стойностите от НАП (светлосин фон).", "—", NapFill));
        list.Add(new("Счетоводство", "Колоните със стойностите от счетоводството (светлозелен фон).", "—", AccFill));
        list.Add(new("Статус", "Клетката „Статус“ е в цвета на статуса (вижте първата таблица).", "—"));
        return list;
    }

    private static IReadOnlyList<Row> Checks()
    {
        (IssueKind Kind, DiffSeverity Severity, string Meaning, string Action)[] list =
        [
            (IssueKind.InvalidBulgarianId, DiffSeverity.Warning,
                "ЕИК / ЕГН с грешна дължина или контролна цифра.",
                "Вероятно грешно въведен номер – проверете по документа. С грешен ИН документът не се свързва с другата страна."),
            (IssueKind.MissingCounterpartyId, DiffSeverity.Warning,
                "Няма идентификационен номер на контрагента.",
                "Добавете ЕИК / ДДС номера – без него документът трудно се свързва."),
            (IssueKind.MissingDocNo, DiffSeverity.Warning, "Документът е без номер.", "Добавете номера от оригиналния документ."),
            (IssueKind.MissingDate, DiffSeverity.Warning, "Липсва или е невалидна датата на документа.", "Добавете датата от оригиналния документ."),
            (IssueKind.UnknownDocType, DiffSeverity.Info, "Видът на документа не е разпознат.",
                "Проверете текста или кода на вида (фактура, дебитно или кредитно известие, протокол…)."),
            (IssueKind.DocDateAfterPeriod, DiffSeverity.Warning,
                "Датата на документа е след края на месеца, в който е включен.",
                "Обикновено грешна дата или грешен месец на включване. За протоколи и митнически документи е допустимо (синьо)."),
            (IssueKind.DocOlderThan12Periods, DiffSeverity.Warning,
                "Документът е включен повече от 12 месеца след датата си.",
                "Срокът за ползване на данъчния кредит (чл. 72 ЗДДС) може да е изтекъл – проверете."),
            (IssueKind.UnusualVatRate, DiffSeverity.Info,
                "ДДС в кол. 11 не отговаря на ставка 20% или 9% от основата в кол. 10.",
                "Проверете основата и ДДС – грешно въведена сума или закръгляне."),
            (IssueKind.VatWithoutBase, DiffSeverity.Warning,
                "Има ДДС в кол. 11 без данъчна основа в кол. 10.",
                "Основата вероятно е в друга колона или липсва – проверете сумите."),
            (IssueKind.NegativeInvoice, DiffSeverity.Info, "Фактура с отрицателна сума.",
                "Корекциите обикновено се правят с кредитно известие – проверете вида на документа."),
            (IssueKind.PositiveCreditNote, DiffSeverity.Info, "Кредитно известие с положителна сума.",
                "Проверете знака – сумите на кредитното известие обикновено са отрицателни."),
            (IssueKind.DuplicateDocument, DiffSeverity.Warning,
                "Един и същ документ (ИН, номер и вид) е записан повече от веднъж в една страна.",
                "Възможно двойно отчитане – проверете дали редовете не повтарят един и същ документ."),
        ];
        return list.Select(x => new Row(RecordChecks.KindText(x.Kind), x.Meaning, x.Action, SeverityFill(x.Severity))).ToList();
    }
}
