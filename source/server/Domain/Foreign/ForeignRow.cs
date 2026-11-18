using System;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Foreign
{
    // The unit of work in the „Чуждестранни документи" module.
    //
    // ===== One row = one DOCUMENT =====
    // Unlike the licensed purchases module — where a row is one POSITION and
    // rows fold into documents at Generate time by (№ документ + ЕИК) — a row
    // here is a whole document, because a чуждестранен документ produces
    // exactly one протокол and the протокол is per document. Folding a grid the
    // user is editing per-document would put the протокол fields on a row that
    // is only part of a document, which is the mistake this granularity exists
    // to prevent.
    //
    // The purchases output loses nothing by it: a one-row document is simply the
    // N = 1 case of Row 2's N debit blocks, which is also the shape a foreign
    // document has anyway (it is truncated to Row 1 + Row 2 — see below).
    //
    // ===== Why it COMPOSES the other two row types =====
    // The two outputs have one writer each, both argued at length and both
    // regression-gated (see CLAUDE.md → „The two ДДС дневник layouts have ONE
    // writer each"). PurchaseFileEmitter wants an IPurchaseEmitDocument built
    // from PurchaseRows; ProtocolFileEmitter wants ProtocolRows. Re-deriving
    // either here would mean re-deriving its spec.
    //
    // So this class OWNS one of each and keeps them in sync. It is a façade, not
    // a third model: every value the grid shows and every value the emitters
    // read lives on `Purchase` or `Protocol`, never in a private field of its
    // own that could drift from them.
    //
    //   Purchase  →  PurchaseFileEmitter (Row 1, Row 2, POK, STTV, каса)
    //   Protocol  →  ProtocolFileEmitter (Row 1, Row 2, Prod, POK, STTV)
    //
    // ===== БГ контрагент — THE gate =====
    // One checkbox decides both halves, and the two halves move in opposite
    // directions:
    //
    //   БГ ✓ (български)  →  пълен покупки документ (Row 1 + Row 2 + POK +
    //                        STTV + каса), НЯМА протокол. The supplier charges
    //                        ДДС itself; there is nothing to self-charge.
    //   БГ ✗ (чужд)       →  СЪКРАТЕН покупки документ (Row 1 + Row 2 only, no
    //                        4531 — see Session_2026-09-07 §4), ПЛЮС a протокол
    //                        that carries the самоначислен ДДС into both
    //                        дневника.
    //
    // Both modules already behave this way on their own; what is new here is
    // that ONE flag drives both, so the two files cannot disagree about a
    // document. The derivation is PurchaseCounterpartyOrigin's — deliberately,
    // because that is the rule PurchaseFileEmitter.IsHeaderOnly itself applies,
    // and a checkbox that predicts the output must ask the question the output
    // asks. ProtocolRow's own (different, format-table-based) detector is
    // bypassed entirely: this row writes the answer into its OutputOverride, so
    // the протокол side obeys the same single flag.
    public class ForeignRow
    {
        // The two projections. Public because ForeignRowCollection hands them to
        // the emitters; treat them as read-only from anywhere else — every write
        // belongs on this class, so both stay in step.
        public PurchaseRow Purchase { get; } = new PurchaseRow();
        public ProtocolRow Protocol { get; } = new ProtocolRow();

        // ===== ДОКУМЕНТ (shared — written to BOTH projections) =====

        public string DocTypeStr
        {
            get { return Purchase.DocTypeStr; }
            set { Purchase.DocTypeStr = value; Protocol.DocTypeStr = value; }
        }

        public int? DocumentTypeCode { get { return Purchase.DocumentTypeCode; } }
        public bool DocumentTypeMatched { get { return Purchase.DocumentTypeMatched; } }
        public string DocumentTypeName { get { return Protocol.DocumentTypeName; } }

        public string DocID
        {
            get { return Purchase.DocID; }
            set { Purchase.DocID = value; Protocol.DocumentNo = value; }
        }

        public string RawDocDate
        {
            get { return Purchase.RawDocDate; }
            set { Purchase.RawDocDate = value; Protocol.RawDocumentDate = value; }
        }

        public DateTime? DocDate { get { return Purchase.DocDate; } }

        // Данъчен период — purchases-only ("mm.yyyy"); the протокол's period is
        // decided by its own счетоводна дата, not by this.
        public string TaxPeriod
        {
            get { return Purchase.TaxPeriod; }
            set { Purchase.TaxPeriod = value; }
        }

        // ===== ДОСТАВЧИК (shared) =====

        public string SupplierName
        {
            get { return Purchase.CounterpartyName; }
            set
            {
                // Assign to the purchases side FIRST and mirror what it stored:
                // PurchaseRow upper-cases on write (matching the VBA), and the
                // two files must carry the same spelling of the same supplier.
                Purchase.CounterpartyName = value;
                Protocol.SupplierName = Purchase.CounterpartyName;
            }
        }

        public string SupplierEIK
        {
            get { return Purchase.CounterpartyEIK; }
            set { Purchase.CounterpartyEIK = value; Protocol.SupplierEik = value; }
        }

        // Setting the ДДС № re-derives the БГ flag unless the user has
        // overridden it — a corrected identifier is a new premise, and the whole
        // output shape hangs off the answer.
        public string SupplierVAT
        {
            get { return Purchase.CounterpartyVAT; }
            set
            {
                Purchase.CounterpartyVAT = value;
                Protocol.SupplierVat = value;
                ApplyOrigin();
            }
        }

        // ===== БГ КОНТРАГЕНТ =====

        // null = follow the derivation, which is where every row starts.
        //
        // Not persisted with the batch (nothing in this module's grid is) — it
        // belongs to the loaded file, exactly like the equivalent overrides on
        // PurchaseRow and ProtocolRow.
        private bool? _bulgarianOverride;

        public bool IsBulgarian
        {
            get
            {
                return _bulgarianOverride
                    ?? PurchaseCounterpartyOrigin.IsBulgarian(Purchase.CounterpartyVAT, Purchase.CounterpartyEIK);
            }
            // Ticking the grid cell records an override — including one that
            // agrees with the derivation, because „the user confirmed this" and
            // „nobody has looked" are different states and the tint tells them
            // apart.
            set { _bulgarianOverride = value; ApplyOrigin(); }
        }

        public bool OriginIsOverridden { get { return _bulgarianOverride.HasValue; } }

        // Push the single flag into both projections.
        //
        //   * Purchase.IsBulgarianOverride is what PurchaseFileEmitter
        //     .IsHeaderOnly reads, so the покупки file truncates exactly the
        //     documents the grid marks foreign.
        //   * Protocol.OutputOverride is what ProtocolFileEmitter's skip
        //     predicate reads, so the протоколи file carries exactly the
        //     documents the grid marks foreign — and NOT whatever ProtocolRow's
        //     own ДДС-format detector would have said about the same number.
        //
        // Called from every setter that can change the answer, and from
        // Recalculate.
        private void ApplyOrigin()
        {
            bool bg = IsBulgarian;
            Purchase.IsBulgarianOverride = bg;
            Protocol.OutputOverride = !bg;
        }

        // Ще се произведе ли протокол за този документ. Read-only in the grid —
        // it is the result of the БГ flag plus the протокол's own validity, not
        // a field.
        public bool MakesProtocol
        {
            get { return !IsBulgarian && Protocol.IsEmittable; }
        }

        // Ще влезе ли документът в покупките. Every document does — including a
        // foreign one, which enters truncated. Exposed as a read-only column so
        // the two „ще се изведе ли" questions can be seen side by side.
        public bool MakesPurchase
        {
            get { return DocDate != null; }
        }

        // ===== ПЛАЩАНЕ (purchases only) =====

        public string RawPaymentType
        {
            get { return Purchase.RawPaymentType; }
            set { Purchase.RawPaymentType = value; }
        }

        // Set the начин на плащане AND pull the client's settings in behind it.
        //
        // This is the „attach the settings" operation: matching the payment
        // string against the client's dictionary is what seeds Дт/Кт сметките,
        // the аналитичности, both операции, the каса side and the 2-ра статия
        // gate. Setting RawPaymentType alone changes a label and nothing else —
        // the row keeps whatever accounts it already had (usually none), which
        // is why a plain grid edit of that column is not enough on its own.
        //
        // What it does NOT overwrite:
        //   * an explicitly assigned ДДС третиране — RecalculatePayment only
        //     resolves one when the row has none;
        //   * anything on the протокол half, which does not depend on payment.
        public void ApplyPaymentType(string rawPaymentType)
        {
            Purchase.RawPaymentType = rawPaymentType;
            Purchase.RecalculatePayment();

            // RecalculatePayment re-seeds the папка on the PURCHASE side only.
            // Push it back through this class's setter so the протокол half
            // keeps the same value — the two must never disagree about Ред 1
            // поле 7.
            FolderId = Purchase.FolderId;
        }

        public bool PaymentMatched { get { return Purchase.PaymentMatched; } }
        public string PaymentKey { get { return Purchase.PaymentKey; } }

        // ===== СУМИ (shared raw, differently derived) =====
        //
        // The same three raw strings feed both halves, and each reads them its
        // own way:
        //
        //   покупки  — нето / данък / бруто as the file states them, split by
        //              the ДДС третиране (a „без данъчен кредит" row books the
        //              бруто to the expense account).
        //   протокол — ResolveDocumentTotal reconciles all three into ONE
        //              document total, that total IS the данъчна основа, and the
        //              българският данък is computed on top of it at the ставка.
        //              The file's own «ДДС» is never the протокол's tax.
        //
        // Assigning any of them re-resolves the протокол side, so the „Основа" /
        // „Начислен ДДС" cells move within the same edit rather than going stale
        // until the next full recalculation.

        public string RawAmountNet
        {
            get { return Purchase.RawAmountNet; }
            set { Purchase.RawAmountNet = value; Protocol.RawAmountNet = value; Protocol.ResolveAmounts(); }
        }

        public string RawAmountTax
        {
            get { return Purchase.RawAmountTax; }
            set { Purchase.RawAmountTax = value; Protocol.RawAmountTax = value; Protocol.ResolveAmounts(); }
        }

        public string RawAmountTotal
        {
            get { return Purchase.RawAmountTotal; }
            set { Purchase.RawAmountTotal = value; Protocol.RawAmountGross = value; Protocol.ResolveAmounts(); }
        }

        public string RawQuantity
        {
            get { return Purchase.RawQuantity; }
            set { Purchase.RawQuantity = value; }
        }

        public decimal? AmountNet { get { return Purchase.AmountNet; } }
        public decimal? AmountTax { get { return Purchase.AmountTax; } }
        public decimal? AmountTotal { get { return Purchase.AmountTotal; } }
        public decimal? Quantity { get { return Purchase.Quantity; } }

        // ===== ПОКУПКИ: третиране и сметки =====

        public string TreatmentDisplay
        {
            get { return Purchase.TreatmentDisplay; }
            set { Purchase.TreatmentDisplay = value; }
        }

        public string ExpenseAccount
        {
            get { return Purchase.ExpenseAccount; }
            set { Purchase.ExpenseAccount = value; }
        }

        public string ExpenseSubAccount
        {
            get { return Purchase.ExpenseSubAccount; }
            set { Purchase.ExpenseSubAccount = value; }
        }

        public string PayableAccount
        {
            get { return Purchase.PayableAccount; }
            set { Purchase.PayableAccount = value; }
        }

        public string PayableSubAccount
        {
            get { return Purchase.PayableSubAccount; }
            set { Purchase.PayableSubAccount = value; }
        }

        public bool HasSecondStatement
        {
            get { return Purchase.HasSecondStatement; }
            set { Purchase.HasSecondStatement = value; }
        }

        public string CashAccount
        {
            get { return Purchase.CashAccount; }
            set { Purchase.CashAccount = value; }
        }

        public string CashSubAccount
        {
            get { return Purchase.CashSubAccount; }
            set { Purchase.CashSubAccount = value; }
        }

        public string MainOperationCode
        {
            get { return Purchase.MainOperationCode; }
            set { Purchase.MainOperationCode = value; }
        }

        public string MainOperationName
        {
            get { return Purchase.MainOperationName; }
            set { Purchase.MainOperationName = value; }
        }

        public string CashOperationCode
        {
            get { return Purchase.CashOperationCode; }
            set { Purchase.CashOperationCode = value; }
        }

        public string CashOperationName
        {
            get { return Purchase.CashOperationName; }
            set { Purchase.CashOperationName = value; }
        }

        // Коментар (STTV на покупката). The протокол keeps its own — see
        // ProtocolComment — because the two say different things: this one
        // describes the purchase, that one names the invoice being self-charged.
        public string Comment
        {
            get { return Purchase.Comment; }
            set { Purchase.Comment = value; }
        }

        // Счетоводна папка — Row 1 field 7 on BOTH outputs, so it is written to
        // both.
        public decimal FolderId
        {
            get { return Purchase.FolderId; }
            set { Purchase.FolderId = value; Protocol.FolderId = value; }
        }

        // ===== ПОКУПКИ: счетоводна дата =====
        //
        // Derived (данъчен период → client preference → document date) with an
        // optional per-row stamp, exactly as on the purchases module. Kept
        // SEPARATE from the протокол's счетоводна дата below, which is genuinely
        // a different date: the покупка is booked in the invoice's period, the
        // протокол in the period it is issued in.
        public DateTime? AccountingDate { get { return Purchase.AccountingDate; } }

        public bool IsAccountingDateInvalid { get { return Purchase.IsAccountingDateInvalid; } }

        public bool SetAccountingDate(DateTime? date)
        {
            return Purchase.SetAccountingDate(date);
        }

        // ===== ПРОТОКОЛ =====

        public string ProtocolNo
        {
            get { return Protocol.ProtocolNo; }
            set { Protocol.ProtocolNo = value; }
        }

        public string RawProtocolDate
        {
            get { return Protocol.RawProtocolDate; }
            set { Protocol.RawProtocolDate = value; }
        }

        public DateTime? ProtocolDate { get { return Protocol.ProtocolDate; } }

        public string RawProtocolAccountingDate
        {
            get { return Protocol.RawAccountingDate; }
            set { Protocol.RawAccountingDate = value; }
        }

        public DateTime? ProtocolAccountingDate { get { return Protocol.AccountingDate; } }

        public bool ProtocolDateBeforeDocument { get { return Protocol.AccountingDateBeforeDocument; } }

        public bool SetProtocolAccountingDate(DateTime? date)
        {
            return Protocol.SetAccountingDate(date);
        }

        public void SeedProtocolDate(DateTime? fixedDate, bool force)
        {
            Protocol.SeedProtocolDate(fixedDate, force);
        }

        public string Marker
        {
            get { return Protocol.Marker; }
            set { Protocol.Marker = value; }
        }

        public string GroundLabelFromFile
        {
            get { return Protocol.GroundLabelFromFile; }
            set { Protocol.GroundLabelFromFile = value; }
        }

        public string GroundDisplay
        {
            get { return Protocol.GroundDisplay; }
            set { Protocol.GroundDisplay = value; }
        }

        public string GroundBasis { get { return Protocol.GroundBasis; } }
        public bool GroundVerified { get { return Protocol.GroundVerified; } }
        public string ProdColumnsDisplay { get { return Protocol.ProdColumnsDisplay; } }

        // Не е класифициран: маркерът не съвпадна с нищо и няма основание.
        // Generate refuses such a row rather than borrowing another rule-set's
        // ДДС columns — the grid tints it so it is fixed before that happens.
        public bool ProtocolUnclassified
        {
            get { return !IsBulgarian && Protocol.Ground == null; }
        }

        public string VatRateDisplay
        {
            get { return Protocol.VatRateDisplay; }
            set { Protocol.VatRateDisplay = value; }
        }

        public decimal VatRate { get { return Protocol.VatRate; } }

        public void ApplyVatRate(decimal rate) { Protocol.ApplyVatRate(rate); }

        public string CreditRightDisplay
        {
            get { return Protocol.CreditRightDisplay; }
            set { Protocol.CreditRightDisplay = value; }
        }

        // Данъчна основа на протокола — the document TOTAL, not the file's нето.
        public decimal? ProtocolBase { get { return Protocol.AmountNet; } }

        // Начислен ДДС — основа × ставка, computed here and never read from the
        // file.
        public decimal? ProtocolTax { get { return Protocol.AmountTax; } }

        public string OperationCode
        {
            get { return Protocol.OperationCode; }
            set { Protocol.OperationCode = value; }
        }

        public string OperationNameSales
        {
            get { return Protocol.OperationNameSales; }
            set { Protocol.OperationNameSales = value; }
        }

        public string OperationNamePurchases
        {
            get { return Protocol.OperationNamePurchases; }
            set { Protocol.OperationNamePurchases = value; }
        }

        public bool DifferentBase
        {
            get { return Protocol.DifferentBase; }
            set { Protocol.DifferentBase = value; }
        }

        public string ProtocolComment
        {
            get { return Protocol.CommentDisplay; }
            set { Protocol.CommentDisplay = value; }
        }

        // ===== RECALCULATION =====
        //
        // Re-seed every derived field on BOTH halves from the client. Called
        // once after an import and again whenever the client or its dictionaries
        // change. Grid edits are lost, which is the same (deliberate) contract
        // all three sibling modules have.
        //
        // Order matters and is the order the two modules use on their own:
        //   1. purchases payment match — seeds accounts, operations, третиране,
        //      папка;
        //   2. протокол amounts — the ставка-driven split, which must happen
        //      BEFORE the classification because a marker preset set to
        //      „автоматично по сумите" infers the покупки третиране from them;
        //   3. протокол classification — attaches the whole rule-set;
        //   4. текстове and dates;
        //   5. the БГ gate, last, so it stamps whatever the amounts and the
        //      identifiers ended up saying.
        public void Recalculate(ForeignClient client)
        {
            Purchase.RecalculatePayment();

            if (client == null) { ApplyOrigin(); return; }

            var pc = client.Protocols;
            var prefs = (pc != null ? pc.Preferences : null) ?? new ProtocolPreferences();

            Protocol.ResolveAmounts(prefs.DefaultVatRate);
            Protocol.ApplyClassification(pc);

            if (string.IsNullOrWhiteSpace(Protocol.OperationCode))
                Protocol.OperationCode = prefs.OperationCode;
            if (string.IsNullOrWhiteSpace(Protocol.OperationNameSales))
                Protocol.OperationNameSales = prefs.OperationName;
            if (string.IsNullOrWhiteSpace(Protocol.OperationNamePurchases))
                Protocol.OperationNamePurchases = prefs.OperationNamePurchases;

            // Папката е една за двата изхода.
            FolderId = client.FolderId != 0m ? client.FolderId : Purchase.FolderId;

            Protocol.BuildComment(prefs.CommentPrefix, prefs.CommentIncludeDate);

            ApplyOrigin();
        }

        // ===== GROUPING =====
        //
        // A row is already a document, so this exists only to catch the mistake
        // the purchases module surfaces with its „редове → документи" readout: a
        // mistyped № документ that makes two invoices look like one. Same key
        // (№ документ + ЕИК), same normalisation.
        public string DocumentKey { get { return Purchase.DocumentKey; } }
    }
}
