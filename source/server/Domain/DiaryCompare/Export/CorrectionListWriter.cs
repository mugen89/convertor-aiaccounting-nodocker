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
using static DiaryCompare.Core.Export.Xl;

namespace DiaryCompare.Core.Export;

/// <summary>
/// Short, printable lists of what has to be corrected – either in the accounting software (НАП taken as correct)
/// or in the diary for НАП (accounting taken as correct).
/// </summary>
public static class CorrectionListWriter
{
    public static string Title(CorrectionTarget target) => target == CorrectionTarget.Accounting
        ? "Списък за корекции в счетоводството"
        : "Списък за изясняване с доставчиците";

    public static void Write(string path, ComparisonResult result, CorrectionTarget target, string? company)
    {
        var rows = CorrectionAdvisor.Build(result, target);
        var side = target == CorrectionTarget.Accounting ? DiarySide.Accounting : DiarySide.Nap;
        var issues = result.Issues.Where(i => i.Record.Side == side).ToList();

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Корекции");
        var reference = target == CorrectionTarget.Accounting
            ? "За вярно е прието обявеното в НАП от доставчиците. Във втората колона е описано какво да се промени в счетоводството."
            : "За вярно е прието счетоводството. Във втората колона е описано какво да се изясни с доставчика.";
        Xl.Title(ws, Title(target),
            $"{(string.IsNullOrWhiteSpace(company) ? "" : company + " · ")}период {result.WindowLabel} · {rows.Count} документа · създаден на {DateTime.Now:dd.MM.yyyy HH:mm}",
            reference);
        LegendSheet.Point(ws, 4, 5);

        const int headerRow = 5;
        var ordered = rows.OrderBy(r => r.Item.SortPeriod?.Index ?? int.MaxValue).ThenBy(r => r.Item.Id).ToList();
        int index = 0;
        WriteTable(ws, headerRow, new List<Col<CorrectionRow>>
        {
            new("№", 5, _ => ++index, IntFormat),
            new("Какво да се направи", 58, r => r.Action, Wrap: true),
            new("Статус", 13, r => ResultText.Category(r.Item.Category)),
            new("Период", 10, r => r.Item.Main.PeriodText, TextFormat),
            new("Вид", 15, r => r.Item.Reference.DocTypeText, Wrap: true),
            new("Номер", 16, r => r.Item.Reference.DocNo, TextFormat),
            new("Дата", 11, r => r.Item.Main.DocDate, DateFormat),
            new("ИН", 15, r => r.Item.Reference.CounterpartyId, TextFormat),
            new("Контрагент", 26, r => r.Item.Reference.CounterpartyName, Wrap: true),
            new("В НАП", 32, r => r.NapText, null, NapFill, Wrap: true),
            new("В счетоводството", 32, r => r.AccText, null, AccFill, Wrap: true),
            new("Разлика ДДС (счет. − НАП)", 14, r => r.Item.DeltaVat, Money),
        }, ordered);
        for (int i = 0; i < ordered.Count; i++)
            ws.Cell(headerRow + 1 + i, 3).Style.Fill.BackgroundColor = CategoryFill(ordered[i].Item.Category);
        PrintSetup(ws, headerRow, fitToWidth: true);

        if (rows.Count > 0)
        {
            int total = headerRow + rows.Count + 1;
            ws.Cell(total, 11).Value = "Общо разлика в ДДС:";
            ws.Cell(total, 11).Style.Font.Bold = true;
            ws.Cell(total, 12).Value = rows.Sum(r => r.Item.DeltaVat);
            ws.Cell(total, 12).Style.NumberFormat.Format = Money;
            ws.Cell(total, 12).Style.Font.Bold = true;
        }

        var checks = wb.Worksheets.Add("Проверки на данните");
        Xl.Title(checks, $"Проверки на данните – {Fmt.Side(side)}",
            "Забележки по отделни записи, независимо от другата страна (невалиден ЕИК, дата след периода, дублирани документи и др.).");
        ExcelReportWriter.WriteIssues(checks, issues, headerRow: 4);
        LegendSheet.Add(wb, result, LegendFor.Corrections);

        ws.SetTabActive();
        wb.SaveAs(path);
    }
}
