using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Microinvest Склад ПРО (ф) (.xls) — header on row 3, data from row 4.
    // All dates arrive as dd.MM.yyyy.
    //
    // Column map:
    //   1  (A)  DocID
    //   2  (B)  — skip
    //   3  (C)  RawDocDate
    //   4  (D)  (was RawAccountingDate — no longer read; AccountingDate
    //            mirrors DocDate)
    //   5  (E)  MiscRelatedDocument
    //   6  (F)  CounterpartyName
    //   7  (G)  CounterpartyEIK
    //   8  (H)  CounterpartyVAT — falls back to CounterpartyEIK when blank
    //   9  (I)  Subject_Location
    //   10 (J)  RawPaymentType
    //   11 (K)  RawAmountNet
    //   12 (L)  RawAmountTax
    //   13 (M)  RawAmountTotal
    //   14-17   — skip
    //   18 (R)  DocTypeStr
    public class ExcelMicroInvestStoragePRO_01 : IImportStrategy
    {
        private const int HeaderRowIndex = 2;   // Excel row 3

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

                    for (int i = HeaderRowIndex + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        // Skip blank rows (using DocID + CounterpartyName as the
                        // signal — col 4 is MiscRelatedDocument and may legitimately
                        // be empty on a real row).
                        if (string.IsNullOrWhiteSpace(CellText.Of(row[0])) &&
                            string.IsNullOrWhiteSpace(CellText.Of(row[5])))
                            continue;

                        var eik = StripIdChars(row[6]);
                        var vat = StripIdChars(row[7]);
                        if (string.IsNullOrWhiteSpace(vat))
                            vat = eik;

                        var item = new SourceContainer
                        {
                            DocID               = CellText.Of(row[0]),
                            RawDocDate          = CellText.Of(row[2]),
                            MiscRelatedDocument = CellText.Of(row[4]),
                            CounterpartyName    = CellText.Of(row[5]),
                            CounterpartyEIK     = eik,
                            CounterpartyVAT     = vat,
                            Subject_Location    = CellText.Of(row[8]),
                            RawPaymentType      = CellText.Of(row[9]),
                            RawAmountNet        = CellText.Of(row[10]),
                            RawAmountTax        = CellText.Of(row[11]),
                            RawAmountTotal      = CellText.Of(row[12]),
                            DocTypeStr          = CellText.Of(row[17]),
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

        private static string StripIdChars(object raw)
        {
            if (raw == null) return null;
            string s = CellText.Of(raw);
            return s.Replace(" ", string.Empty)
                    .Replace("'", string.Empty)
                    .Replace("-", string.Empty)
                    .Replace("_", string.Empty);
        }
    }
}
