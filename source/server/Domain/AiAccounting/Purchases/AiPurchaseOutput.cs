using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Builds the BMScety V3.0 .txt for the AI Accounting PURCHASES import.
    //
    // The byte layout used to live here in full. It now lives in the shared
    // PurchaseFileEmitter, because the licensed purchases module emits the very
    // same file from a different document source and the two were guaranteed to
    // drift if the layout were duplicated. AiPurchaseDocument implements
    // IPurchaseEmitDocument, so this class is now just the batch-level adapter:
    // it supplies the client ЕИК and the per-run switches.
    //
    // The move was verified byte-for-byte: output for New Sample.xlsx,
    // New Sample - Copy.xlsx, Purchase Example.xlsx and
    // Issues_New Sample - Copy.xlsx (both quantity modes) is identical before
    // and after, and still matches the VBA golden file
    // (VBA Purchases/Refferences.txt).
    //
    // Layout reference: Scheti_Purchase_Output.md.
    // Domain notes:     Purchase_Specifics.md.
    public static class AiPurchaseOutput
    {
        // Cap on the Row 3 VidStock field, kept here because
        // AiPurchaseDocument.OperationNameMaxLength documents it as the shared
        // government/etalon limit and the editor validates against it.
        public const int OperationNameMaxLength = 30;

        public static string Generate(AiPurchaseBatch batch)
        {
            return Generate(batch, true);
        }

        public static string Generate(AiPurchaseBatch batch, bool includeQuantities)
        {
            return Generate(batch, includeQuantities, false, null);
        }

        // „Валутни операции" — the second choice under «Количествени сметки» on
        // the foreign export (2026-11-16). The quantity slots then carry currency
        // amounts instead of quantities: Σ col Z on the payable of every document
        // that is not in EUR, under `currencyMarker` ("PN" when blank), and
        // nothing on the expense debits. With «Количествени сметки» off nothing
        // is written in any slot, as before. Ignored on the ordinary export.
        public static string Generate(AiPurchaseBatch batch, bool includeQuantities,
                                      bool currencyOperations, string currencyMarker)
        {
            bool currency = includeQuantities && currencyOperations
                            && batch != null && batch.ForeignLayout;
            var options = new PurchaseEmitOptions
            {
                IncludeQuantities = includeQuantities && !currency,
                CurrencyOperations = currency,
                CurrencyCreditMarker = currencyMarker,
                AccountingDateEqualsDocDate = batch != null && batch.AccountingDateEqualsDocDate,
                // Historically a compile-time const `EqualizeRow2Enabled = true`
                // in this file. Kept true; the licensed module exposes it as a
                // per-client preference instead.
                EqualizeRow2 = true,
                // The foreign export: every document is a чужд контрагент
                // (AiPurchaseDocument.IsBulgarianOverride = false) → Row 1 +
                // Row 2 only, gross debits, no 4531. Off for the ordinary lane.
                ForeignHeaderOnly = batch != null && batch.ForeignLayout,
            };

            return PurchaseFileEmitter.Generate(
                batch == null ? null : batch.ClientEik,
                batch == null ? null : batch.Documents,
                options);
        }
    }
}
