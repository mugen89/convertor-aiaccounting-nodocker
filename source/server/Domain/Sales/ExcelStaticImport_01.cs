using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Static template "Базов Файл" (.xls/.xlsx) — header on row 1, data from row 2.
    // This is the canonical layout the user populates by hand from the Шаблон.
    // Dates are expected as dd.MM.yyyy; CoreParser.SecureDate also handles
    // dd/MM/yyyy, dd.MM.yy, Excel serials, and bg-BG month names
    // (dd.MMM.yyyy / dd.MMMM.yyyy) as last-ditch fallbacks.
    //
    // Column map:
    //   1  (A)  DocTypeStr
    //   2  (B)  DocID
    //   3  (C)  RawDocDate
    //   4  (D)  CounterpartyName
    //   5  (E)  Country
    //   6  (F)  CounterpartyEIK
    //   7  (G)  CounterpartyVAT — falls back to CounterpartyEIK when blank
    //   8  (H)  RawAmountNet
    //   9  (I)  RawAmountTax
    //   10 (J)  RawAmountTotal
    //   11 (K)  DocumentCurrency — defaults to "EUR" when blank
    //   12 (L)  (was RawAccountingDate — no longer read; AccountingDate
    //            mirrors DocDate)
    //   13 (M)  Product
    //   14 (N)  RawPaymentType
    //   15 (O)  IBAN
    //   16 (P)  Comment
    public class ExcelStaticImport_01 : IImportStrategy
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

                        // Skip blank rows — use DocID + CounterpartyName as the signal
                        // since users may leave DocTypeStr empty mid-fill.
                        if (string.IsNullOrWhiteSpace(CellText.Of(row[1])) &&
                            string.IsNullOrWhiteSpace(CellText.Of(row[3])))
                            continue;

                        var eik = StripIdChars(row[5]);
                        var vat = StripIdChars(row[6]);
                        if (string.IsNullOrWhiteSpace(vat))
                            vat = eik;

                        var currency = CellText.Of(row[10]);
                        if (string.IsNullOrWhiteSpace(currency))
                            currency = "EUR";

                        var item = new SourceContainer
                        {
                            DocTypeStr        = CellText.Of(row[0]),
                            DocID             = CellText.Of(row[1]),
                            RawDocDate        = CellText.Of(row[2]),
                            CounterpartyName  = CellText.Of(row[3]),
                            Country           = CellText.Of(row[4]),
                            CounterpartyEIK   = eik,
                            CounterpartyVAT   = vat,
                            RawAmountNet      = CellText.Of(row[7]),
                            RawAmountTax      = CellText.Of(row[8]),
                            RawAmountTotal    = CellText.Of(row[9]),
                            DocumentCurrency  = currency,
                            Product           = CellText.Of(row[12]),
                            RawPaymentType    = CellText.Of(row[13]),
                            IBAN              = CellText.Of(row[14]),
                            Comment           = CellText.Of(row[15]),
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
