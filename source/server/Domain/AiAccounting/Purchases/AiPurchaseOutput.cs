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
        //     quantities (col T) on the expense debits, as on every lane; a
        //     document that is not in EUR also gets Σ col Z on the payable,
        //     under `quantityMarker` (2026-12-06 — the owner: Счетоводство
        //     Плюс takes another code than PN only with a currency, so a EUR
        //     document keeps "PN" and an empty slot, else the program changes
        //     the account's type). A null `quantityMarker` — what the 2-/4-
        //     argument overloads pass — writes "PN" and no currency amount on
        //     every payable, the desktop's file, so the parity check
        //     (tools/compare-ai.mjs, /dev/generate) still compares like for like;
        //   „Доставчик неколичествен - валута (PN)" (currencyOperations true):
        //     Σ col Z on the payable of every document that is not in EUR,
        //     under `currencyMarker` ("PN" when blank), nothing on the expense
        //     debits; EUR documents keep "PN" and an empty slot.
        //
        // So the two choices differ only in the expense debits' quantities and
        // in the code. With the main switch off nothing is written in any slot
        // and every payable gets "PN", as before. Both are ignored on the
        // ordinary export.
        public static string Generate(AiPurchaseBatch batch, bool includeQuantities,
                                      bool currencyOperations, string currencyMarker,
                                      string quantityMarker)
        {
            bool foreign = batch != null && batch.ForeignLayout;
            bool currency = includeQuantities && currencyOperations && foreign;
            bool quantity = includeQuantities && !currencyOperations && foreign && quantityMarker != null;
            var options = new PurchaseEmitOptions
            {
                IncludeQuantities = includeQuantities && !currency,
                // a document not in EUR: its amount in that currency and the
                // choice's code on the payable; EUR documents: PN, empty slot
                CurrencyOperations = currency || quantity,
                CurrencyCreditMarker = currency ? currencyMarker : quantityMarker,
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
