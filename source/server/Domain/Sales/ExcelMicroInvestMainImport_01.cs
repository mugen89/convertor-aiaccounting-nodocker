using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Микроинвест (.xls) — header on row 6, data from row 7.
    // (Historically mislabeled "Facturirane" — renamed to match the actual source.)
    // Column map:
    //   A  DocTypeStr
    //   B  DocID        (numeric → pad to 10 with leading zeros; non-numeric → leave as-is)
    //   C  RawDocDate
    //   D  (was RawAccountingDate — no longer read; AccountingDate mirrors DocDate)
    //   E  CounterpartyName
    //   F  CounterpartyEIK (strip spaces, apostrophes, underscores)
    //   G  CounterpartyVAT (strip spaces, apostrophes, underscores)
    //   H  RawPaymentType
    //   I  RawAmountNet
    //   J  RawAmountTax
    //   K  RawAmountTotal
    //   L  DocumentCurrency
    //   M  MiscRelatedDocument
    public class ExcelMicroInvestMainImport_01 : IImportStrategy
    {
        private const int HeaderRowIndex = 5;   // Excel row 6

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

                        // Skip entirely-blank rows (common at the bottom of the sheet).
                        if (string.IsNullOrWhiteSpace(CellText.Of(row[0])) &&
                            string.IsNullOrWhiteSpace(CellText.Of(row[1])))
                            continue;

                        var item = new SourceContainer
                        {
                            DocTypeStr          = CellText.Of(row[0]),
                            DocID               = NormalizeDocId(row[1]),
                            RawDocDate          = CellText.Of(row[2]),
                            CounterpartyName    = CellText.Of(row[4]),
                            CounterpartyEIK     = StripIdChars(row[5]),
                            CounterpartyVAT     = StripIdChars(row[6]),
                            RawPaymentType      = CellText.Of(row[7]),
                            RawAmountNet        = CellText.Of(row[8]),
                            RawAmountTax        = CellText.Of(row[9]),
                            RawAmountTotal      = CellText.Of(row[10]),
                            DocumentCurrency    = CellText.Of(row[11]),
                            MiscRelatedDocument = CellText.Of(row[12]),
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

        // Excel cells may arrive as double, int, or string. Convert numerics to a
        // plain integer string (no decimals), then left-pad to 10 when the value
        // parses as an integer and is shorter than 10 chars. Non-numeric values
        // are returned unchanged.
        private static string NormalizeDocId(object raw)
        {
            if (raw == null) return null;

            string s;
            if (raw is double d && d == Math.Truncate(d))
                s = ((long)d).ToString();
            else
                s = CellText.Of(raw);

            if (string.IsNullOrEmpty(s)) return s;

            if (long.TryParse(s, out _) && s.Length < 10)
                return s.PadLeft(10, '0');

            return s;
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
