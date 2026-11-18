using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ExcelBeikariImport — "Други формати" parser for the Беикъри Кингс .xlsx
    // export.
    //
    // Layout:
    //   Two-row header (row 0 = group labels, row 1 = sub-labels).
    //   Data starts at row index 2. The LAST row is a TOTALS row (its first
    //   cell holds the row count, its amounts use a non-breaking space as the
    //   thousands separator) and must not be imported.
    //   Dates: "7.6.2026 г." — d.M.yyyy plus the Bulgarian "г." suffix.
    //
    // Column map (zero-based index):
    //   0   No                 → DocID  (zero-padded string, kept VERBATIM)
    //   1   Дата               → RawDocDate
    //   2   Контрагент / Име   — trade name, NOT used (see col 3)
    //   3   Фирма              → CounterpartyName   (decided: legal name wins)
    //   4   Ид.ном.            → CounterpartyEIK
    //   5   Ид.ном.ДДС         → CounterpartyVAT    (sometimes a bare EIK)
    //   6   Всичко сума        — skip (gross-before-split, unused)
    //   7   Необлаг. сума      — skip (0 on every sample row)
    //   8   Облагаема сума     → RawAmountNet
    //   9   ДДС                → RawAmountTax
    //   10  Тотал              → RawAmountTotal
    //   11  Към фактура №      — credit-note linkage, empty in the sample
    //   12  Към фактура Дата   — credit-note linkage, empty in the sample
    //
    // Forced values:
    //   The file carries neither a payment-type nor a document-type column, so
    //   both come from ForcedImportValuesForm.
    //
    // Note DocID is a zero-padded string ("0000000123"). It is deliberately NOT
    // run through NormalizeNumericId — stripping the padding would change the
    // document number the client sees in Счетоводство+.
    public class ExcelBeikariImport : IImportStrategy
    {
        private const int FirstDataRowIndex = 2;

        private readonly string _forcedDocTypeStr;
        private readonly string _forcedPaymentType;

        public ExcelBeikariImport(string forcedDocTypeStr, string forcedPaymentType)
        {
            _forcedDocTypeStr = forcedDocTypeStr;
            _forcedPaymentType = forcedPaymentType;
        }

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

                        string docId = OthersImportCommon.SafeCell(row, 0)?.Trim();
                        string rawDate = OthersImportCommon.SafeCell(row, 1);

                        // Explicit totals-row filter. RemoveInvalidRows would
                        // incidentally drop it too (no parseable date), but
                        // relying on that would silently couple this parser to
                        // an unrelated validation rule — filter it here.
                        if (string.IsNullOrWhiteSpace(docId)) continue;
                        if (CoreParser.SecureDate(rawDate) == null) continue;

                        string eik = OthersImportCommon.NormalizeNumericId(row, 4);

                        var item = new SourceContainer
                        {
                            DocID            = docId,
                            RawDocDate       = rawDate,
                            CounterpartyName = OthersImportCommon.ResolveCounterpartyName(
                                                   OthersImportCommon.SafeCell(row, 3), eik),
                            CounterpartyEIK  = eik,
                            CounterpartyVAT  = OthersImportCommon.NormalizeNumericId(row, 5),
                            RawAmountNet     = OthersImportCommon.SafeCell(row, 8),
                            RawAmountTax     = OthersImportCommon.SafeCell(row, 9),
                            RawAmountTotal   = OthersImportCommon.SafeCell(row, 10),

                            DocTypeStr       = _forcedDocTypeStr,
                            RawPaymentType   = _forcedPaymentType,

                            PaymentCurrency  = "EUR",
                            DocumentCurrency = "EUR",
                            ExchangeRate     = 1,
                        };

                        collection.Add(item);
                    }
                }
            }
            catch (IOException)
            {
                MessageBox.Show(
                    "Файлът е отворен в друга програма и не може да бъде прочетен.\n\n" +
                    "Затворете го и опитайте отново.",
                    "Грешка при достъп до файла",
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
    }
}
