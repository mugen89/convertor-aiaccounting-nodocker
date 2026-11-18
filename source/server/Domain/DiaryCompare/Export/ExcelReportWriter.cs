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
using ClosedXML.Excel;
using DiaryCompare.Core.Comparison;
using DiaryCompare.Core.Model;
using DiaryCompare.Core.Parsing;
using static DiaryCompare.Core.Export.Xl;

namespace DiaryCompare.Core.Export;

/// <summary>The full multi-sheet report and the "rows on screen" export.</summary>
public static class ExcelReportWriter
{
    public static void Write(string path, ComparisonResult result, IReadOnlyList<ImportResult> napImports, IReadOnlyList<ImportResult> accImports)
    {
        using var wb = new XLWorkbook();
        WriteSummary(wb.Worksheets.Add("Обобщение"), result, napImports, accImports);
        WriteResults(wb.Worksheets.Add("Резултати"), result,
            result.Items.OrderBy(i => i.IsIssue ? 0 : 1).ThenBy(i => i.Id).ToList(), headerRow: 1);
        WriteVatTreatment(wb.Worksheets.Add(VatTreatmentSheet), result);
        WritePeriods(wb.Worksheets.Add("По периоди"), result);
        WriteCounterparties(wb.Worksheets.Add("По контрагенти"), result);
        WriteIssues(wb.Worksheets.Add("Проверки"), result.Issues, headerRow: 1);
        WriteImportLog(wb.Worksheets.Add("Файлове"), napImports, accImports);
        WriteRecords(wb.Worksheets.Add("НАП данни"), result.NapInWindow);
        WriteRecords(wb.Worksheets.Add("Счетоводство данни"), result.AccInWindow);
        LegendSheet.Add(wb, result, LegendFor.FullReport);
        wb.Worksheet(1).SetTabActive();
        wb.SaveAs(path);
    }

    /// <summary>Only the given result rows (e.g. what is currently shown on screen after filtering).</summary>
    public static void WriteSelection(string path, ComparisonResult result, IReadOnlyList<ResultItem> items, string description)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Резултати");
        Title(ws, "Сравнение на дневници – избрани редове",
            $"Период {result.WindowLabel} · {description} · {items.Count} документа · създаден на {DateTime.Now:dd.MM.yyyy HH:mm}");
        LegendSheet.Point(ws, 3, 4);
        WriteResults(ws, result, items, headerRow: 4);
        LegendSheet.Add(wb, result, LegendFor.Selection);
        ws.SetTabActive();
        wb.SaveAs(path);
    }

    // ---------------------------------------------------------------- summary

    private static void WriteSummary(IXLWorksheet ws, ComparisonResult result, IReadOnlyList<ImportResult> napImports, IReadOnlyList<ImportResult> accImports)
    {
        Title(ws, "Сравнение на дневници за покупки – НАП ⇄ Счетоводство", $"Създаден на {result.CreatedAt:dd.MM.yyyy HH:mm}");
        LegendSheet.Point(ws, 3, 3);
        ws.Cell(4, 1).Value = ResultText.Overview(result);
        ws.Range(4, 1, 4, 7).Merge();
        ws.Cell(4, 1).Style.Alignment.WrapText = true;
        ws.Cell(4, 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Cell(4, 1).Style.Font.Bold = true;
        ws.Row(4).Height = 48;

        int r = 6;
        void Pair(string label, object? value)
        {
            ws.Cell(r, 1).Value = label;
            ws.Cell(r, 1).Style.Font.Bold = true;
            Set(ws.Cell(r, 2), value);
            r++;
        }

        var o = result.Options;
        Pair("Период за проверка", o.WindowLabel);
        Pair("Допустима разлика в сумите", o.Tolerance);
        ws.Cell(r - 1, 2).Style.NumberFormat.Format = "0.00";
        Pair("Допустимо закъснение на периода", o.PeriodDelayMonths == 1 ? "1 месец след датата на документа" : $"{o.PeriodDelayMonths} месеца след датата на документа");
        Pair("Документи, които не се очакват в НАП", o.SetApartNotInReport ? "отделят се („Не се очаква“)" : "сравняват се като останалите");
        Pair("Разлики в имената", o.CompareNames ? "показват се" : "не се показват");
        Pair("Разлики във вида стока / услуга", o.CompareDescriptions ? "показват се" : "не се показват");
        Pair("По-несигурни съвпадения (ИН + сума)", o.WeakMatching ? $"да, при дати до {o.WeakMatchMaxDays} дни" : "не");
        Pair("Колона 8а", Col8aValues.ModeText(o.Col8aMode));

        r++;
        ws.Cell(r, 1).Value = "Файлове";
        ws.Cell(r, 1).Style.Font.Bold = true;
        r++;
        var files = napImports.Concat(accImports).ToList();
        r = WriteTable(ws, r, new List<Col<ImportResult>>
        {
            new("Страна", 14, i => Fmt.Side(i.Side)),
            new("Файл", 34, i => i.FileName),
            new("Формат", 34, i => i.FormatName),
            new("Фирма", 30, i => i.CompanyName),
            new("Период", 20, i => i.PeriodLabel),
            new("Записи", 10, i => i.Records.Count, IntFormat),
            new("Забележки", 12, i => i.WarningCount + i.ErrorCount, IntFormat),
        }, files, autoFilter: false, freeze: false) + 2;

        ws.Cell(r, 1).Value = "Резултат";
        ws.Cell(r, 1).Style.Font.Bold = true;
        r++;
        var categories = Enum.GetValues<ResultCategory>()
            .Select(c => (Name: ResultText.CategoryLong(c), Count: result.Count(c), Fill: CategoryFill(c)))
            .Append((Name: "Документи с дублирани редове", Count: result.DuplicateCount, Fill: XLColor.NoColor))
            .Append((Name: "Проверки на данните (забележки)", Count: result.Issues.Count, Fill: XLColor.NoColor))
            .ToList();
        int startCat = r;
        r = WriteTable(ws, r, new List<Col<(string Name, int Count, XLColor Fill)>>
        {
            new("Категория", 34, x => x.Name),
            new("Брой", 10, x => x.Count, IntFormat),
        }, categories, autoFilter: false, freeze: false);
        for (int i = 0; i < categories.Count; i++)
        {
            if (!categories[i].Fill.Equals(XLColor.NoColor)) ws.Cell(startCat + 1 + i, 1).Style.Fill.BackgroundColor = categories[i].Fill;
        }
        r += 2;

        ws.Cell(r, 1).Value = "Суми за избрания период";
        ws.Cell(r, 1).Style.Font.Bold = true;
        r++;
        var totals = new List<(string Name, decimal Nap, decimal Acc)>
        {
            ("Брой записи", result.NapInWindow.Count, result.AccInWindow.Count),
            ("ДО с право на ДК (кол. 10 + 12)", result.NapBase, result.AccBase),
            ("ДДС кредит (кол. 11 + 13)", result.NapVat, result.AccVat),
            ("Без право на ДК (кол. 9)", result.NapInWindow.Sum(x => x[AmountCol.C9]), result.AccInWindow.Sum(x => x[AmountCol.C9])),
            ("Общо (кол. 9–15)", result.NapTotal, result.AccTotal),
        };
        if (result.Has8aAmounts)
            totals.Add(("Кол. 8а (суми)", result.Periods[^1].Nap8a, result.Periods[^1].Acc8a));
        int startTotals = r;
        WriteTable(ws, r, new List<Col<(string Name, decimal Nap, decimal Acc)>>
        {
            new("Показател", 34, x => x.Name),
            new("НАП", 16, x => x.Nap, Money, NapFill),
            new("Счетоводство", 16, x => x.Acc, Money, AccFill),
            new("Разлика (счет. − НАП)", 20, x => x.Acc - x.Nap, Money),
        }, totals, autoFilter: false, freeze: false);
        ws.Range(startTotals + 1, 2, startTotals + 1, 4).Style.NumberFormat.Format = IntFormat;

        ws.Column(1).Width = 36;
        ws.Column(2).Width = 34;
        PrintSetup(ws, 0, fitToWidth: true);
    }

    // ---------------------------------------------------------------- results

    private static void WriteResults(IXLWorksheet ws, ComparisonResult result, IReadOnlyList<ResultItem> items, int headerRow)
    {
        var cols = new List<Col<ResultItem>>
        {
            new("№", 6, i => i.Id, IntFormat),
            new("Статус", 13, i => ResultText.Category(i.Category)),
            new("Как е свързан", 18, i => ResultText.Method(i.Method)),
            new("Разлики / бележки", 60, i => i.Summary),
            new("Период НАП", 11, i => i.Nap?.PeriodText, TextFormat, NapFill),
            new("Период Счет.", 11, i => i.Acc?.PeriodText, TextFormat, AccFill),
            new("Вид НАП", 16, i => i.Nap?.First.DocTypeText, null, NapFill),
            new("Вид Счет.", 16, i => i.Acc?.First.DocTypeText, null, AccFill),
            new("Номер НАП", 17, i => i.Nap?.First.DocNo, TextFormat, NapFill),
            new("Номер Счет.", 17, i => i.Acc?.First.DocNo, TextFormat, AccFill),
            new("Дата НАП", 11, i => i.Nap?.DocDate, DateFormat, NapFill),
            new("Дата Счет.", 11, i => i.Acc?.DocDate, DateFormat, AccFill),
            new("ИН НАП", 15, i => i.Nap?.First.CounterpartyId, TextFormat, NapFill),
            new("ИН Счет.", 15, i => i.Acc?.First.CounterpartyId, TextFormat, AccFill),
            new("Контрагент НАП", 30, i => i.Nap?.First.CounterpartyName, null, NapFill),
            new("Контрагент Счет.", 30, i => i.Acc?.First.CounterpartyName, null, AccFill),
            new("8а НАП", 9, i => Raw8a(i.Nap), TextFormat, NapFill),
            new("8а Счет.", 9, i => Raw8a(i.Acc), TextFormat, AccFill),
        };
        foreach (var c in AmountCols.All)
        {
            cols.Add(new($"Кол.{AmountCols.Label(c)} НАП", 12, i => i.Nap?[c], Money, NapFill));
            cols.Add(new($"Кол.{AmountCols.Label(c)} Счет.", 12, i => i.Acc?[c], Money, AccFill));
        }
        cols.AddRange(
        [
            new("Общо НАП", 13, i => i.Nap?.Total, Money, NapFill),
            new("Общо Счет.", 13, i => i.Acc?.Total, Money, AccFill),
            new("Разлика общо", 12, i => i.DeltaTotal, Money),
            new("ДДС НАП (11+13)", 13, i => i.Nap?.VatCredit, Money, NapFill),
            new("ДДС Счет. (11+13)", 13, i => i.Acc?.VatCredit, Money, AccFill),
            new("Разлика ДДС", 12, i => i.DeltaVat, Money),
            new("Редове НАП", 8, i => i.Nap?.Lines.Count, IntFormat, NapFill),
            new("Редове Счет.", 8, i => i.Acc?.Lines.Count, IntFormat, AccFill),
            new("Източник НАП", 30, i => i.Nap is null ? null : Sources(i.Nap), null, NapFill),
            new("Източник Счет.", 30, i => i.Acc is null ? null : Sources(i.Acc), null, AccFill),
        ]);

        WriteTable(ws, headerRow, cols, items, freezeColumns: 4);
        PrintSetup(ws, headerRow, fitToWidth: false);

        var colIndex = cols.Select((c, i) => (c.Title, Index: i + 1)).ToDictionary(x => x.Title, x => x.Index);
        for (int i = 0; i < items.Count; i++)
        {
            int row = headerRow + 1 + i;
            var item = items[i];
            ws.Cell(row, colIndex["Статус"]).Style.Fill.BackgroundColor = CategoryFill(item.Category);
            foreach (var d in item.Differences)
            {
                var prefix = d.Kind switch
                {
                    DiffKind.Period => "Период",
                    DiffKind.DocType => "Вид",
                    DiffKind.DocNo => "Номер",
                    DiffKind.DocDate => "Дата",
                    DiffKind.CounterpartyId or DiffKind.CounterpartyIdFormat => "ИН",
                    DiffKind.Name => "Контрагент",
                    DiffKind.Col8a => "8а",
                    DiffKind.Amount when d.Column is { } c => "Кол." + AmountCols.Label(c),
                    DiffKind.Total => "Общо",
                    DiffKind.LineCount => "Редове",
                    _ => null,
                };
                if (prefix is null) continue;
                var fill = SeverityFill(d.Severity);
                foreach (var suffix in new[] { " НАП", " Счет." })
                {
                    if (colIndex.TryGetValue(prefix + suffix, out var ci)) ws.Cell(row, ci).Style.Fill.BackgroundColor = fill;
                }
            }
        }
    }

    // ---------------------------------------------------------------- web edition (2026-11-17): different VAT treatment

    public const string VatTreatmentSheet = "Различно ДДС третиране";

    /// <summary>The documents whose VAT is treated differently (<see cref="ResultItem.DifferentVatTreatment"/>) – they keep their status.</summary>
    private static void WriteVatTreatment(IXLWorksheet ws, ComparisonResult result)
    {
        var items = result.Items.Where(i => i.DifferentVatTreatment)
            .OrderBy(i => i.SortPeriod?.Index ?? int.MaxValue).ThenBy(i => i.Id).ToList();
        Title(ws, "Различно ДДС третиране",
            "Документи, които съвпадат с обявеното от доставчика, но ДДС е третирано различно: без право на данъчен кредит (кол. 9), " +
            "с частичен кредит (кол. 12 и 13) или касова отчетност само от едната страна. Статусът им остава; обикновено е наред, " +
            "но си струва да се провери.",
            $"Период {result.WindowLabel} · {Fmt.Count(items.Count)} {(items.Count == 1 ? "документ" : "документа")}");
        const int headerRow = 5;
        if (items.Count == 0)
        {
            ws.Cell(headerRow, 1).Value = "Няма документи с различно ДДС третиране.";
            ws.Column(1).Width = 60;
            return;
        }
        var cols = new List<Col<ResultItem>>
        {
            new("№", 6, i => i.Id, IntFormat),
            new("Статус", 13, i => ResultText.Category(i.Category)),
            new("Какво е различно", 44, i => CorrectionAdvisor.VatTreatmentText(i), Wrap: true),
            new("Какво да проверите", 44, i => CorrectionAdvisor.VatTreatmentCheck(i), Wrap: true),
            new("Период НАП", 11, i => i.Nap?.PeriodText, TextFormat, NapFill),
            new("Период Счет.", 11, i => i.Acc?.PeriodText, TextFormat, AccFill),
            new("Вид НАП", 16, i => i.Nap?.First.DocTypeText, null, NapFill),
            new("Вид Счет.", 16, i => i.Acc?.First.DocTypeText, null, AccFill),
            new("Номер", 17, i => i.Reference.DocNo, TextFormat),
            new("Дата", 11, i => i.Main.DocDate, DateFormat),
            new("ИН", 15, i => i.Reference.CounterpartyId, TextFormat),
            new("Контрагент", 30, i => i.Reference.CounterpartyName),
            new("Общо НАП", 13, i => i.Nap?.Total, Money, NapFill),
            new("ДДС НАП", 12, i => i.Nap?.VatCredit, Money, NapFill),
        };
        foreach (var c in new[] { AmountCol.C9, AmountCol.C10, AmountCol.C11, AmountCol.C12, AmountCol.C13 })
            cols.Add(new($"Кол.{AmountCols.Label(c)} Счет.", 12, i => i.Acc?[c], Money, AccFill));
        cols.Add(new("ДДС кредит Счет. (11+13)", 13, i => i.Acc?.VatCredit, Money, AccFill));
        cols.Add(new("Разлика ДДС", 12, i => i.DeltaVat, Money));
        WriteTable(ws, headerRow, cols, items, freezeColumns: 2);
        for (int k = 0; k < items.Count; k++)
            ws.Cell(headerRow + 1 + k, 2).Style.Fill.BackgroundColor = CategoryFill(items[k].Category);
        PrintSetup(ws, headerRow, fitToWidth: false);
    }

    private static string? Raw8a(DocGroup? g) =>
        g is null ? null : string.Join(", ", g.Lines.Select(l => l.Col8a.Trim()).Where(v => v.Length > 0).Distinct());

    private static string Sources(DocGroup g) =>
        string.Join("; ", g.Lines.Select(l => $"{l.SourceFile}:{l.SourceRow}"));

    // ---------------------------------------------------------------- periods

    private static void WritePeriods(IXLWorksheet ws, ComparisonResult result)
    {
        var cols = new List<Col<PeriodSummaryRow>>
        {
            new("Период", 10, p => p.Label),
            new("Бр. НАП", 8, p => p.NapCount, IntFormat, NapFill),
            new("Бр. Счет.", 8, p => p.AccCount, IntFormat, AccFill),
        };
        foreach (var c in AmountCols.All)
        {
            cols.Add(new($"Кол.{AmountCols.Label(c)} НАП", 13, p => p.Nap[(int)c], Money, NapFill));
            cols.Add(new($"Кол.{AmountCols.Label(c)} Счет.", 13, p => p.Acc[(int)c], Money, AccFill));
            cols.Add(new($"Разлика {AmountCols.Label(c)}", 11, p => p.Delta(c), Money));
        }
        if (result.Has8aAmounts)
        {
            cols.Add(new("Кол.8а НАП", 13, p => p.Nap8a, Money, NapFill));
            cols.Add(new("Кол.8а Счет.", 13, p => p.Acc8a, Money, AccFill));
            cols.Add(new("Разлика 8а", 11, p => p.Delta8a, Money));
        }
        cols.AddRange(
        [
            new("Общо НАП", 14, p => p.NapTotal, Money, NapFill),
            new("Общо Счет.", 14, p => p.AccTotal, Money, AccFill),
            new("Разлика общо", 12, p => p.DeltaTotal, Money),
            new("ДДС НАП", 13, p => p.NapVat, Money, NapFill),
            new("ДДС Счет.", 13, p => p.AccVat, Money, AccFill),
            new("Разлика ДДС", 12, p => p.DeltaVat, Money),
            new("За преглед", 9, p => p.Issues, IntFormat),
            new("С разлики", 9, p => p.Different, IntFormat),
            new("Вероятни", 9, p => p.Probable, IntFormat),
            new("Друг период", 9, p => p.OtherPeriod, IntFormat),
            new("Само НАП", 9, p => p.OnlyNap, IntFormat),
            new("Само Счет.", 9, p => p.OnlyAccounting, IntFormat),
        ]);

        var rows = result.Periods;
        int last = WriteTable(ws, 1, cols, rows, freezeColumns: 1);
        PrintSetup(ws, 1, fitToWidth: false);
        if (rows.Count > 0 && rows[^1].IsTotal)
        {
            var totalRange = ws.Range(last, 1, last, cols.Count);
            totalRange.Style.Font.Bold = true;
            totalRange.Style.Fill.BackgroundColor = TotalFill;
        }
    }

    private static void WriteCounterparties(IXLWorksheet ws, ComparisonResult result)
    {
        WriteTable(ws, 1, new List<Col<CounterpartySummaryRow>>
        {
            new("ИН", 16, c => c.Id, TextFormat),
            new("Контрагент", 40, c => c.Name),
            new("Бр. НАП", 9, c => c.NapCount, IntFormat, NapFill),
            new("Бр. Счет.", 9, c => c.AccCount, IntFormat, AccFill),
            new("Общо НАП", 15, c => c.NapTotal, Money, NapFill),
            new("Общо Счет.", 15, c => c.AccTotal, Money, AccFill),
            new("Разлика общо", 13, c => c.DeltaTotal, Money),
            new("ДДС НАП", 14, c => c.NapVat, Money, NapFill),
            new("ДДС Счет.", 14, c => c.AccVat, Money, AccFill),
            new("Разлика ДДС", 13, c => c.DeltaVat, Money),
            new("За преглед", 10, c => c.Issues, IntFormat),
        }, result.Counterparties, freezeColumns: 2);
        PrintSetup(ws, 1, fitToWidth: true);
    }

    internal static void WriteIssues(IXLWorksheet ws, IReadOnlyList<RecordIssue> issues, int headerRow)
    {
        WriteTable(ws, headerRow, new List<Col<RecordIssue>>
        {
            new("Страна", 13, i => Fmt.Side(i.Record.Side)),
            new("Ниво", 11, i => SeverityText(i.Severity)),
            new("Проверка", 22, i => i.KindText),
            new("Период", 10, i => i.Record.EffectivePeriod?.ToString(), TextFormat),
            new("Вид", 16, i => i.Record.DocTypeText),
            new("Номер", 17, i => i.Record.DocNo, TextFormat),
            new("Дата", 11, i => i.Record.DocDate, DateFormat),
            new("ИН", 15, i => i.Record.CounterpartyId, TextFormat),
            new("Контрагент", 30, i => i.Record.CounterpartyName),
            new("Общо", 13, i => i.Record.Total, Money),
            new("Съобщение", 70, i => i.Message, Wrap: true),
            new("Източник", 30, i => i.Record.SourceRef),
        }, issues);
        for (int i = 0; i < issues.Count; i++) ws.Cell(headerRow + 1 + i, 2).Style.Fill.BackgroundColor = SeverityFill(issues[i].Severity);
        PrintSetup(ws, headerRow, fitToWidth: true);
    }

    private static void WriteImportLog(IXLWorksheet ws, IReadOnlyList<ImportResult> napImports, IReadOnlyList<ImportResult> accImports)
    {
        var rows = new List<(string Side, string File, string Level, int? Row, string Text)>();
        foreach (var m in ImportDiagnostics.CheckOverlaps(napImports.Concat(accImports)))
            rows.Add((Fmt.Side(m.Side), "(няколко файла)", LevelText(m.Level), null, m.Text));
        foreach (var imp in napImports.Concat(accImports))
        {
            rows.Add((Fmt.Side(imp.Side), imp.FileName, imp.Failed ? "Грешка" : "Инфо", null,
                imp.Failed ? "Файлът не е прочетен." : $"Формат: {imp.FormatName}; фирма: {imp.CompanyName ?? "—"}; период: {imp.PeriodLabel}; записи: {imp.Records.Count}"));
            rows.AddRange(imp.Messages.Select(m => (Fmt.Side(imp.Side), imp.FileName, LevelText(m.Level), m.Row, m.Text)));
        }

        WriteTable(ws, 1, new List<Col<(string Side, string File, string Level, int? Row, string Text)>>
        {
            new("Страна", 13, x => x.Side),
            new("Файл", 34, x => x.File),
            new("Ниво", 11, x => x.Level),
            new("Ред", 8, x => x.Row, IntFormat),
            new("Съобщение", 110, x => x.Text, Wrap: true),
        }, rows);
        PrintSetup(ws, 1, fitToWidth: true);
    }

    private static void WriteRecords(IXLWorksheet ws, IReadOnlyList<DiaryRecord> records)
    {
        var cols = new List<Col<DiaryRecord>>
        {
            new("Период", 10, r => r.EffectivePeriod?.ToString(), TextFormat),
            new("№", 7, r => r.LineNo, IntFormat),
            new("Клон", 6, r => r.Branch, TextFormat),
            new("Вид документ", 20, r => r.DocTypeText),
            new("Номер", 17, r => r.DocNo, TextFormat),
            new("Дата", 11, r => r.DocDate, DateFormat),
            new("ИН по ЗДДС", 16, r => r.CounterpartyId, TextFormat),
            new("Контрагент", 34, r => r.CounterpartyName),
            new("Вид стока / услуга", 26, r => r.Description),
            new("8а", 8, r => r.Col8a, TextFormat),
        };
        foreach (var c in AmountCols.All) cols.Add(new(AmountCols.Label(c), 13, r => r[c], Money));
        cols.Add(new("Общо", 14, r => r.Total, Money));
        cols.Add(new("Файл", 30, r => r.SourceFile));
        cols.Add(new("Ред", 8, r => r.SourceRow, IntFormat));
        WriteTable(ws, 1, cols, records);
        PrintSetup(ws, 1, fitToWidth: false);
    }

    private static string LevelText(MessageLevel l) => l switch
    {
        MessageLevel.Error => "Грешка",
        MessageLevel.Warning => "Внимание",
        _ => "Инфо",
    };
}
