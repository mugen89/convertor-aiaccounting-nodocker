using System.Collections.Generic;
using System.Linq;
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

        // The desktop's file: every amount as the export has it, "PN" on every
        // payable, no currency amounts. What the parity check compares
        // (tools/compare-ai.mjs through /dev/generate).
        public static string Generate(AiPurchaseBatch batch, bool includeQuantities)
        {
            return Write(batch, batch?.Documents, includeQuantities, false, null);
        }

        // The web lanes' file. „Вид Доставчик" (2026-11-16 on the foreign export
        // as «Количествени сметки» with «Количество» / «Валутни операции»; renamed
        // 2026-12-03; on the ordinary one since 2026-12-15) — two choices for what
        // the quantity slots carry and which code the payable gets:
        //
        //   „Доставчик - количество (PV)" (currencyOperations false): the
        //     quantities (foreign col T, ordinary col S) on the expense debits, as
        //     on every lane; a document that is not in EUR also gets its total in
        //     its currency (foreign Σ col Z, ordinary Σ col Y) on the payable,
        //     under `quantityMarker` (2026-12-06 — the owner: Счетоводство Плюс
        //     takes another code than PN only with a currency, so a EUR document
        //     keeps "PN" and an empty slot, else the program changes the account's
        //     type). Null → "PN" and no currency amount on every payable;
        //   „Доставчик неколичествен - валута (PN)" (currencyOperations true):
        //     the same amount under `currencyMarker` ("PN" when blank), nothing on
        //     the expense debits; EUR documents keep "PN" and an empty slot.
        //
        // So the two choices differ only in the expense debits' quantities and
        // in the code. With the main switch off nothing is written in any slot
        // and every payable gets "PN".
        //
        // The amounts are euro whatever the switch says. The foreign export has
        // them; on the ordinary one a document in another currency is converted
        // (AiPurchaseEuroDocument, by the rate the web lane found for it).
        public static string Generate(AiPurchaseBatch batch, bool includeQuantities,
                                      bool currencyOperations, string currencyMarker,
                                      string quantityMarker)
        {
            bool currency = includeQuantities && currencyOperations;
            bool quantity = includeQuantities && !currencyOperations && quantityMarker != null;
            return Write(batch, batch?.Documents.Select(AiPurchaseEuroDocument.For),
                         includeQuantities && !currency,
                         currency || quantity, currency ? currencyMarker : quantityMarker);
        }

        private static string Write(AiPurchaseBatch batch, IEnumerable<IPurchaseEmitDocument> documents,
                                    bool includeQuantities, bool currencyAmounts, string currencyCode)
        {
            var options = new PurchaseEmitOptions
            {
                IncludeQuantities = includeQuantities,
                // a document not in EUR: its amount in that currency and the
                // choice's code on the payable; EUR documents: PN, empty slot
                CurrencyOperations = currencyAmounts,
                CurrencyCreditMarker = currencyCode,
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
                documents,
                options);
        }
    }
}
