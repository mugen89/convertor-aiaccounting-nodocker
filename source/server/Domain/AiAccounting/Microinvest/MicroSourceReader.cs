using System;
using System.Collections.Generic;
using System.IO;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // A source row that could not be parsed into an AiAccountingRow.
    public sealed class SkippedRow
    {
        public int RowNumber { get; private set; }
        public string Reason { get; private set; }

        public SkippedRow(int rowNumber, string reason)
        {
            RowNumber = rowNumber;
            Reason = reason;
        }
    }

    public sealed class SourceReadResult
    {
        public List<AiAccountingRow> Rows { get; private set; }
        public List<SkippedRow> Skipped { get; private set; }
        public string SheetName { get; private set; }

        public SourceReadResult(List<AiAccountingRow> rows, List<SkippedRow> skipped, string sheetName)
        {
            Rows = rows;
            Skipped = skipped;
            SheetName = sheetName;
        }
    }

    // Reads the AI Accounting export sheet. Port of `Initial_Raw_parser` and
    // `TryParseAIRow`: every row is attempted and the ones that fail type
    // conversion (titles, spacers, the column-number row) are simply skipped,
    // which is how the original located the data without a header search.
    //
    // NPOI (not ExcelDataReader) is used here on purpose — the parse depends on
    // the same loose cell typing the VBA saw, and on writing BIFF8 back out.
    public static class SourceWorkbookReader
    {
        public static IWorkbook OpenWorkbook(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                return Path.GetExtension(path).ToLowerInvariant() == ".xls"
                    ? (IWorkbook)new HSSFWorkbook(stream)
                    : new XSSFWorkbook(stream);
            }
        }

        public static IList<string> ListSheets(string path)
        {
            var names = new List<string>();
            using (IWorkbook workbook = OpenWorkbook(path))
            {
                for (int i = 0; i < workbook.NumberOfSheets; i++)
                    names.Add(workbook.GetSheetName(i));
            }
            return names;
        }

        public static SourceReadResult Read(string path, int sheetIndex = 0)
        {
            using (IWorkbook workbook = OpenWorkbook(path))
            {
                if (workbook.NumberOfSheets == 0)
                    throw new InvalidOperationException("Файлът не съдържа работни листове.");

                if (sheetIndex < 0 || sheetIndex >= workbook.NumberOfSheets) sheetIndex = 0;

                ISheet sheet = workbook.GetSheetAt(sheetIndex);
                var rows = new List<AiAccountingRow>();
                var skipped = new List<SkippedRow>();

                // NPOI row indexes are 0-based; the VBA loop ran 1..LastRow.
                for (int i = 0; i <= sheet.LastRowNum; i++)
                {
                    IRow sheetRow = sheet.GetRow(i);
                    int rowNumber = i + 1;

                    if (sheetRow == null)
                    {
                        skipped.Add(new SkippedRow(rowNumber, "празен ред"));
                        continue;
                    }

                    try
                    {
                        rows.Add(ParseRow(sheetRow, rowNumber));
                    }
                    catch (Exception ex)
                    {
                        skipped.Add(new SkippedRow(rowNumber, ex.Message));
                    }
                }

                return new SourceReadResult(rows, skipped, sheet.SheetName);
            }
        }

        private static AiAccountingRow ParseRow(IRow sheetRow, int rowNumber)
        {
            Func<int, object> Cell = column => GetCellValue(sheetRow, column);
            Func<int, string> Text = column => VbaValues.CellText(Cell(column));
            Func<int, double> Dbl = column => VbaValues.SecureDbl(Cell(column));
            Func<int, DateTime> Date = column => VbaValues.RequireDate(Cell(column));

            var item = new AiAccountingRow
            {
                RowId = rowNumber,

                Id = VbaValues.RequireLong(Cell(1)),
                DocType = Text(2),
                DocTypeId = VbaValues.RequireLong(Cell(3)),
                DocId = Text(4),

                DateDoc = Date(5),
                DateUpload = Date(6),
                DateFirstExport = Date(7),
                DateAccountingPeriod = ParseAccountingPeriod(Cell(8)),

                CounterPartyName = Text(9),
                CounterPartyVat = Text(10),

                MainAccountDebitCode = Text(11),
                MainAccountDebitName = Text(12),
                MainAnaliticDebitCode = Text(13),
                MainAnaliticDebitName = Text(14),
                MainAnaliticControlName = Text(15),

                DateAccounting = Date(16),

                InvoiceItemType = Text(17),
                InvoiceItemName = Text(18),
                InvoiceItemQuantity = Dbl(19),
                InvoiceCurrency = Text(20).Trim().ToUpperInvariant(),
                InvoiceSinglePrice = Dbl(21),

                AmtInvoiceItemNeto = Dbl(22),
                InvoiceTaxPercent = Text(23),
                AmtInvoiceItemDds = Dbl(24),
                AmtInvoiceItemTotal = Dbl(25),

                InvoiceItemDdsType = Text(26),
                InvoiceItemBuyerTaxCreditPercent = Text(27),

                AmtDiaryNoDds = Dbl(28),
                AmtDiaryFullBase = Dbl(29),
                AmtDiaryFullDds = Dbl(30),
                AmtDiaryPartialBase = Dbl(31),
                AmtDiaryPartialDds = Dbl(32),
                MarkNoDiary = Text(33),

                InvoiceItemPaymentType = Text(34),

                MainAccountCreditCode = Text(35),
                CashAccountCreditCode = Text(36),

                AccountingOperationCode = ((long)VbaValues.SecureDbl(Cell(37))).ToString(),
                AccountingOperationName = Text(38),
                CashAccountingOperationCode = Text(39),
                CashAccountingOperationName = Text(40),

                CommentSection = Text(41),
                MiscFolderCode = ((long)VbaValues.SecureDbl(Cell(42))).ToString(),
                MiscFolderName = Text(43),
            };

            item.SetRelevantValues();
            item.ValidItem = true;

            return item;
        }

        // „Данъчен Период на Експорта" is a bare "MM.yyyy", which the original
        // turned into a date by prefixing "01.". A cell that already holds a real
        // date is taken as-is and snapped to the first of its month, so the prefix
        // cannot corrupt it.
        private static DateTime ParseAccountingPeriod(object value)
        {
            if (value is DateTime)
            {
                var dt = (DateTime)value;
                return new DateTime(dt.Year, dt.Month, 1);
            }

            string text = VbaValues.CellText(value).Trim();
            if (text.Length == 0)
                throw new VbaConversionException("Липсва данъчен период.");

            DateTime? parsed = VbaValues.SecureDate("01." + text);
            if (parsed == null)
                throw new VbaConversionException("Невалиден данъчен период «" + text + "».");

            return new DateTime(parsed.Value.Year, parsed.Value.Month, 1);
        }

        // Reads a 1-based column as the loosely typed value VBA's `.Value` returned.
        private static object GetCellValue(IRow row, int oneBasedColumn)
        {
            ICell cell = row.GetCell(oneBasedColumn - 1, MissingCellPolicy.RETURN_BLANK_AS_NULL);
            if (cell == null) return null;

            CellType type = cell.CellType == CellType.Formula ? cell.CachedFormulaResultType : cell.CellType;

            switch (type)
            {
                case CellType.String:
                    string s = cell.StringCellValue;
                    return string.IsNullOrEmpty(s) ? null : s;

                case CellType.Numeric:
                    if (DateUtil.IsCellDateFormatted(cell))
                    {
                        try
                        {
                            DateTime? d = cell.DateCellValue;
                            if (d != null) return d.Value;
                            return cell.NumericCellValue;
                        }
                        catch (Exception)
                        {
                            return cell.NumericCellValue;
                        }
                    }

                    return cell.NumericCellValue;

                case CellType.Boolean:
                    return cell.BooleanCellValue;

                default:
                    return null;
            }
        }
    }
}
