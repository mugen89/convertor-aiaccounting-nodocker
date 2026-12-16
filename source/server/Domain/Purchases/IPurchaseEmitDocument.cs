using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // The contract PurchaseFileEmitter needs in order to write one purchases
    // document to the BMScety V3.0 file — nothing more.
    //
    // Two very different pipelines produce purchase documents:
    //
    //   * AiAccounting.Purchases.AiPurchaseDocument — the free OCR lane, folded
    //     from a fixed-shape .xlsx by AiPurchaseParser.
    //   * Purchases.PurchaseDocument — the licensed module, folded from
    //     user-edited grid rows by PurchaseDocumentBuilder.
    //
    // Keeping the byte layout in ONE emitter behind this interface means a fix
    // to the wire format (a field count, a rounding rule, a pipe leak) lands in
    // both lanes at once instead of drifting. The layout itself is specified in
    // Scheti_Purchase_Output.md and validated against VBA Purchases/Refferences.txt.
    //
    // Values are handed over RAW (as strings where the source is textual): the
    // emitter owns normalization (AiAccParse.Norm), pipe-stripping and number
    // formatting, so neither producer can accidentally bypass them.
    public interface IPurchaseEmitAccount
    {
        // Row 2 debit block: D{AccountCode}|{SubAccount}||{Net}|{Quantity}
        string AccountCode { get; }
        string SubAccount { get; }
        decimal Net { get; }

        // The same block's amount when the document books GROSS instead of net
        // — a чужд контрагент, where there is no deductible ДДС to split
        // off into 4531. See PurchaseFileEmitter.BuildRow2.
        decimal Gross { get; }
        decimal Quantity { get; }
    }

    public interface IPurchaseEmitDocument
    {
        // ===== Row 1 =====
        string RawDocDate { get; }   // a document that doesn't parse here is skipped
        string TaxPeriod { get; }    // drives the derived accounting date

        // An accounting date STAMPED on the document, which beats both the tax
        // period and AccountingDateEqualsDocDate. Blank — what a producer with
        // no such concept returns (the OCR lane) — means „деривирай я", so
        // an omitted value cannot change existing output.
        string RawAccountingDate { get; }
        string DocCode { get; }      // Scheti doctype code
        string DocNumber { get; }
        string SupplierVat { get; }

        // Overrides the Bulgarian/foreign judgement that would otherwise be made
        // from SupplierVat. null = derive it, which is what a producer with no
        // such concept returns (the OCR lane). See PurchaseCounterpartyOrigin
        // and PurchaseFileEmitter.IsHeaderOnly.
        bool? IsBulgarianOverride { get; }
        string SupplierName { get; }
        string FolderCode { get; }

        // ===== Row 2 =====
        IEnumerable<IPurchaseEmitAccount> EmitAccounts { get; }
        decimal SumTax { get; }       // the single D4531 block
        decimal SumGross { get; }     // the single credit — the equalization anchor
        decimal SumQty { get; }
        bool DdsAccountExists { get; }  // emit D4531 at all?
        string PayableAccount { get; }  // the Кт account (401)
        string MainOperationCode { get; }

        // The document's total in its invoice currency when that is not EUR;
        // null otherwise — and for every producer without the concept (the
        // licensed lanes), hence the default. Read only with
        // PurchaseEmitOptions.CurrencyOperations on — see BuildRow2.
        decimal? CurrencyAmount => null;

        // ===== Row 3 (POK) =====
        bool EmitRow3 { get; }          // false → Row 3 dropped; STTV still emitted
        string MainOperationName { get; } // VidStock, capped at 30
        string DdsVid { get; }
        bool DifferentBase { get; }
        string K8a { get; }             // V3.0 reverse-charge marker ("01"/"02"/"")
        decimal AggrNoCredit { get; }
        decimal AggrFullNet { get; }
        decimal AggrFullVat { get; }
        decimal AggrPartNet { get; }
        decimal AggrPartVat { get; }

        // ===== STTV =====
        // false → the STTV row is dropped too. The licensed lanes keep it for
        // out-of-diary documents (default true); the AI purchases lane drops it
        // for "без ДДС дневник" documents (2026-11-11, user request).
        bool EmitSttv => true;
        int DiaryIndex { get; }
        string Comment { get; }

        // ===== Cash settlement (|2|) =====
        bool IsCash { get; }
        string CashOpCode { get; }
        string CashAccount { get; }
    }

    // Per-run emitter switches. Defaults reproduce the historical AI-lane
    // behaviour exactly, so an omitted option can never change existing output.
    public class PurchaseEmitOptions
    {
        // Quantities ride the Row 2 debit blocks and the cash statement.
        public bool IncludeQuantities { get; set; } = true;

        // true  → Row 1's accounting date is the document date.
        // false → derive it from the tax period (AiAccParse.ResolveAccountingDate).
        public bool AccountingDateEqualsDocDate { get; set; }

        // Debit-side rounding re-balance (Row2_Equalization.md). Historically a
        // compile-time const in AiPurchaseOutput; now per-run so the licensed
        // module can expose it as a client preference.
        public bool EqualizeRow2 { get; set; } = true;

        // A purchase from a FOREIGN counterparty emits only Row 1 and Row 2 —
        // no POK, no STTV, no cash settlement. The VAT is self-charged and
        // declared through a separate „протокол за самоначисляване на ДДС",
        // which is its own import, so the diary side does not belong to this
        // document at all.
        //
        // Origin is judged from the document's ДДС № by
        // PurchaseCounterpartyOrigin. Defaults FALSE so the free OCR lane's
        // output is unchanged unless a caller opts in; the licensed module
        // passes the client's preference.
        public bool ForeignHeaderOnly { get; set; }

        // „Вид Доставчик" on the OCR lanes — on the foreign one „Доставчик
        // неколичествен - валута (PN)" since 2026-11-16 («Валутни операции»
        // until 2026-12-03) and „Доставчик - количество (PV)" since 2026-12-06,
        // on the ordinary one both since 2026-12-15. A document with a
        // CurrencyAmount writes it in the payable's quantity slot — the amount
        // in the invoice currency, from which Счетоводство Плюс derives the
        // exchange rate (EUR amount ÷ currency amount) — under
        // CurrencyCreditMarker. EUR documents are written as without it (PN,
        // empty slot: Счетоводство Плюс takes another code only with a
        // currency). Off by default, so no other lane's output can change.
        public bool CurrencyOperations { get; set; }

        // The payable's marker on a currency document; blank → "PN".
        public string CurrencyCreditMarker { get; set; }

        // The payable's marker — Row 2's credit block, the „Дефиниране на
        // подсметка" code of the supplier's партида — on every document that
        // CurrencyOperations does not mark. Blank → "PN", the historical value,
        // so no lane changes unless it sets this. (The foreign OCR lane's
        // „Доставчик - количество (PV)" passed its code here from 2026-12-03 to
        // 2026-12-06; it now goes through CurrencyCreditMarker.) The cash
        // statement (|2|) keeps "PN".
        public string CreditMarker { get; set; }
    }
}
