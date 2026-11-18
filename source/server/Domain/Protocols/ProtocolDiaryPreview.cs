using System;
using System.Collections.Generic;
using System.Globalization;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Protocols
{
    // ===== The two ledger previews of a protocol batch =====
    //
    // A протокол за самоначисляване is the only document that shows up in BOTH
    // ППЗДДС ledgers, so this module needs two views where the other two need
    // one. The point of showing them side by side is the thing that is hardest
    // to see from the .txt: with full данъчен кредит the two cancel, and the
    // effect on the справка-декларация is zero. A batch where they do NOT
    // cancel is either a partial/no-credit case (fine, and visible) or a
    // mistake (also visible).
    //
    // Neither builder computes an amount. Both ask ProtocolFileEmitter for the
    // very strings it would write, so a preview that disagrees with the
    // generated file is impossible by construction — the same invariant
    // DiaryPreview.cs and PurchaseDiaryPreview.cs hold.
    //
    // The sales-side builder returns the SALES module's own DiaryPreview model,
    // which lets the protocols lane reuse DiaryPreviewForm verbatim: the user
    // gets the identical Приложение № 10 window they already know, with the
    // identical к.9 / к.10 controls.
    public static class ProtocolSalesDiaryPreviewBuilder
    {
        public static DiaryPreview Build(ProtocolRowCollection data, ProtocolClient client)
        {
            var preview = new DiaryPreview();

            if (client != null)
            {
                string digits = CoreParser.ExtractDigits(client.Bulstat);
                preview.VatNumber = string.IsNullOrEmpty(digits) ? "" : "BG" + digits;
                preview.CompanyName = client.Name ?? "";
            }
            if (data == null) return preview;

            // V2.0 has no field for the чл.163а marker, so a V2 export drops
            // it. The preview must drop it too — a preview that shows a marker
            // the file will not contain is exactly the disagreement these
            // builders exist to prevent. Generate warns separately.
            bool carries8a = (client?.Preferences ?? new ProtocolPreferences())
                             .OutputVersion == ProtocolPreferences.OutputVersionV3;

            string docTypeCode = ProtocolFileEmitter.PreviewDocTypeCode(client);

            // Mirrors Generate exactly: undated rows are skipped BEFORE the
            // counter moves, so к.1 lines up with the numbers in the file.
            int seq = 0;
            DateTime? earliest = null;

            foreach (var row in data.Items)
            {
                if (!ProtocolFileEmitter.PreviewIsEmitted(row, client)) continue;
                seq++;

                if (row.ProtocolDate != null && (earliest == null || row.ProtocolDate < earliest))
                    earliest = row.ProtocolDate;

                var slots = ProtocolFileEmitter.PreviewProdSlots(row);

                var pr = new DiaryPreviewRow
                {
                    Seq = seq,
                    DocTypeCode = docTypeCode,
                    DocNumber = row.ProtocolNo ?? "",
                    DocDate = row.ProtocolDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),

                    // к.6 / к.7 carry the FOREIGN SUPPLIER, not the client's own
                    // firm — the single most common way to get this document
                    // wrong, and the reason the preview exists.
                    CounterpartyId = row.SupplierVat ?? "",
                    CounterpartyName = row.SupplierName ?? "",

                    GoodsKind = row.OperationNameSales ?? "",
                    Marker8a = carries8a
                        ? slots[8 - OutputGenerator.PreviewFirstProdColumn]
                        : "",
                };

                for (int col = 9; col <= OutputGenerator.PreviewLastProdColumn; col++)
                {
                    string slot = slots[col - OutputGenerator.PreviewFirstProdColumn];
                    pr.Amounts[col] = OutputGenerator.PreviewParseAmount(slot);
                }

                preview.Rows.Add(pr);
            }

            // Данъчен период (ГГГГММ). For protocols the СЧЕТОВОДНАТА date is
            // the period the batch is declared in — unlike the sales lane, where
            // the two coincide and the earliest doc date is the only candidate.
            // Fall back to the earliest protocol date when no accounting date
            // has been set yet.
            DateTime? period = FirstAccountingDate(data) ?? earliest;
            if (period != null)
                preview.TaxPeriod = period.Value.ToString("yyyyMM", CultureInfo.InvariantCulture);

            return preview;
        }

        internal static DateTime? FirstAccountingDate(ProtocolRowCollection data)
        {
            if (data == null) return null;
            foreach (var row in data.Items)
                if (row.AccountingDate != null) return row.AccountingDate;
            return null;
        }
    }

    // Приложение № 11 (покупки) for the same batch. Returns the PURCHASES
    // module's own PurchaseDiaryPreview model, so the column list, the
    // к.9..к.15 layout and the value control are the ones that lane already
    // defines — only the source of the rows differs.
    public static class ProtocolPurchaseDiaryPreviewBuilder
    {
        public static PurchaseDiaryPreview Build(ProtocolRowCollection data, ProtocolClient client)
        {
            var preview = new PurchaseDiaryPreview();

            if (client != null)
            {
                string digits = CoreParser.ExtractDigits(client.Bulstat);
                preview.VatNumber = string.IsNullOrEmpty(digits) ? "" : "BG" + digits;
                preview.CompanyName = client.Name ?? "";
            }
            if (data == null) return preview;

            // See the sales builder above — V2.0 cannot carry the чл.163а
            // marker, so neither can a preview of a V2 export.
            bool carries8a = (client?.Preferences ?? new ProtocolPreferences())
                             .OutputVersion == ProtocolPreferences.OutputVersionV3;

            string docTypeCode = ProtocolFileEmitter.PreviewDocTypeCode(client);

            int seq = 0;
            DateTime? earliest = null;

            foreach (var row in data.Items)
            {
                if (!ProtocolFileEmitter.PreviewIsEmitted(row, client)) continue;
                seq++;

                if (row.ProtocolDate != null && (earliest == null || row.ProtocolDate < earliest))
                    earliest = row.ProtocolDate;

                // Built for EVERY protocol, including one whose ground emits no
                // POK row at all („лични нужди"). Such a row is shown struck
                // through rather than hidden, so the ledger's row count matches
                // the document count and nothing looks silently lost — the same
                // choice PurchaseDiaryPreviewBuilder makes for an out-of-diary
                // purchase.
                bool inDiary = ProtocolFileEmitter.PreviewEmitsPok(row);
                var pok = ProtocolFileEmitter.PreviewPok(row, seq);

                var pr = new PurchaseDiaryPreviewRow
                {
                    InDiary = inDiary,
                    Exclusion = inDiary
                        ? PurchaseDiaryExclusion.None
                        : PurchaseDiaryExclusion.Treatment,
                    Seq = seq,
                    DocTypeCode = docTypeCode,
                    DocNumber = row.ProtocolNo ?? "",
                    DocDate = row.ProtocolDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                    CounterpartyId = row.SupplierVat ?? "",
                    CounterpartyName = row.SupplierName ?? "",
                    GoodsKind = Field(pok, PurchaseFileEmitter.PokVidStock),
                    Marker8a = carries8a ? Field(pok, PurchaseFileEmitter.PokK8a) : "",

                    // The „стойност" control compares what the row declares in
                    // the ledger against the document's own total. For a
                    // protocol that total is основа + данък — there is no Row-2
                    // gross to compare with, because Row 2 carries only the tax.
                    DocumentGross = inDiary ? (row.AmountGross ?? 0m) : 0m,
                };

                if (inDiary)
                {
                    foreach (var spec in PurchaseDiaryColumns.All)
                    {
                        if (!spec.IsAmount) continue;
                        int col = int.Parse(spec.Number, CultureInfo.InvariantCulture);
                        pr.Amounts[col] = PurchaseFileEmitter.PreviewParseAmount(
                            Field(pok, spec.SlotIndex));
                    }
                }

                preview.Rows.Add(pr);
            }

            DateTime? period = ProtocolSalesDiaryPreviewBuilder.FirstAccountingDate(data) ?? earliest;
            if (period != null)
                preview.TaxPeriod = period.Value.ToString("yyyyMM", CultureInfo.InvariantCulture);

            return preview;
        }

        private static string Field(string[] pok, int index)
        {
            return (pok != null && index >= 0 && index < pok.Length) ? pok[index] : "";
        }
    }
}
