using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // SkladInvoice — "Складов софтуер (фактура)".
    //
    // Layout quirks:
    //  * Two-row header with merged cells on rows 3 and 4 (1-based). Data
    //    starts at Excel row 5, so we skip the first 4 rows.
    //  * Document-date column (D) is a real Excel date cell that displays as
    //    "01-Фев-2026 12:12:28" but stores a DateTime serial. ExcelDataReader
    //    returns a DateTime here; ToString() then yields the current culture's
    //    long form. CoreParser.SecureDate already accepts both the numeric
    //    serial and the dd.MM.yyyy stringified form (and strips any time part),
    //    so we just store ToString() and let DocDate's getter parse it.
    //  * Column E (CounterpartyName) sometimes carries a leading "#" prefix
    //    inserted by the source software — stripped on import.
    //
    // Column map:
    //   1  (A)  — skip (row index)
    //   2  (B)  DocTypeStr
    //   3  (C)  DocID
    //   4  (D)  RawDocDate
    //   5  (E)  CounterpartyName       (leading "#" stripped)
    //   6  (F)  CounterpartyEIK
    //   7  (G)  CounterpartyVAT        (falls back to EIK when blank or len < 2)
    //   8  (H)  — skip
    //   9  (I)  — skip
    //   10 (J)  RawAmountNet
    //   11 (K)  RawAmountTax
    //   12 (L)  RawAmountTotal
    //   13 (M)  RawPaymentType
    public class ExcelSkladInvoiceImport_01 : IImportStrategy
    {
        // Data starts at Excel row 5 → zero-based index 4.
        private const int FirstDataRowIndex = 4;

        public SourceContainerCollection Import(string filePath)
        {
            var collection = new SourceContainerCollection();

            try
            {
                using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var result = reader.AsDataSet();
                    var table = result.Tables[0];

                    for (int i = FirstDataRowIndex; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        if (row.ItemArray.Length < 6) continue;

                        if (string.IsNullOrWhiteSpace(SafeCell(row, 1)) &&
                            string.IsNullOrWhiteSpace(SafeCell(row, 2)))
                            continue;

                        var eik = StripIdChars(SafeCell(row, 5));
                        var vat = StripIdChars(SafeCell(row, 6));
                        if (string.IsNullOrEmpty(vat) || vat.Length < 2)
                            vat = eik;

                        var item = new SourceContainer
                        {
                            DocTypeStr       = SafeCell(row, 1),
                            DocID            = SafeCell(row, 2),
                            RawDocDate       = SafeCell(row, 3),
                            CounterpartyName = StripLeadingHash(SafeCell(row, 4)),
                            CounterpartyEIK  = eik,
                            CounterpartyVAT  = vat,
                            RawAmountNet     = SafeCell(row, 9),
                            RawAmountTax     = SafeCell(row, 10),
                            RawAmountTotal   = SafeCell(row, 11),
                            RawPaymentType   = SafeCell(row, 12),
                        };

                        collection.Add(item);
                    }
                }
            }
            catch (IOException)
            {
                MessageBox.Show(
                    "The selected file is currently in use and cannot be accessed.\n\n" +
                    "Please close it and try again.",
                    "File Access Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return new SourceContainerCollection();
            }
            catch (Exception)
            {
                return new SourceContainerCollection();
            }

            return collection;
        }

        private static string SafeCell(System.Data.DataRow row, int index)
        {
            if (index < 0 || index >= row.ItemArray.Length) return null;
            return CellText.Of(row[index]);
        }

        // The source software prefixes every counterparty name with "#"; the
        // raw character carries no meaning and would otherwise leak into
        // CounterpartyName and through to the output file.
        private static string StripLeadingHash(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string trimmed = name.TrimStart();
            if (trimmed.StartsWith("#"))
                trimmed = trimmed.Substring(1).TrimStart();
            return trimmed;
        }

        private static string StripIdChars(string raw)
        {
            if (raw == null) return null;
            return raw.Replace(" ", string.Empty)
                      .Replace("'", string.Empty)
                      .Replace("-", string.Empty)
                      .Replace("_", string.Empty);
        }
    }
}
