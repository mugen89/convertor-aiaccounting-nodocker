using System.Collections.Generic;
using System.Data;
using System.IO;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Parses the purchases OCR export into an AiPurchaseBatch. Many rows per
    // document, grouped by column A, with blank separator rows between documents.
    // Reads strictly by position (AiPurchaseColumns).
    public static class AiPurchaseParser
    {
        public static AiPurchaseBatch Parse(string filePath)
        {
            var batch = new AiPurchaseBatch { SourcePath = filePath };

            using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();
                if (ds.Tables.Count == 0) return batch;
                var table = ds.Tables[0];

                RefuseForeignLayout(table);
                ReadClientHeader(batch, table);

                var byIndex = new Dictionary<string, AiPurchaseDocument>();

                for (int i = AiPurchaseColumns.FirstDataRowIndex; i < table.Rows.Count; i++)
                {
                    var row = table.Rows[i];
                    if (row == null || IsBlankRow(row)) continue;

                    var line = BuildLine(row, i + 1);
                    string key = AiAccParse.Norm(line.GroupIndex)
                                 ?? AiAccParse.Norm(line.DocNumber)
                                 ?? ("row" + (i + 1));

                    AiPurchaseDocument doc;
                    if (!byIndex.TryGetValue(key, out doc))
                    {
                        doc = new AiPurchaseDocument();
                        doc.ApplyHeader(line);
                        byIndex[key] = doc;
                        batch.Documents.Add(doc);
                    }

                    doc.AddLine(line);
                }

                foreach (var doc in batch.Documents)
                    doc.ResolveMainOperation();
            }

            AiPurchaseValidator.Validate(batch);
            return batch;
        }

        private static bool IsBlankRow(DataRow row)
        {
            return AiAccParse.Norm(AiPurchaseLine.Cell(row, AiPurchaseColumns.GroupIndex)) == null
                && AiAccParse.Norm(AiPurchaseLine.Cell(row, AiPurchaseColumns.DocNumber)) == null;
        }

        // The FOREIGN export („Експорт Чуждестранни“) has two more columns, so
        // read by these positions everything from K on lands one or two places
        // off without an error: the VAT № in the debit account, the EUR total in
        // the payable, the payment in the cash account. Only the folder (AP) and
        // the operation name (AL — that file's cash account) come up missing, so
        // the misread looks like a file to fix. Refused by the test the foreign
        // lane accepts it by (web, 2026-12-07: the owner loaded one here).
        private static void RefuseForeignLayout(DataTable table)
        {
            if (!AiForeignPurchaseParser.IsForeignLayout(table)) return;

            throw new InvalidDataException(
                "Файлът е експорт на чуждестранни разходи.\n\n"
                + "В ред 3 има „VAT Номер на Доставчик“ в кол. K и „Обща сума евро“ в кол. AI.\n"
                + "За чуждестранни разходи използвайте „Счетоводство Плюс - Чуждестранни разходи“.");
        }

        private static void ReadClientHeader(AiPurchaseBatch batch, DataTable table)
        {
            if (table.Rows.Count == 0) return;
            var hdr = table.Rows[0];
            batch.ClientName = AiAccParse.Norm(AiPurchaseLine.Cell(hdr, AiPurchaseColumns.GroupIndex)); // A1
            batch.ClientEik = AiAccParse.Norm(AiPurchaseLine.Cell(hdr, AiPurchaseColumns.DocType));      // B1
        }

        private static AiPurchaseLine BuildLine(DataRow row, int sourceRow)
        {
            var line = new AiPurchaseLine
            {
                SourceRow      = sourceRow,
                GroupIndex     = AiPurchaseLine.Cell(row, AiPurchaseColumns.GroupIndex),
                DocCode        = AiPurchaseLine.Cell(row, AiPurchaseColumns.DocCode),
                RawDocDate     = AiPurchaseLine.Cell(row, AiPurchaseColumns.DocDate),
                TaxPeriod      = AiPurchaseLine.Cell(row, AiPurchaseColumns.TaxPeriod),
                SupplierName   = AiPurchaseLine.Cell(row, AiPurchaseColumns.SupplierName),
                SupplierVat    = AiPurchaseLine.Cell(row, AiPurchaseColumns.SupplierVat),
                AcctCode       = AiPurchaseLine.Cell(row, AiPurchaseColumns.AcctCode),
                AcctName       = AiPurchaseLine.Cell(row, AiPurchaseColumns.AcctName),
                AnalyticCode   = AiPurchaseLine.Cell(row, AiPurchaseColumns.AnalyticCode),
                AnalyticName   = AiPurchaseLine.Cell(row, AiPurchaseColumns.AnalyticName),
                Kind           = AiPurchaseLine.Cell(row, AiPurchaseColumns.Kind),
                Article        = AiPurchaseLine.Cell(row, AiPurchaseColumns.Article),
                RawQuantity    = AiPurchaseLine.Cell(row, AiPurchaseColumns.Quantity),
                // Web, 2026-12-15: the currency the line's amounts are in. The
                // engine itself does nothing with it (AiPurchaseDocument.Conversion).
                Currency       = AiPurchaseLine.Cell(row, AiPurchaseColumns.Currency),
                RawSellerBase  = AiPurchaseLine.Cell(row, AiPurchaseColumns.SellerBase),
                RawSellerVat   = AiPurchaseLine.Cell(row, AiPurchaseColumns.SellerVat),
                RawSellerTotal = AiPurchaseLine.Cell(row, AiPurchaseColumns.SellerTotal),
                Treatment      = AiPurchaseLine.Cell(row, AiPurchaseColumns.Treatment),
                RawNoCredit    = AiPurchaseLine.Cell(row, AiPurchaseColumns.NoCredit),
                RawFullNet     = AiPurchaseLine.Cell(row, AiPurchaseColumns.FullCreditNet),
                RawFullVat     = AiPurchaseLine.Cell(row, AiPurchaseColumns.FullCreditVat),
                RawPartNet     = AiPurchaseLine.Cell(row, AiPurchaseColumns.PartialCreditNet),
                RawPartVat     = AiPurchaseLine.Cell(row, AiPurchaseColumns.PartialCreditVat),
                RawNoDiary     = AiPurchaseLine.Cell(row, AiPurchaseColumns.NoDiary),
                Payment        = AiPurchaseLine.Cell(row, AiPurchaseColumns.Payment),
                PayableAccount = AiPurchaseLine.Cell(row, AiPurchaseColumns.PayableAccount),
                CashAccount    = AiPurchaseLine.Cell(row, AiPurchaseColumns.CashAccount),
                OperationCode  = AiPurchaseLine.Cell(row, AiPurchaseColumns.OperationCode),
                OperationName  = AiPurchaseLine.Cell(row, AiPurchaseColumns.OperationName),
                CashOpCode     = AiPurchaseLine.Cell(row, AiPurchaseColumns.CashOpCode),
                CashOpName     = AiPurchaseLine.Cell(row, AiPurchaseColumns.CashOpName),
                Comment        = AiPurchaseLine.Cell(row, AiPurchaseColumns.Comment),
                FolderCode     = AiPurchaseLine.Cell(row, AiPurchaseColumns.FolderCode),
            };
            // D — Greek letters in Latin (web, 2026-12-03), before the grouping.
            line.SetDocNumber(AiPurchaseLine.Cell(row, AiPurchaseColumns.DocNumber));
            return line;
        }
    }
}
