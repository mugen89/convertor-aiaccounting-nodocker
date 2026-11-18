using System;
using System.Globalization;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.AiAccounting.Protocols
{
    // The two ledger previews for the AI протоколи lane — Приложение № 10
    // (продажби) and № 11 (покупки) — shown in the SAME windows the licensed
    // протоколи module uses (DiaryPreviewForm / ProtocolPurchaseLedgerForm), so
    // the user reads one ledger layout whichever lane made the file.
    //
    // Same invariant as Protocols/ProtocolDiaryPreview.cs: no amount is computed
    // here. The cells come from AiProtocolOutput's own Prod slots and POK row,
    // the rows and their order from AiProtocolValidator.OutputOrder, the № from
    // AiProtocolRow.OutputNo — so the preview cannot disagree with the file.
    // Rows that will not be written (excluded / with issues) are not shown.
    internal static class AiProtocolDiaryPreview
    {
        public static DiaryPreview BuildSales(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var preview = new DiaryPreview();
            Header(s, v => preview.VatNumber = v);
            if (batch == null) return preview;

            int seq = 0;
            foreach (var row in AiProtocolValidator.OutputOrder(batch, s))
            {
                seq++;
                var slots = AiProtocolOutput.ProdSlotsOf(row);

                var pr = new DiaryPreviewRow
                {
                    Seq = seq,
                    DocTypeCode = AiProtocolOutput.PreviewDocTypeCode(row, s),
                    DocNumber = row.OutputNo ?? "",
                    DocDate = Date(row.ProtocolDate),
                    // к.6 / к.7 = the FOREIGN supplier, as in Row 1.
                    CounterpartyId = row.Identifier ?? "",
                    CounterpartyName = AiAccParse.Norm(row.Name) ?? "",
                    GoodsKind = row.NameSales ?? "",
                    // The AI lane never writes a чл.163а marker.
                    Marker8a = "",
                };

                for (int col = 9; col <= OutputGenerator.PreviewLastProdColumn; col++)
                    pr.Amounts[col] = OutputGenerator.PreviewParseAmount(
                        slots[col - OutputGenerator.PreviewFirstProdColumn]);

                preview.Rows.Add(pr);
            }

            preview.TaxPeriod = Period(batch, s);
            return preview;
        }

        public static PurchaseDiaryPreview BuildPurchases(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var preview = new PurchaseDiaryPreview();
            Header(s, v => preview.VatNumber = v);
            if (batch == null) return preview;

            int seq = 0;
            foreach (var row in AiProtocolValidator.OutputOrder(batch, s))
            {
                seq++;

                // A протокол with no POK row (L blank) is shown struck through,
                // not hidden — the row count stays the document count, as in the
                // licensed preview.
                bool inDiary = row.Pok.Present;
                var pok = inDiary ? AiProtocolOutput.PreviewPok(seq, row) : null;

                var pr = new PurchaseDiaryPreviewRow
                {
                    InDiary = inDiary,
                    Exclusion = inDiary ? PurchaseDiaryExclusion.None : PurchaseDiaryExclusion.Treatment,
                    Seq = seq,
                    DocTypeCode = AiProtocolOutput.PreviewDocTypeCode(row, s),
                    DocNumber = row.OutputNo ?? "",
                    DocDate = Date(row.ProtocolDate),
                    CounterpartyId = row.Identifier ?? "",
                    CounterpartyName = AiAccParse.Norm(row.Name) ?? "",
                    GoodsKind = Field(pok, PurchaseFileEmitter.PokVidStock),
                    Marker8a = "",

                    // The „стойност" control: what дневник покупки declares
                    // (к.9–13) against what дневник продажби charged (основа +
                    // данък). A red row = the two ledgers disagree on this
                    // протокол — the same thing the validator warns about.
                    DocumentGross = inDiary ? (row.Prod.Base ?? 0m) + (row.Prod.Tax ?? 0m) : 0m,
                };

                if (inDiary)
                {
                    foreach (var spec in PurchaseDiaryColumns.All)
                    {
                        if (!spec.IsAmount) continue;
                        int col = int.Parse(spec.Number, CultureInfo.InvariantCulture);
                        pr.Amounts[col] = PurchaseFileEmitter.PreviewParseAmount(Field(pok, spec.SlotIndex));
                    }
                }

                preview.Rows.Add(pr);
            }

            preview.TaxPeriod = Period(batch, s);
            return preview;
        }

        // ИН по ЗДДС = BG + БУЛСТАТ. The AI file carries no client name.
        private static void Header(AiProtocolSettings s, Action<string> setVat)
        {
            string digits = CoreParser.ExtractDigits(s?.Bulstat ?? "");
            setVat(digits.Length == 0 ? "" : "BG" + digits);
        }

        // Данъчен период (ГГГГММ) = the first written протокол's счетоводна
        // дата — the period the batch is declared in.
        private static string Period(AiProtocolBatch batch, AiProtocolSettings s)
        {
            foreach (var row in AiProtocolValidator.OutputOrder(batch, s))
            {
                DateTime? d = row.AccountingDate ?? row.ProtocolDate;
                if (d.HasValue) return d.Value.ToString("yyyyMM", CultureInfo.InvariantCulture);
            }
            return "";
        }

        private static string Date(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";
        }

        private static string Field(string[] pok, int index)
        {
            return (pok != null && index >= 0 && index < pok.Length) ? pok[index] : "";
        }
    }
}
