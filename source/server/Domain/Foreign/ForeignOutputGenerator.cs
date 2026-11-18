using System;
using System.Collections.Generic;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Foreign
{
    // What one Generate produces: two BMScety V3.0 files and the archive entry
    // that will later be printed as PDF протоколи.
    public class ForeignGenerateResult
    {
        // Empty string = this half was not produced (the client switched it off,
        // or there was nothing to write). Never null.
        public string PurchaseContent { get; set; } = "";
        public string ProtocolContent { get; set; } = "";

        // Fully populated, but NOT yet saved — the caller writes the files
        // first, stamps the paths onto it and only then persists, so an archive
        // entry never claims a file that failed to be written.
        public ForeignExportBatch Batch { get; set; }

        public bool HasPurchases { get { return PurchaseContent.Length > 0; } }
        public bool HasProtocols { get { return ProtocolContent.Length > 0; } }
    }

    // Entry point for the merged export.
    //
    // ===== It writes nothing itself =====
    // Both halves go through the writer that already owns their byte layout:
    //
    //   покупки  → PurchaseOutputGenerator → PurchaseFileEmitter
    //   протоколи → ProtocolFileEmitter
    //
    // and both are handed the projections of the very rows the grid is editing
    // (see ForeignRowCollection), so there is no copy step and no second source
    // of truth. That is deliberate and load-bearing: each layout has exactly one
    // writer across the whole application, and this module must not become a
    // second one. Everything below is orchestration and the archive snapshot.
    //
    // The caller writes both strings as ANSI Windows-1251 — the files are NOT
    // UTF-8, BMScety needs CP1251 for Cyrillic.
    public static class ForeignOutputGenerator
    {
        public static ForeignGenerateResult Generate(ForeignClient client, ForeignRowCollection data)
        {
            var result = new ForeignGenerateResult();
            if (client == null || data == null) return result;

            // The BULSTAT header line of each file is read off the nested
            // client, so the identity has to be current before either writer
            // runs.
            client.SyncIdentity();

            var prefs = client.Preferences ?? new ForeignPreferences();

            if (prefs.EmitPurchases)
                result.PurchaseContent = PurchaseOutputGenerator.Generate(
                    data.PurchaseProjection, client.Purchases);

            if (prefs.EmitProtocols)
                result.ProtocolContent = ProtocolFileEmitter.Generate(
                    client.Protocols, data.ProtocolProjection);

            result.Batch = BuildBatch(client, data);
            return result;
        }

        // ===== the archive snapshot =====
        //
        // Built from the SAME rows the two writers just consumed, in the same
        // order, so a row in the archive can be found in either .txt by its Seq.
        //
        // ⚠ One caveat on the purchases Seq: PurchaseDocumentBuilder folds rows
        // that share a (№ документ + ЕИК) key, so if two rows collide the file
        // has one document where the archive has two entries and the numbering
        // drifts from that point on. That collision is a data error the form
        // warns about before Generate (ForeignRowCollection.DuplicateKeyCount);
        // recording both rows here is the right behaviour for an audit trail —
        // it is precisely what shows the two invoices that got merged.
        private static ForeignExportBatch BuildBatch(ForeignClient client, ForeignRowCollection data)
        {
            var batch = new ForeignExportBatch
            {
                ClientId      = client.Id,
                ClientName    = client.Name ?? "",
                ClientBulstat = client.Bulstat ?? "",
                ClientVat     = client.VatNumber ?? "",
                CreatedAt     = DateTime.Now,
            };

            int docSeq = 0;
            int protoSeq = 0;
            DateTime? from = null, to = null;

            foreach (var row in data.Items)
            {
                if (row == null) continue;

                if (row.DocDate != null)
                {
                    var d = row.DocDate.Value.Date;
                    if (from == null || d < from.Value) from = d;
                    if (to == null || d > to.Value) to = d;
                }

                // ===== документът =====
                if (row.MakesPurchase)
                {
                    docSeq++;
                    batch.Documents.Add(BuildDocument(row, docSeq));
                }

                // ===== протоколът =====
                if (row.MakesProtocol)
                {
                    protoSeq++;
                    batch.Protocols.Add(BuildProtocol(row, protoSeq));

                    batch.TotalBase += row.ProtocolBase ?? 0m;
                    batch.TotalTax += row.ProtocolTax ?? 0m;
                }

                if (row.IsBulgarian) batch.BulgarianCount++;
            }

            batch.PeriodFrom = from;
            batch.PeriodTo = to;
            batch.DocumentCount = docSeq;
            batch.ProtocolCount = protoSeq;

            return batch;
        }

        private static ForeignExportDocument BuildDocument(ForeignRow row, int seq)
        {
            return new ForeignExportDocument
            {
                Seq                = seq,
                DocTypeStr         = row.DocTypeStr ?? "",
                DocumentTypeName   = row.DocumentTypeName ?? "",
                DocumentTypeCode   = row.DocumentTypeCode ?? 0,
                DocID              = row.DocID ?? "",
                DocDate            = row.DocDate,
                AccountingDate     = row.AccountingDate,
                TaxPeriod          = row.TaxPeriod ?? "",
                SupplierName       = row.SupplierName ?? "",
                SupplierEik        = row.SupplierEIK ?? "",
                SupplierVat        = row.SupplierVAT ?? "",
                IsBulgarian        = row.IsBulgarian,

                // "" when no протокол was issued — which is exactly the question
                // this list exists to answer.
                ProtocolNo         = row.MakesProtocol ? (row.ProtocolNo ?? "") : "",

                AmountNet          = row.AmountNet,
                AmountTax          = row.AmountTax,
                AmountTotal        = row.AmountTotal,
                Quantity           = row.Quantity,
                TreatmentLabel     = row.TreatmentDisplay ?? "",
                ExpenseAccount     = row.ExpenseAccount ?? "",
                ExpenseSubAccount  = row.ExpenseSubAccount ?? "",
                PayableAccount     = row.PayableAccount ?? "",
                PayableSubAccount  = row.PayableSubAccount ?? "",
                CashAccount        = row.CashAccount ?? "",
                CashSubAccount     = row.CashSubAccount ?? "",
                HasSecondStatement = row.HasSecondStatement,
                MainOperationCode  = row.MainOperationCode ?? "",
                MainOperationName  = row.MainOperationName ?? "",
                CashOperationCode  = row.CashOperationCode ?? "",
                CashOperationName  = row.CashOperationName ?? "",
                FolderId           = row.FolderId,
                Comment            = row.Comment ?? "",
            };
        }

        private static ForeignExportProtocol BuildProtocol(ForeignRow row, int seq)
        {
            return new ForeignExportProtocol
            {
                Seq            = seq,
                ProtocolNo     = row.ProtocolNo ?? "",
                ProtocolDate   = row.ProtocolDate,

                // The emitter falls back to the протокол's own date when there
                // is no separate accounting date; the archive records the same
                // value the file carried rather than a blank.
                AccountingDate = row.ProtocolAccountingDate ?? row.ProtocolDate,
                FolderId       = row.FolderId,

                SupplierName   = row.SupplierName ?? "",
                SupplierVat    = row.SupplierVAT ?? "",
                SupplierEik    = row.SupplierEIK ?? "",

                DocumentNo       = row.DocID ?? "",
                DocumentDate     = row.DocDate,
                DocumentTypeName = row.DocumentTypeName ?? "",

                // Сумите както файлът ги е дал — a printed протокол normally
                // shows these beside its own figures, and they cannot be
                // re-derived from base/tax once the ставка is applied.
                SourceNet   = row.AmountNet,
                SourceTax   = row.AmountTax,
                SourceTotal = row.AmountTotal,

                VatRate    = row.VatRate,
                AmountBase = row.ProtocolBase ?? 0m,
                AmountTax  = row.ProtocolTax ?? 0m,

                Marker      = row.Marker ?? "",
                GroundLabel = row.GroundDisplay ?? "",
                GroundBasis = row.GroundBasis ?? "",
                ProdColumns = row.ProdColumnsDisplay ?? "",
                CreditRight = row.CreditRightDisplay ?? "",

                OperationCode          = row.OperationCode ?? "",
                OperationNameSales     = row.OperationNameSales ?? "",
                OperationNamePurchases = row.OperationNamePurchases ?? "",
                Comment                = row.ProtocolComment ?? "",
            };
        }

        // ===== suggested file names =====
        //
        // Both files land in ONE folder the user picks, so the names have to
        // distinguish them at a glance AND sort together per client and period.
        // Shape: „Покупки_КЛИЕНТ_2026-09.txt" / „Протоколи_КЛИЕНТ_2026-09.txt".
        //
        // The period comes from the batch's own documents, not from today —
        // exporting September's file in October must not name it October.
        public static string SuggestPurchaseFileName(ForeignClient client, ForeignExportBatch batch)
        {
            return "Разходи_" + Safe(client) + PeriodSuffix(batch) + ".txt";
        }

        public static string SuggestProtocolFileName(ForeignClient client, ForeignExportBatch batch)
        {
            return "Протоколи_" + Safe(client) + PeriodSuffix(batch) + ".txt";
        }

        private static string Safe(ForeignClient client)
        {
            string name = client != null && !string.IsNullOrWhiteSpace(client.Name)
                ? client.Name
                : "клиент";

            foreach (char c in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');

            return name.Trim();
        }

        private static string PeriodSuffix(ForeignExportBatch batch)
        {
            if (batch == null || batch.PeriodTo == null) return "";
            return "_" + batch.PeriodTo.Value.ToString("yyyy-MM");
        }
    }
}
