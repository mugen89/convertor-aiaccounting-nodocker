using ExcelDataReader;
using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Фактуриране.BG (.xls) — header on row 1, data from row 2.
    // All dates in this layout arrive as dd.MM.yyyy.
    //
    // Column map:
    //   1  (A)  DocTypeStr
    //   2  (B)  DocID
    //   3  (C)  RawDocDate
    //   4  (D)  CounterpartyName
    //   5  (E)  Country
    //   6  (F)  CounterpartyEIK
    //   7  (G)  CounterpartyVAT — falls back to CounterpartyEIK when blank or len < 2
    //   8  (H)  AmountNet candidate A   ┐ exactly one of these carries the net;
    //   9  (I)  AmountNet candidate B   ├ value can be negative → ABS
    //   10 (J)  AmountNet candidate C   ┘
    //   11 (K)  RawAmountTax
    //   12 (L)  RawAmountTotal
    //   13 (M)  PaymentCurrency
    //   14 (N)  Product
    //   15 (O)  RawPaymentType
    //   16 (P)  MiscRelatedDocument
    //   17 (Q)  IBAN
    //   18 (R)  Comment
    //   19-21   — irrelevant for now
    public class ExcelFacturiraneImport_02 : IImportStrategy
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

                        if (string.IsNullOrWhiteSpace(CellText.Of(row[0])) &&
                            string.IsNullOrWhiteSpace(CellText.Of(row[1])))
                            continue;

                        var eik = StripIdChars(row[5]);
                        var vat = StripIdChars(row[6]);
                        if (string.IsNullOrEmpty(vat) || vat.Length < 2)
                            vat = eik;

                        var item = new SourceContainer
                        {
                            DocTypeStr          = CellText.Of(row[0]),
                            DocID               = CellText.Of(row[1]),
                            RawDocDate          = CellText.Of(row[2]),
                            CounterpartyName    = CellText.Of(row[3]),
                            Country             = CellText.Of(row[4]),
                            CounterpartyEIK     = eik,
                            CounterpartyVAT     = vat,
                            RawAmountNet        = PickAmountNet(row[7], row[8], row[9]),
                            RawAmountTax        = CellText.Of(row[10]),
                            RawAmountTotal      = CellText.Of(row[11]),
                            PaymentCurrency     = CellText.Of(row[12]),
                            Product             = CellText.Of(row[13]),
                            RawPaymentType      = CellText.Of(row[14]),
                            MiscRelatedDocument = CellText.Of(row[15]),
                            IBAN                = CellText.Of(row[16]),
                            Comment             = CellText.Of(row[17]),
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

        // Three columns (H, I, J) carry the same logical value — exactly one
        // is populated per row in practice. Picks the first cell that parses
        // to a non-zero decimal; if every non-blank cell parses to zero,
        // returns the first non-blank one; if all are blank, returns null.
        // Result is the absolute value as an invariant-culture string.
        private static string PickAmountNet(object cellH, object cellI, object cellJ)
        {
            var raws = new[]
            {
                CellText.Of(cellH),
                CellText.Of(cellI),
                CellText.Of(cellJ),
            };

            string firstNonBlank = null;
            string firstNonZero = null;

            foreach (var s in raws)
            {
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (firstNonBlank == null) firstNonBlank = s;
                if (CoreParser.SecureDecimal(s) != 0m)
                {
                    firstNonZero = s;
                    break;
                }
            }

            string picked = firstNonZero ?? firstNonBlank;
            if (picked == null) return null;

            decimal abs = Math.Abs(CoreParser.SecureDecimal(picked));
            return abs.ToString(CultureInfo.InvariantCulture);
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
