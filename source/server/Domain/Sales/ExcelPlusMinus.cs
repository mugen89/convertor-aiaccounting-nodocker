using ExcelDataReader;
using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ExcelPlusMinus — sign-driven importer for sources that ship neither a
    // VAT column nor an explicit document-type column.
    //
    // Layout:
    //   Header on Excel row 7 (zero-based index 6); data starts at row 8.
    //   Dates: dd.MM.yyyy
    //
    // Column map (Excel letter / zero-based index):
    //   A (0)  — skip (record date, misleading vs. the document date)
    //   B (1)  RawDocDate
    //   C (2)  RawPaymentType  (not a real payment-type column, but the only
    //                           string we can use as the patching key so the
    //                           PaymentTypeTranslator has something to match)
    //   D (3)  DocID
    //   E (4)  CounterpartyName
    //   F (5)  CounterpartyEIK   (also used as CounterpartyVAT — see warning)
    //   G (6)  Comment
    //   H (7)  RawAmountTotal
    //   I (8)  RawAmountTax
    //
    // Improvisations:
    //   * No VAT column. We fall back to EIK (same as ExcelMicroInvestImport_01)
    //     and warn the user after import; Form1.gridMain_CellFormatting tints
    //     CounterpartyVAT pale-amber while this source is active.
    //   * No AmountNet column. Computed as Total - Tax and written back to
    //     RawAmountNet as an invariant-culture string so SourceContainer's
    //     parsed AmountNet getter picks it up uniformly.
    //   * No DocType column. Inferred from the sign of RawAmountTotal:
    //     total < 0  → "Кредитно известие"
    //     total >= 0 → "Фактура"
    public class ExcelPlusMinus : IImportStrategy
    {
        private const int HeaderRowIndex = 6;   // Excel row 7 (zero-based)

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
                        if (row.ItemArray.Length < 9) continue;

                        string rawTotal = SafeCell(row, 7);
                        string rawTax   = SafeCell(row, 8);

                        // Sign of total drives DocType. Blank/unparseable totals
                        // are treated as Invoice (0 ≥ 0).
                        decimal total = CoreParser.SecureDecimal(rawTotal);
                        decimal tax   = CoreParser.SecureDecimal(rawTax);
                        string docTypeStr = total < 0 ? "Кредитно известие" : "Фактура";

                        // Net is not provided. Compute from Total - Tax and write
                        // back as an invariant-culture string so RawAmountNet
                        // round-trips through CoreParser.SecureDecimal cleanly.
                        string rawNet = (total - tax).ToString(CultureInfo.InvariantCulture);

                        string eik = SafeCell(row, 5);

                        var item = new SourceContainer
                        {
                            RawDocDate       = SafeCell(row, 1),
                            RawPaymentType   = SafeCell(row, 2),
                            DocID            = SafeCell(row, 3),
                            CounterpartyName = SafeCell(row, 4),
                            CounterpartyEIK  = eik,
                            CounterpartyVAT  = eik,
                            Comment          = SafeCell(row, 6),
                            RawAmountTotal   = rawTotal,
                            RawAmountTax     = rawTax,
                            RawAmountNet     = rawNet,
                            DocTypeStr       = docTypeStr,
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

            // Same VAT-from-EIK warning as ExcelMicroInvestImport_01 — the raw
            // file has no VAT column and Счетоводство+ keys partners on VAT.
            if (collection.Count > 0)
            {
                MessageBox.Show(
                    "Внимание: в суровия файл липсва ДДС номер.\n\n" +
                    "За ДДС номер е приет ЕИК.\n\n" +
                    "Моля уверете се че данните са коректни преди да продължите. " +
                    "Счетоводство+ очаква ДДС номер за да разпознае партида.",
                    "Внимание",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            return collection;
        }

        private static string SafeCell(DataRow row, int index)
        {
            if (index < 0 || index >= row.ItemArray.Length) return null;
            return CellText.Of(row[index]);
        }
    }
}
