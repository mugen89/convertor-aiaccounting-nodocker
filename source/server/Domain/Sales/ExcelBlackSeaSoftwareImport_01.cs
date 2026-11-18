using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // BlackSeaSoftware (.xls / .xlsx) — "Частен случай (неизвестен софтуер)".
    // Header is row 1; data starts at row 2. Dates arrive as dd.MM.yyyy.
    //
    // Column map:
    //   1  (A)  MiscRelatedDocument
    //   2  (B)  RawDocDate
    //   3  (C)  DocID
    //   4  (D)  DocTypeStr           (Фактура / Кредитно известие / Дебитно известие)
    //   5  (E)  — skip
    //   6  (F)  RawAmountNet
    //   7  (G)  RawAmountTax
    //   8  (H)  RawAmountTotal
    //   9  (I)  RawPaymentType
    //   10 (J)  IssuerMain
    //   11 (K)  IssuerSub
    //   12 (L)  CounterpartyName
    //   13 (M)  — skip
    //   14 (N)  CounterpartyEIK
    //   15 (O)  CounterpartyVAT — falls back to CounterpartyEIK when blank or len < 2
    //   16 (P)  — skip
    //   17 (Q)  Subject_Location
    //   18 (R)  — skip
    //   19 (S)  — skip
    public class ExcelBlackSeaSoftwareImport_01 : IImportStrategy
    {
        private const int HeaderRowIndex = 0;   // Excel row 1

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

                        if (row.ItemArray.Length < 15) continue;

                        var eik = StripIdChars(SafeCell(row, 13));
                        var vat = StripIdChars(SafeCell(row, 14));
                        if (string.IsNullOrEmpty(vat) || vat.Length < 2)
                            vat = eik;

                        var item = new SourceContainer
                        {
                            MiscRelatedDocument = SafeCell(row, 0),
                            RawDocDate          = SafeCell(row, 1),
                            DocID               = SafeCell(row, 2),
                            DocTypeStr          = SafeCell(row, 3),
                            RawAmountNet        = SafeCell(row, 5),
                            RawAmountTax        = SafeCell(row, 6),
                            RawAmountTotal      = SafeCell(row, 7),
                            RawPaymentType      = SafeCell(row, 8),
                            IssuerMain          = SafeCell(row, 9),
                            IssuerSub           = SafeCell(row, 10),
                            CounterpartyName    = SafeCell(row, 11),
                            CounterpartyEIK     = eik,
                            CounterpartyVAT     = vat,
                            Subject_Location    = SafeCell(row, 16),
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
