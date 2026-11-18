using System.Collections.Generic;
using System.IO;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace SchetiSalesConvertor.Web.Grid
{
    // The desktop opened an unsaved Excel workbook through COM for "Шаблон",
    // "Експорт" and "Експорт на липсващите" — bold, light-blue header row,
    // text-formatted columns, auto-fit. The web build produces the same sheet
    // as an .xlsx download.
    public static class XlsxWriter
    {
        public static byte[] Sheet(string sheetName, IList<string> headers, IEnumerable<IList<string>> rows,
                                   bool textColumns = true)
        {
            using (var wb = new XSSFWorkbook())
            {
                var sheet = wb.CreateSheet(string.IsNullOrWhiteSpace(sheetName) ? "Sheet1" : sheetName);

                var textFormat = wb.CreateDataFormat().GetFormat("@");
                var textStyle = wb.CreateCellStyle();
                textStyle.DataFormat = textFormat;

                var headerFont = wb.CreateFont();
                headerFont.IsBold = true;
                var headerStyle = (XSSFCellStyle)wb.CreateCellStyle();
                headerStyle.SetFont(headerFont);
                headerStyle.FillPattern = FillPattern.SolidForeground;
                var fill = new XSSFColor();
                fill.SetRgb(new byte[] { 210, 230, 245 });
                headerStyle.SetFillForegroundColor(fill);
                if (textColumns) headerStyle.DataFormat = textFormat;

                var head = sheet.CreateRow(0);
                for (int i = 0; i < headers.Count; i++)
                {
                    var cell = head.CreateCell(i, CellType.String);
                    cell.SetCellValue(headers[i] ?? "");
                    cell.CellStyle = headerStyle;
                    if (textColumns) sheet.SetDefaultColumnStyle(i, textStyle);
                }

                int r = 1;
                if (rows != null)
                {
                    foreach (var values in rows)
                    {
                        var row = sheet.CreateRow(r++);
                        for (int i = 0; i < values.Count; i++)
                        {
                            var cell = row.CreateCell(i, CellType.String);
                            cell.SetCellValue(values[i] ?? "");
                            if (textColumns) cell.CellStyle = textStyle;
                        }
                    }
                }

                for (int i = 0; i < headers.Count; i++)
                {
                    try { sheet.AutoSizeColumn(i); } catch { /* font metrics unavailable — keep default width */ }
                    if (sheet.GetColumnWidth(i) < 12 * 256) sheet.SetColumnWidth(i, 12 * 256);
                }

                using (var ms = new MemoryStream())
                {
                    wb.Write(ms, true);
                    return ms.ToArray();
                }
            }
        }

        public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    }
}
