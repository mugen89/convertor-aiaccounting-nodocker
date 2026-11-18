using System;
using System.Collections.Generic;
using System.IO;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.SS.Util;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // Writes the Microinvest import workbook. Port of `PrintFinalFile`,
    // `zz_TableConstructor.PrintAsTitle` and `PrintAsSheet`.
    // Always produces BIFF8 (.xls) — Microinvest Делта Pro does not read .xlsx.
    public static class MicroinvestWorkbookWriter
    {
        public static void Write(ConversionResult result, string destinationPath)
        {
            if (!result.HasExportableInvoices)
                throw new InvalidOperationException("Няма валидни фактури за експортиране.");

            using (var workbook = new HSSFWorkbook())
            {
                // Every value goes out as text — the sequence columns
                // („601/5;4531") and the leading-zero document numbers must not
                // be coerced to numbers.
                ICellStyle textStyle = workbook.CreateCellStyle();
                textStyle.DataFormat = workbook.CreateDataFormat().GetFormat("@");

                ICellStyle headerStyle = workbook.CreateCellStyle();
                headerStyle.DataFormat = textStyle.DataFormat;
                IFont headerFont = workbook.CreateFont();
                headerFont.IsBold = true;
                headerStyle.SetFont(headerFont);

                ISheet dataSheet = workbook.CreateSheet(OutputLayout.DataSheetName);
                int rowCounter = WriteOperations(dataSheet, result, textStyle);

                IList<OutputSetting> settings = OutputLayout.BuildSettings(rowCounter + 1);

                WriteHeader(dataSheet, settings, headerStyle);
                AutoFit(dataSheet, OutputLayout.ColumnCount);

                ISheet settingsSheet = workbook.CreateSheet(OutputLayout.SettingsSheetName);
                WriteSettingsSheet(settingsSheet, settings, textStyle);
                AutoFit(settingsSheet, 2);

                workbook.SetActiveSheet(0);

                using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    workbook.Write(output, true);
                }
            }
        }

        private static int WriteOperations(ISheet sheet, ConversionResult result, ICellStyle textStyle)
        {
            int rowIndex = OutputLayout.FirstDataRow - 1; // 0-based
            int written = 0;

            foreach (var invoice in result.ValidInvoices)
            {
                foreach (var operation in invoice.ToOperationRows())
                {
                    IRow sheetRow = sheet.CreateRow(rowIndex++);
                    string[] cells = operation.ToCells();

                    for (int c = 0; c < cells.Length; c++)
                    {
                        ICell cell = sheetRow.CreateCell(c, CellType.String);
                        cell.CellStyle = textStyle;
                        cell.SetCellValue(cells[c]);
                    }

                    written++;
                }
            }

            return written;
        }

        private static void WriteHeader(ISheet sheet, IList<OutputSetting> settings, ICellStyle headerStyle)
        {
            IRow headerRow = sheet.CreateRow(0);
            int column = 0;

            foreach (var setting in settings)
            {
                if (!setting.IsTitle) continue;
                ICell cell = headerRow.CreateCell(column++, CellType.String);
                cell.CellStyle = headerStyle;
                cell.SetCellValue(setting.TitleView);
            }
        }

        private static void WriteSettingsSheet(ISheet sheet, IList<OutputSetting> settings, ICellStyle textStyle)
        {
            IRow titleRow = sheet.CreateRow(0);
            ICell titleCell = titleRow.CreateCell(0, CellType.String);
            titleCell.SetCellValue("Настройка");

            // The second half of the merged pair still needs an explicit empty
            // string — a string cell left unset resolves to shared-string index 0.
            titleRow.CreateCell(1, CellType.String).SetCellValue(string.Empty);
            sheet.AddMergedRegion(new CellRangeAddress(0, 0, 0, 1));

            int rowIndex = 1;
            foreach (var setting in settings)
            {
                IRow row = sheet.CreateRow(rowIndex++);

                ICell nameCell = row.CreateCell(0, CellType.String);
                nameCell.CellStyle = textStyle;
                nameCell.SetCellValue(setting.FieldTitle);

                ICell valueCell = row.CreateCell(1, CellType.String);
                valueCell.CellStyle = textStyle;
                valueCell.SetCellValue(setting.FieldValue);
            }
        }

        private static void AutoFit(ISheet sheet, int columnCount)
        {
            for (int c = 0; c < columnCount; c++)
            {
                sheet.AutoSizeColumn(c);

                // AutoSizeColumn can produce very wide columns for the sequence
                // strings; cap it so the sheet stays readable.
                double width = sheet.GetColumnWidth(c);
                if (width > 12000) sheet.SetColumnWidth(c, 12000);
            }
        }
    }
}
