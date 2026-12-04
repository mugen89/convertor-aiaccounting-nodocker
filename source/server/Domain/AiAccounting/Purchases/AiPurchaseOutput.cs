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
            return Generate(batch, includeQuantities, false, null, null);
        }

        public static string Generate(AiPurchaseBatch batch, bool includeQuantities,
                                      bool currencyOperations, string currencyMarker)
        {
            return Generate(batch, includeQuantities, currencyOperations, currencyMarker, null);
        }

        // „Вид Доставчик" on the foreign export (until 2026-12-03 «Количествени
        // сметки» with «Количество» / «Валутни операции») — two choices for
        // what the quantity slots carry and which code the payable gets:
        //
        //   „Доставчик - количество (PV)" (currencyOperations false): the
        //     quantities (col T) on the expense debits, as on every lane, and
        //     `quantityMarker` on the payable of every document ("PN" when
        //     null — what the 2-/4-argument overloads pass, so the desktop
        //     parity check still compares like for like);
        //   „Доставчик неколичествен - валута (PN)" (currencyOperations true):
        //     Σ col Z on the payable of every document that is not in EUR,
        //     under `currencyMarker` ("PN" when blank), nothing on the expense
        //     debits; EUR documents keep "PN" and an empty slot.
        //
        // With the main switch off nothing is written in any slot and every
        // payable gets "PN", as before. Both are ignored on the ordinary export.
        public static string Generate(AiPurchaseBatch batch, bool includeQuantities,
                                      bool currencyOperations, string currencyMarker,
                                      string quantityMarker)
        {
            bool foreign = batch != null && batch.ForeignLayout;
            bool currency = includeQuantities && currencyOperations && foreign;
            var options = new PurchaseEmitOptions
            {
                IncludeQuantities = includeQuantities && !currency,
                CurrencyOperations = currency,
                CurrencyCreditMarker = currencyMarker,
                CreditMarker = foreign && includeQuantities && !currency ? quantityMarker : null,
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
