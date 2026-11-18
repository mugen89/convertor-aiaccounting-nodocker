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

namespace DiaryCompare.Core.Export;

/// <summary>Shared helpers for the Excel reports.</summary>
internal static class Xl
{
    public const string Money = "#,##0.00;[Red]-#,##0.00;\"–\"";
    public const string DateFormat = "dd.mm.yyyy";
    public const string IntFormat = "#,##0";
    public const string TextFormat = "@";

    public static readonly XLColor HeaderFill = XLColor.FromArgb(30, 41, 59);
    public static readonly XLColor NapFill = XLColor.FromArgb(235, 243, 253);
    public static readonly XLColor AccFill = XLColor.FromArgb(236, 247, 238);
    public static readonly XLColor TotalFill = XLColor.FromArgb(226, 232, 240);
    public static readonly XLColor CriticalFill = XLColor.FromArgb(254, 202, 202);
    public static readonly XLColor WarningFill = XLColor.FromArgb(253, 230, 138);
    public static readonly XLColor InfoFill = XLColor.FromArgb(191, 219, 254);

    public sealed record Col<T>(string Title, double Width, Func<T, object?> Value, string? Format = null, XLColor? Fill = null, bool Wrap = false);

    public static XLColor CategoryFill(ResultCategory c) => c switch
    {
        ResultCategory.Match => XLColor.FromArgb(220, 252, 231),
        ResultCategory.Different => XLColor.FromArgb(254, 243, 199),
        ResultCategory.Probable => XLColor.FromArgb(243, 232, 255),
        ResultCategory.OtherPeriod => XLColor.FromArgb(224, 242, 254),
        ResultCategory.OnlyNap => XLColor.FromArgb(254, 226, 226),
        ResultCategory.OnlyAccounting => XLColor.FromArgb(255, 237, 213),
        ResultCategory.NotInReport => XLColor.FromArgb(241, 245, 249),
        ResultCategory.PeriodOnly => XLColor.FromArgb(236, 252, 203),
        _ => XLColor.NoColor,
    };

    public static XLColor SeverityFill(DiffSeverity s) => s switch
    {
        DiffSeverity.Critical => CriticalFill,
        DiffSeverity.Warning => WarningFill,
        _ => InfoFill,
    };

    public static string SeverityText(DiffSeverity s) => s switch
    {
        DiffSeverity.Critical => "Критично",
        DiffSeverity.Warning => "Внимание",
        _ => "Инфо",
    };

    /// <summary>Writes a header row and the rows; returns the last row number.</summary>
    public static int WriteTable<T>(IXLWorksheet ws, int headerRow, IReadOnlyList<Col<T>> cols, IReadOnlyList<T> rows,
        bool autoFilter = true, bool freeze = true, int freezeColumns = 0)
    {
        for (int c = 0; c < cols.Count; c++) ws.Cell(headerRow, c + 1).Value = cols[c].Title;
        var header = ws.Range(headerRow, 1, headerRow, cols.Count);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = HeaderFill;
        header.Style.Alignment.WrapText = true;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(headerRow).Height = 30;

        for (int i = 0; i < rows.Count; i++)
        {
            for (int c = 0; c < cols.Count; c++) Set(ws.Cell(headerRow + 1 + i, c + 1), cols[c].Value(rows[i]));
        }

        int last = headerRow + rows.Count;
        for (int c = 0; c < cols.Count; c++)
        {
            if (ws.Column(c + 1).Width < cols[c].Width || headerRow == 1) ws.Column(c + 1).Width = cols[c].Width;
            if (rows.Count == 0) continue;
            var range = ws.Range(headerRow + 1, c + 1, last, c + 1);
            if (cols[c].Format is { } f) range.Style.NumberFormat.Format = f;
            if (cols[c].Fill is { } fill) range.Style.Fill.BackgroundColor = fill;
            if (cols[c].Wrap)
            {
                range.Style.Alignment.WrapText = true;
                range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            }
        }

        if (autoFilter && rows.Count > 0) ws.Range(headerRow, 1, last, cols.Count).SetAutoFilter();
        if (freeze) ws.SheetView.Freeze(headerRow, freezeColumns);
        return last;
    }

    /// <summary>Landscape A4 with the header row repeated on every page; optionally one page wide.</summary>
    public static void PrintSetup(IXLWorksheet ws, int headerRow, bool fitToWidth)
    {
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.Margins.Left = 0.4;
        ws.PageSetup.Margins.Right = 0.4;
        ws.PageSetup.Margins.Top = 0.5;
        ws.PageSetup.Margins.Bottom = 0.5;
        if (headerRow > 0) ws.PageSetup.SetRowsToRepeatAtTop(headerRow, headerRow);
        if (fitToWidth) ws.PageSetup.FitToPages(1, 0);
        var footer = ws.PageSetup.Footer.Center;
        footer.AddText("Страница ");
        footer.AddText(XLHFPredefinedText.PageNumber);
        footer.AddText(" от ");
        footer.AddText(XLHFPredefinedText.NumberOfPages);
    }

    public static void Title(IXLWorksheet ws, string title, params string[] subtitles)
    {
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 15;
        for (int i = 0; i < subtitles.Length; i++)
        {
            ws.Cell(2 + i, 1).Value = subtitles[i];
            ws.Cell(2 + i, 1).Style.Font.FontColor = XLColor.FromArgb(71, 85, 105);
        }
    }

    public static void Set(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                cell.Value = Blank.Value;
                break;
            case string s:
                cell.Value = s;
                break;
            case decimal d:
                cell.Value = d;
                break;
            case int i:
                cell.Value = i;
                break;
            case double dbl:
                cell.Value = dbl;
                break;
            case DateOnly date:
                cell.Value = date.ToDateTime(TimeOnly.MinValue);
                break;
            case DateTime dt:
                cell.Value = dt;
                break;
            case bool b:
                cell.Value = b;
                break;
            default:
                cell.Value = value.ToString();
                break;
        }
    }
}
