using ExcelDataReader;
using System;
using System.Data;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Microinvest "Справка Издадени документи" (.xls) importer.
    // Excel layout (1-based):
    //   Row 1 — file title "Справка издадени документи"
    //   Row 2 — period range "от … до …"
    //   Row 3 — column header (№, Тип документ, Дата, …, Партньор, Булстат, …)
    //   Row 4+ — invoice data
    //
    // Column map (zero-based):
    //   0 (A)  DocID
    //   1 (B)  DocTypeStr
    //   2 (C)  RawDocDate (DateTime cell — ToString reflects current culture)
    //   3-4    skipped (Дни на падеж / Дата на падеж)
    //   5 (F)  CounterpartyName
    //   6 (G)  CounterpartyEIK (also where "Общо:" lands on subtotal rows)
    //   7 (H)  RawAmountNet
    //   8 (I)  RawAmountTax
    //   9 (J)  RawAmountTotal
    //   10(K)  RawPaymentType
    //   11(L)  user / operator — ignored
    public class ExcelMicroInvestImport_01 : IImportStrategy
    {
        public SourceContainerCollection Import(string filePath)
        {
            var collection = new SourceContainerCollection();

            int totalRowsInFile = 0;
            int headerBlockSkipped = 0;
            int obstoSkipped = 0;

            try
            {
                using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var result = reader.AsDataSet();
                    var table = result.Tables[0];
                    totalRowsInFile = table.Rows.Count;

                    // Header is at INDEX 2 (Excel row 3). Data starts at
                    // INDEX 3 (Excel row 4). Earlier versions used
                    // headerRow=3, which silently dropped the first invoice
                    // because the loop started at index 4.
                    const int headerRow = 2;
                    headerBlockSkipped = headerRow + 1;   // rows 0..headerRow inclusive

                    for (int i = headerRow + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        if (CellText.Of(row[6])?.Contains("Общо") == true)
                        {
                            obstoSkipped++;
                            continue;
                        }

                        var eik = CellText.Of(row[6]);

                        var item = new SourceContainer
                        {
                            DocID = CellText.Of(row[0]),
                            DocTypeStr = CellText.Of(row[1]),
                            RawDocDate = CellText.Of(row[2]),

                            CounterpartyName = CellText.Of(row[5]),
                            CounterpartyEIK = eik,
                            // The raw Microinvest "Справка Издадени документи"
                            // export has no VAT column. Счетоводство+ uses VAT
                            // to identify the counterparty (партида), so we
                            // fall back to EIK and warn the user after import
                            // (see the MessageBox below). The VAT column also
                            // gets a caution tint in Form1.gridMain_CellFormatting
                            // while this import source is active.
                            CounterpartyVAT = eik,

                            RawAmountNet = CellText.Of(row[7]),
                            RawAmountTax = CellText.Of(row[8]),
                            RawAmountTotal = CellText.Of(row[9]),

                            RawPaymentType = CellText.Of(row[10]),

                            PaymentCurrency = "EUR",
                            DocumentCurrency = "EUR",
                            ExchangeRate = 1,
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
                    MessageBoxIcon.Warning
                );

                return new SourceContainerCollection();
            }
            catch (Exception)
            {
                // Unexpected failure
                return new SourceContainerCollection();
            }

            // Mirror SourceContainerCollection.RemoveInvalidRows so the
            // diagnostic dialog shows the same final count the downstream
            // sweep will produce. Counts only — we do NOT remove here;
            // Form1.RunExcelImport calls RemoveInvalidRows itself right
            // after this method returns.
            int wouldBeDropped = 0;
            foreach (var item in collection.Items)
            {
                if (string.IsNullOrWhiteSpace(item.DocID) ||
                    string.IsNullOrWhiteSpace(item.CounterpartyEIK) ||
                    item.DocDate == null)
                {
                    wouldBeDropped++;
                }
            }
            int finalCount = collection.Count - wouldBeDropped;

            // Skip the dialog when the import produced nothing usable —
            // shows the diagnostic only when there's something to report.
            if (totalRowsInFile > 0)
            {
                var msg = new StringBuilder();
                msg.AppendLine($"Импорт от {totalRowsInFile} реда в файла:");
                msg.AppendLine();
                msg.AppendLine($"• Заглавни редове (пропуснати): {headerBlockSkipped}");
                msg.AppendLine($"• Обобщаващи „Общо\" редове: {obstoSkipped}");
                msg.AppendLine($"• Невалидни редове (празно ДокID / ЕИК / дата): {wouldBeDropped}");
                msg.AppendLine($"• Импортирани в таблицата: {finalCount}");

                if (collection.Count > 0)
                {
                    msg.AppendLine();
                    msg.AppendLine("Внимание: в суровия файл липсва ДДС номер.");
                    msg.AppendLine("За ДДС номер е приет ЕИК.");
                    msg.AppendLine();
                    msg.AppendLine("Моля уверете се че данните са коректни преди да продължите.");
                    msg.AppendLine("Счетоводство+ очаква ДДС номер за да разпознае партида.");
                }

                MessageBox.Show(
                    msg.ToString(),
                    "Резултат от импорт",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            return collection;
        }
    }
}
