using ExcelDataReader;
using System;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ExcelMatraImport — "Други формати" parser for the Matra BIFF .xls export.
    //
    // Layout:
    //   Two-row merged header; data starts at row index 2 (Excel row 3).
    //   No totals row. Dates dd.MM.yyyy.
    //
    // Column map (zero-based index):
    //   0   № на документа            → DocID     (numeric cell — normalised)
    //   1   Дата на запис              — skip (record date, not the doc date)
    //   2   Дата на документ           → RawDocDate
    //   3   Суми — без ДДС             → RawAmountNet
    //   4   Суми — ДДС                 → RawAmountTax
    //   5   Суми — с ДДС               → RawAmountTotal
    //   6   Тип плащане                — IGNORED, see below
    //   7   Контрагент — Булстат       → CounterpartyEIK  (sometimes float-ish)
    //   8   Контрагент — Ид. Номер     → CounterpartyVAT  (sometimes bare EIK)
    //   9   Контрагент — Име           → CounterpartyName
    //   10  Тип документ               — IGNORED, see below
    //
    // Forced values:
    //   Columns 6 and 10 hold opaque numeric codes (6: 0 / 31; 10: 21 on every
    //   sample row) whose meaning is not documented by the source. The sample
    //   filename says "broi" (в брой) yet column 6 carries two distinct codes,
    //   so trusting it would be a guess. Until the mapping is confirmed
    //   (Others_Imports_Session.md [OPEN] Q1/Q2) both columns are ignored and
    //   the user forces the values via ForcedImportValuesForm.
    //
    // The workbook's second sheet ("Parameters") is a self-describing legend,
    // which means this is a GENERIC export template — other clients using the
    // same exporter may emit different column sets. Do not over-fit.
    public class ExcelMatraImport : IImportStrategy
    {
        private const int FirstDataRowIndex = 2;   // Excel row 3 (zero-based)

        private readonly string _forcedDocTypeStr;
        private readonly string _forcedPaymentType;

        public ExcelMatraImport(string forcedDocTypeStr, string forcedPaymentType)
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
                    // Tables[0] is the "Template" data sheet; "Parameters" is a
                    // legend sheet we never read.
                    var table = result.Tables[0];

                    for (int i = FirstDataRowIndex; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        string docId = OthersImportCommon.NormalizeNumericId(row, 0);
                        if (string.IsNullOrWhiteSpace(docId)) continue;

                        string eik = OthersImportCommon.NormalizeNumericId(row, 7);

                        var item = new SourceContainer
                        {
                            DocID            = docId,
                            RawDocDate       = OthersImportCommon.SafeCell(row, 2),
                            RawAmountNet     = OthersImportCommon.SafeCell(row, 3),
                            RawAmountTax     = OthersImportCommon.SafeCell(row, 4),
                            RawAmountTotal   = OthersImportCommon.SafeCell(row, 5),
                            CounterpartyEIK  = eik,
                            CounterpartyVAT  = OthersImportCommon.NormalizeNumericId(row, 8),
                            CounterpartyName = OthersImportCommon.ResolveCounterpartyName(
                                                   OthersImportCommon.SafeCell(row, 9), eik),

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
