using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.XSSF.UserModel;

namespace SchetiSalesConvertor.Web.Rates
{
    // Exchange rates as an Excel workbook, for whoever wants to check them:
    // dates are dates and rates are numbers, so they can be filtered and
    // calculated with. The spin-off's RatesWorkbook (1.2.2), the same columns —
    // and since 2026-12-07 the leva ones for the days before the euro, as the
    // page has them: „Единици“, „Лева (BGN)“, „За 1 лев“ (БНБ's numbers, in
    // General, so a cell shows what БНБ wrote). A table has the columns of the
    // eras its rows are in; a row fills those of its own.
    public static class RatesWorkbook
    {
        public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        public const string SheetName = "Курсове";

        private enum Col { Day, Code, Name, Units, Leva, PerLev, PerEuro, EuroPer, Published }

        private static readonly Dictionary<Col, (string Header, int Width)> Columns = new Dictionary<Col, (string, int)>
        {
            [Col.Day] = ("Дата", 13), [Col.Code] = ("Код", 8), [Col.Name] = ("Валута", 30),
            [Col.Units] = ("Единици", 10), [Col.Leva] = ("Лева (BGN)", 13), [Col.PerLev] = ("За 1 лев", 13),
            [Col.PerEuro] = ("За 1 евро", 16), [Col.EuroPer] = ("Евро за единица", 19), [Col.Published] = ("Курс от", 13),
        };

        //   title — what the rates are of; notes — lines under it (the period,
        //   where the rates are from); lines — the rates, in the order written.
        public static byte[] Build(string title, IReadOnlyList<string> notes, IReadOnlyList<RateLine> lines)
        {
            var cols = new List<Col> { Col.Day, Col.Code, Col.Name };
            if (lines.Any(l => l.InLeva)) cols.AddRange(new[] { Col.Units, Col.Leva, Col.PerLev });
            if (lines.Count == 0 || lines.Any(l => !l.InLeva)) cols.AddRange(new[] { Col.PerEuro, Col.EuroPer });
            cols.Add(Col.Published);

            using (var workbook = new XSSFWorkbook())
            {
                ISheet sheet = workbook.CreateSheet(SheetName);
                for (int c = 0; c < cols.Count; c++) sheet.SetColumnWidth(c, Columns[cols[c]].Width * 256);

                ICellStyle heading = Style(workbook, "", true, 13), header = Style(workbook, "", true, 0);
                header.FillForegroundColor = IndexedColors.Grey25Percent.Index;
                header.FillPattern = FillPattern.SolidForeground;
                ICellStyle date = Style(workbook, "dd.mm.yyyy", false, 0);
                ICellStyle rate = Style(workbook, "#,##0.0000####", false, 0);
                ICellStyle reverse = Style(workbook, "#,##0.000000####", false, 0);
                ICellStyle plain = Style(workbook, "", false, 0);   // General: БНБ's leva numbers as they are

                int at = 0;
                Text(sheet.CreateRow(at++), 0, title, heading);
                foreach (string note in notes) sheet.CreateRow(at++).CreateCell(0).SetCellValue(note);
                at++;

                int headers = at++;
                IRow titles = sheet.CreateRow(headers);
                for (int c = 0; c < cols.Count; c++) Text(titles, c, Columns[cols[c]].Header, header);

                foreach (var line in lines)
                {
                    IRow row = sheet.CreateRow(at++);
                    for (int c = 0; c < cols.Count; c++)
                    {
                        switch (cols[c])
                        {
                            case Col.Day: Date(row, c, line.Day, date); break;
                            case Col.Code: row.CreateCell(c).SetCellValue(line.Code); break;
                            case Col.Name: row.CreateCell(c).SetCellValue(line.Name); break;
                            case Col.Units: if (line.InLeva) Number(row, c, line.Units, plain); break;
                            case Col.Leva: if (line.InLeva) Number(row, c, line.Rate, plain); break;
                            case Col.PerLev: if (line.InLeva) Number(row, c, line.Reverse, plain); break;
                            case Col.PerEuro: if (!line.InLeva) Number(row, c, line.Rate, rate); break;
                            case Col.EuroPer: if (!line.InLeva) Number(row, c, 1m / line.Rate, reverse); break;
                            case Col.Published: Date(row, c, line.Published, date); break;
                        }
                    }
                }

                sheet.CreateFreezePane(0, headers + 1);
                if (lines.Count > 0) sheet.SetAutoFilter(new CellRangeAddress(headers, at - 1, 0, cols.Count - 1));

                using (var stream = new MemoryStream())
                {
                    workbook.Write(stream, true);
                    return stream.ToArray();
                }
            }
        }

        private static ICellStyle Style(XSSFWorkbook workbook, string format, bool bold, double points)
        {
            ICellStyle style = workbook.CreateCellStyle();
            if (format.Length > 0) style.DataFormat = workbook.CreateDataFormat().GetFormat(format);
            if (!bold) return style;

            IFont font = workbook.CreateFont();
            font.IsBold = true;
            if (points > 0) font.FontHeightInPoints = points;
            style.SetFont(font);
            return style;
        }

        private static void Text(IRow row, int column, string value, ICellStyle style)
        {
            ICell cell = row.CreateCell(column);
            cell.SetCellValue(value);
            cell.CellStyle = style;
        }

        private static void Date(IRow row, int column, DateTime value, ICellStyle style)
        {
            ICell cell = row.CreateCell(column);
            cell.SetCellValue(value);
            cell.CellStyle = style;
        }

        private static void Number(IRow row, int column, decimal value, ICellStyle style)
        {
            ICell cell = row.CreateCell(column);
            cell.SetCellValue((double)value);
            cell.CellStyle = style;
        }
    }
}
