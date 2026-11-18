using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ExcelElimarImport — "Други формати" parser for the Елимар .xlsx export.
    //
    // Layout:
    //   Three junk title rows, header at row index 3, data starts at row 4.
    //   No totals row. Dates dd.MM.yyyy.
    //
    // Column map (zero-based index):
    //   0   Ред                  — source-system line number, NOT a doc id
    //   1   Ф-ра No              → DocID  (numeric cell — normalised)
    //   2   Дата Сметка          → RawDocDate
    //   3   Час                  — real time cell, ignored
    //   4   Стн. б.ДДС           → RawAmountNet
    //   5   ДДС                  → RawAmountTax
    //   6   Стойност             → RawAmountTotal
    //   7   В брой               — payment bucket, see below
    //   8   По сметка            — payment bucket, see below
    //   9   С Карта              — payment bucket, see below
    //   10  Клиент               → CounterpartyName (personal names, not firms)
    //   11  ЕИН                  → CounterpartyEIK + CounterpartyVAT (fallback)
    //   12  Съставил             — operator, ignored
    //   13  ДДС Тип              — 0.09 on every sample row; see [OPEN] Q4
    //   14  Фискализирана        — ignored
    //   15  Основание за пускане — ignored
    //   16  Фирма                — the ISSUER (constant), NOT the counterparty
    //
    // Two things to know about this source:
    //
    // 1. ЕИН "999999999999999" is NOT a data error — it is the placeholder used
    //    for private individuals who are not company representatives. Those rows
    //    are valid and must be imported. (It is non-empty, so RemoveInvalidRows
    //    keeps them.) Because that column is the only identifier available, it
    //    also feeds CounterpartyVAT — hence Елимар is in Form1's amber
    //    "VAT came from EIK" tint list.
    //
    // 2. Columns 7/8/9 are mutually exclusive amount buckets, so payment type IS
    //    derivable per row without asking. That auto-detection is deliberately
    //    held back pending Others_Imports_Session.md [OPEN] Q5 (split-payment
    //    behaviour is unknown — the sample has none). For now the payment type
    //    is forced via ForcedImportValuesForm like the other two parsers.
    public class ExcelElimarImport : IImportStrategy
    {
        private const int FirstDataRowIndex = 4;   // header sits at index 3

        private readonly string _forcedDocTypeStr;
        private readonly string _forcedPaymentType;

        public ExcelElimarImport(string forcedDocTypeStr, string forcedPaymentType)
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

                        string docId = OthersImportCommon.NormalizeNumericId(row, 1);
                        string rawDate = OthersImportCommon.SafeCell(row, 2);

                        if (string.IsNullOrWhiteSpace(docId)) continue;
                        if (CoreParser.SecureDate(rawDate) == null) continue;

                        // Single identifier column serves as both EIK and VAT.
                        string ein = OthersImportCommon.NormalizeNumericId(row, 11);

                        var item = new SourceContainer
                        {
                            DocID            = docId,
                            RawDocDate       = rawDate,
                            RawAmountNet     = OthersImportCommon.SafeCell(row, 4),
                            RawAmountTax     = OthersImportCommon.SafeCell(row, 5),
                            RawAmountTotal   = OthersImportCommon.SafeCell(row, 6),
                            CounterpartyName = OthersImportCommon.ResolveCounterpartyName(
                                                   OthersImportCommon.SafeCell(row, 10), ein),
                            CounterpartyEIK  = ein,
                            CounterpartyVAT  = ein,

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

            // Same VAT-from-EIK warning as ExcelPlusMinus / ExcelMicroInvestImport_01:
            // this file has no real VAT-number column and Счетоводство+ keys
            // partners on VAT.
            if (collection.Count > 0)
            {
                MessageBox.Show(
                    "Внимание: в суровия файл липсва ДДС номер.\n\n" +
                    "За ДДС номер е приет ЕИН (при частни лица това е " +
                    "заместващата стойност 999999999999999).\n\n" +
                    "Моля уверете се че данните са коректни преди да продължите. " +
                    "Счетоводство+ очаква ДДС номер за да разпознае партида.",
                    "Внимание",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            return collection;
        }
    }
}
