using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ExcelNotariusImport — "Други формати" parser for the Нотариус BIFF .xls
    // export.
    //
    // ===== Why this one is different from its three neighbours =====
    //
    // Matra / Беикъри / Елимар all go through ForcedImportValuesForm because
    // their sources ship no usable document-type or payment-type column. This
    // source ships BOTH, in plain Bulgarian, so it is wired to the ordinary
    // RunExcelImport path — the user picks a file and the grid fills. No
    // radio dialog, nothing to answer. It sits on the "Други формати" sub-menu
    // only because it is another low-volume single-client format, not because
    // it shares their handicap.
    //
    // Layout:
    //   Single header row (row 0). Data starts at row index 1 and runs to the
    //   last row — there is NO totals row (verified over the 1131-row sample).
    //   Dates arrive as real Excel date cells, not text.
    //
    // Column map (zero-based index):
    //   0   №                  — running counter, skip (not the document number)
    //   1   Дата               → RawDocDate        (date cell — see NormalizeDate)
    //   2   Номер              → DocID             (numeric cell — normalised)
    //   3   Тип                → DocTypeStr        ("ФАКТУРА" → matches "фактура")
    //   4   Наименование       → CounterpartyName
    //   5   ИН по ДДС          → CounterpartyVAT
    //   6   ИН                 → CounterpartyEIK
    //   7   Начин на плащане   → RawPaymentType    ("В БРОЙ" / "ПО СМЕТКА" /
    //                                               "В БРОЙ (ПОС)")
    //   8   Стойност           → RawAmountTotal
    //   9   ДО                 → RawAmountNet
    //   10  ДДС                → RawAmountTax
    //   11  Валута             — always EUR in the sample; not read, the
    //                            currency fields are set to EUR like every
    //                            other importer
    //
    // ===== The private-individual placeholder sits in column 5, not 6 =====
    //
    // This source writes the placeholder at TWO different lengths: column 5
    // (ИН по ДДС) carries the canonical fifteen nines that
    // OthersImportCommon.PrivatePersonEik matches, while column 6 (ИН) carries
    // a thirteen-nine variant. So the name substitution is keyed on column 5 —
    // passing column 6 would silently match nothing and leave 484 of the
    // sample's 1131 rows as individual personal names.
    //
    // Both columns are still imported verbatim (numeric-normalised). Rewriting
    // one to look like the other would be inventing data; the user can see and
    // edit both in the grid.
    //
    // ===== Notes on the sample =====
    //   * Every row is ФАКТУРА, 20% VAT, EUR, and ДО + ДДС == Стойност exactly.
    //     No negatives, so no credit notes to sign-flip.
    //   * Document numbers are unique and arrive as doubles (100000456.0) —
    //     NormalizeNumericId strips the ".0" that would otherwise reach the
    //     output file and break DocID matching.
    //   * "В БРОЙ (ПОС)" is a THIRD payment string beyond the usual two. If the
    //     client's payment dictionary has no entry for it those rows import
    //     with PaymentMatched = false and tint in the grid — which is the
    //     intended prompt to add it, not a parser bug.
    public class ExcelNotariusImport : IImportStrategy
    {
        private const int FirstDataRowIndex = 1;   // Excel row 2 (zero-based)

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

                        string rawDate = OthersImportCommon.NormalizeDate(row, 1);
                        string docId = OthersImportCommon.NormalizeNumericId(row, 2);

                        // Defensive skip for a trailing blank / summary line.
                        // The sample has none, but every other source in this
                        // family grew one eventually, and RemoveInvalidRows
                        // running later is an unrelated validation rule to lean
                        // on (same reasoning as ExcelBeikariImport).
                        if (string.IsNullOrWhiteSpace(docId)) continue;
                        if (CoreParser.SecureDate(rawDate) == null) continue;

                        // Placeholder lives in the ДДС column here — see header.
                        string vat = OthersImportCommon.NormalizeNumericId(row, 5);

                        var item = new SourceContainer
                        {
                            DocID            = docId,
                            RawDocDate       = rawDate,
                            DocTypeStr       = OthersImportCommon.SafeCell(row, 3),
                            CounterpartyName = OthersImportCommon.ResolveCounterpartyName(
                                                   OthersImportCommon.SafeCell(row, 4), vat),
                            CounterpartyVAT  = vat,
                            CounterpartyEIK  = OthersImportCommon.NormalizeNumericId(row, 6),
                            RawPaymentType   = OthersImportCommon.SafeCell(row, 7),
                            RawAmountTotal   = OthersImportCommon.SafeCell(row, 8),
                            RawAmountNet     = OthersImportCommon.SafeCell(row, 9),
                            RawAmountTax     = OthersImportCommon.SafeCell(row, 10),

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
