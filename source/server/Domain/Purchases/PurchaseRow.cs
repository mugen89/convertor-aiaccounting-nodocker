using System;

namespace SchetiSalesConvertor.Purchases
{
    // The unit of work in the licensed purchases module — one grid row.
    //
    // ===== Why this is NOT SourceContainer =====
    // The two look similar and are deliberately separate:
    //   * the accounting direction inverts (Дт here is the EXPENSE account, on
    //     the sales side it is the receivable/cash account), so sharing the
    //     field names would actively mislead;
    //   * purchases carry a ДДС третиране instead of a ДДС дневник, a quantity,
    //     and a tax period;
    //   * the sales module is in production, and widening SourceContainer to
    //     serve both would put that path at risk for no benefit.
    // What IS shared is the internal convention: raw strings straight from the
    // importer plus reference-keyed cached getters, so a DataGridView repaint
    // re-reads the cache instead of re-running CoreParser's regex/culture work
    // (same pattern and same reason as SourceContainer).
    //
    // ===== Granularity =====
    // One row = one POSITION (one expense account). Rows that share
    // (№ документ + ЕИК) are folded into a single document at Generate time by
    // PurchaseDocumentBuilder, which is what produces Row 2's N debit blocks.
    // A file with one line per invoice is just the degenerate case.
    public class PurchaseRow
    {
        // ===== RAW INPUT =====
        public string DocTypeStr { get; set; }

        private DocTypeMemo _documentType;

        // Resolves through the account's „Номенклатура документи"
        // (DocTypeNomenclature) — the same list on every converter, so a text
        // means the same code here as in sales and protocols. Its default checks
        // include the supplier-side abbreviations („КИ" / „ДИ" / „Ф") the VBA
        // parses, which this module had first.
        public DocumentTypeDefinition DocumentType
        {
            get { return _documentType.Resolve(DocTypeStr); }
        }

        public int? DocumentTypeCode { get { return DocumentType == null ? (int?)null : DocumentType.SchetiCode; } }
        public bool DocumentTypeMatched { get { return DocumentType != null; } }

        public string DocID { get; set; }

        public string RawDocDate { get; set; }

        private string _rawDocDateCache;
        private DateTime? _docDateCache;

        public DateTime? DocDate
        {
            get
            {
                if (!ReferenceEquals(_rawDocDateCache, RawDocDate))
                {
                    _rawDocDateCache = RawDocDate;
                    _docDateCache = CoreParser.SecureDate(RawDocDate);
                }
                return _docDateCache;
            }
        }

        // Данъчен период — "mm.yyyy". Drives the derived accounting date via
        // AiAccParse.ResolveAccountingDate inside the emitter. Left blank the
        // accounting date falls back to the document date, which is also what the
        // «Сч. дата = дата на документа» client preference forces outright.
        public string TaxPeriod { get; set; }

        // Счетоводна дата, стампена по реда — the „Задай сч. дата" setter
        // writes it. Empty is the normal state and means „деривирай я",
        // which is what every import produces — so a client that never touches
        // the setter behaves exactly as it did before this field existed.
        //
        // Stored as a STRING, like RawDocDate and like the protocols module's
        // RawAccountingDate, so it goes through the same CoreParser and reaches
        // the emitter in the same shape every other date does. Grid rows are not
        // persisted on this module (only client config is), so there is no
        // schema change here.
        public string RawAccountingDate { get; set; }

        private string _rawAccDateCache;
        private DateTime? _accDateCache;

        private DateTime? AccountingDateOverride
        {
            get
            {
                if (!ReferenceEquals(_rawAccDateCache, RawAccountingDate))
                {
                    _rawAccDateCache = RawAccountingDate;
                    _accDateCache = CoreParser.SecureDate(RawAccountingDate);
                }
                return _accDateCache;
            }
        }

        // Read-only grid column: what the file will actually carry, so the user
        // can see the derivation rather than discover it after export.
        //
        // Three sources, in order:
        //   1. an explicit per-row date (the setter) — the user said so;
        //   2. the client's «Сч. дата = дата на документа» preference;
        //   3. derived from the данъчен период (the historical behaviour).
        public DateTime? AccountingDate
        {
            get
            {
                var stamped = AccountingDateOverride;
                if (stamped != null) return stamped;

                if (DocDate == null) return null;

                var client = PurchaseAppState.ActiveClient;
                if (client != null && client.Preferences != null
                    && client.Preferences.AccountingDateEqualsDocDate)
                    return DocDate;

                return AiAccounting.AiAccParse.ResolveAccountingDate(DocDate.Value, TaxPeriod).Date;
            }
        }

        // Sets the счетоводна дата, never earlier than the document's own.
        //
        // Returns TRUE when the requested date had to be pushed forward, so the
        // caller can report how many rows moved — a batch date that lands before
        // some documents would otherwise split the batch across two ДДС periods
        // without anyone noticing. Verbatim the rule
        // ProtocolRow.SetAccountingDate follows, and the same rule
        // AiAccParse.ResolveAccountingDate already enforces on the derived path.
        //
        // `date` null clears the stamp and hands the row back to the derivation.
        public bool SetAccountingDate(DateTime? date)
        {
            if (date == null)
            {
                RawAccountingDate = null;
                return false;
            }

            DateTime wanted = date.Value.Date;
            DateTime? doc = DocDate;

            bool clamped = doc.HasValue && wanted < doc.Value.Date;
            if (clamped) wanted = doc.Value.Date;

            RawAccountingDate = wanted.ToString("dd.MM.yyyy");
            return clamped;
        }

        // True when the tax period is an EARLIER month than the document date, so
        // the accounting date cannot be pulled into the period without moving
        // month. Tints the cell; the user fixes the period or ticks the
        // «Сч. дата = дата на документа» preference. Mirrors
        // AiPurchaseDocument.HasDateViolation.
        public bool IsAccountingDateInvalid
        {
            get
            {
                if (DocDate == null) return false;

                // A stamped date answers for itself: the only thing that can be
                // wrong with it is landing before the document, which the setter
                // clamps away but a restored older row could still carry.
                var stamped = AccountingDateOverride;
                if (stamped != null) return stamped.Value.Date < DocDate.Value.Date;

                var client = PurchaseAppState.ActiveClient;
                if (client != null && client.Preferences != null
                    && client.Preferences.AccountingDateEqualsDocDate)
                    return false;

                return AiAccounting.AiAccParse.ResolveAccountingDate(DocDate.Value, TaxPeriod).MonthViolation;
            }
        }

        // Доставчик. Upper-cased on write, matching both the VBA
        // (`UCase(CounterParty_Name)`) and the AI purchases lane.
        private string _counterpartyName;
        public string CounterpartyName
        {
            get { return _counterpartyName; }
            set { _counterpartyName = value == null ? null : value.ToUpperInvariant(); }
        }

        public string CounterpartyEIK { get; set; }
        public string CounterpartyVAT { get; set; }

        public string RawPaymentType { get; set; }
        public string Comment { get; set; }

        // ===== БГ контрагент — derived, but overridable =====
        //
        // Judged on the ДДС № ALONE, with no ЕИК fallback — deliberately,
        // because that is exactly what the emitter sees:
        // PurchaseFileEmitter.IsHeaderOnly reads doc.SupplierVat, which is this
        // row's CounterpartyVAT. A column that predicts the output must be asked
        // the same question the output asks.
        //
        // False → the document is truncated to Row 1 + Row 2 (when the client's
        // „Чужд контрагент" switch is on). See PurchaseCounterpartyOrigin.
        //
        // The pattern is the ДДС-третиране one: derived by default, overridable
        // per row, and the override WINS. Real files carry identifiers the rule
        // cannot classify — a foreign supplier that happens to quote a 9-digit
        // registration, a Bulgarian one written in a format the rule rejects —
        // and the user must be able to say so without editing the ДДС № itself,
        // which would change what lands in Row 1.
        //
        // null = derive it. The override is per-import row state and is never
        // persisted; nothing in RecalculatePayment touches it, so it survives a
        // Refresh exactly as a grid-edited treatment does.
        public bool? IsBulgarianOverride { get; set; }

        public bool CounterpartyIsBulgarian
        {
            get
            {
                return IsBulgarianOverride
                    ?? PurchaseCounterpartyOrigin.IsBulgarian(CounterpartyVAT);
            }
            // Setting from the grid checkbox records an override — including one
            // that agrees with the derived value, because "the user confirmed
            // this" and "nobody has looked" are different states and the tint
            // distinguishes them.
            set { IsBulgarianOverride = value; }
        }

        // Drives the grid tint: an overridden cell must not look derived.
        public bool CounterpartyOriginIsOverridden
        {
            get { return IsBulgarianOverride.HasValue; }
        }

        // ===== AMOUNTS (RAW) =====
        public string RawAmountNet { get; set; }
        public string RawAmountTax { get; set; }
        public string RawAmountTotal { get; set; }
        public string RawQuantity { get; set; }

        // ===== PARSED AMOUNTS (cached — see the class comment) =====
        private string _rawNetCache;   private decimal? _netCache;
        private string _rawTaxCache;   private decimal? _taxCache;
        private string _rawTotalCache; private decimal? _totalCache;
        private string _rawQtyCache;   private decimal? _qtyCache;

        public decimal? AmountNet
        {
            get
            {
                if (!ReferenceEquals(_rawNetCache, RawAmountNet))
                { _rawNetCache = RawAmountNet; _netCache = ParseNullable(RawAmountNet); }
                return _netCache;
            }
        }

        public decimal? AmountTax
        {
            get
            {
                if (!ReferenceEquals(_rawTaxCache, RawAmountTax))
                { _rawTaxCache = RawAmountTax; _taxCache = ParseNullable(RawAmountTax); }
                return _taxCache;
            }
        }

        public decimal? AmountTotal
        {
            get
            {
                if (!ReferenceEquals(_rawTotalCache, RawAmountTotal))
                { _rawTotalCache = RawAmountTotal; _totalCache = ParseNullable(RawAmountTotal); }
                return _totalCache;
            }
        }

        public decimal? Quantity
        {
            get
            {
                if (!ReferenceEquals(_rawQtyCache, RawQuantity))
                { _rawQtyCache = RawQuantity; _qtyCache = ParseNullable(RawQuantity); }
                return _qtyCache;
            }
        }

        // ===== ДДС ТРЕТИРАНЕ =====
        // Seeded from the client default on import, overridable per row. Never
        // null once RecalculatePayment has run — the fallback chain ends at the
        // static seed so a row can't reach the emitter without a treatment.
        public PurchaseTreatmentDefinition Treatment { get; private set; }

        // Which leg of the resolution chain set the current treatment. Both
        // false = the client default (or a manual assignment). They drive the
        // post-import summary only; the emitted file never reads them.
        public bool TreatmentFromSupplier { get; private set; }
        public bool TreatmentFromAmounts { get; private set; }

        // The ДДС rate this row actually carries — |ДДС| / |Без ДДС|. Null when
        // there is no base to divide by. Surfaced for diagnostics; the
        // classification itself compares MONEY, not this ratio.
        public decimal? EffectiveVatRate
        {
            get { return PurchaseTreatmentInference.EffectiveRate(AmountNet, AmountTax); }
        }

        public void SetTreatment(PurchaseTreatmentDefinition treatment)
        {
            TreatmentFromSupplier = false;
            TreatmentFromAmounts = false;
            Treatment = treatment;
        }

        // Settable twin for the grid's DataGridViewComboBoxColumn. Reading gives
        // the label; writing resolves it against the ACTIVE client's list (so a
        // renamed label still binds) and silently ignores an unknown value, which
        // leaves the combo in its missing-value state rather than rebinding to
        // the wrong treatment. Same contract as SourceContainer.DDSKeyDisplay.
        public string TreatmentDisplay
        {
            get { return Treatment == null ? null : Treatment.Label; }
            set
            {
                var client = PurchaseAppState.ActiveClient;
                PurchaseTreatmentDefinition def = null;

                if (client != null)
                    def = client.FindTreatment(value);

                if (def == null && !string.IsNullOrWhiteSpace(value))
                    def = PurchaseTreatments.All.Find(t =>
                        string.Equals(t.Label, value, StringComparison.OrdinalIgnoreCase));

                if (def != null) SetTreatment(def);
            }
        }

        // ===== PER-ROW ACCOUNTING (seeded from the matched definition, editable) =====
        // Дт — разходна/стокова сметка. One debit block per distinct
        // (ExpenseAccount + ExpenseSubAccount) within a document.
        public string ExpenseAccount { get; set; }
        public string ExpenseSubAccount { get; set; }

        // Кт — сметка на контрагента (401). Document-level: taken from the first
        // row of the group.
        public string PayableAccount { get; set; }
        public string PayableSubAccount { get; set; }

        // Каса (501) — credit side of the „в брой" second statement.
        public string CashAccount { get; set; }
        public string CashSubAccount { get; set; }

        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }
        public string CashOperationCode { get; set; }
        public string CashOperationName { get; set; }

        // Втора статия (в брой) — the OUTPUT GATE, not a description of the row.
        //
        // Seeded from the matched начин на плащане, then owned by whoever
        // ticks the grid cell. Nothing else consults it: the emitter writes the
        // cash statement if and only if this is true, so ticking one row is the
        // whole mechanism for „20 фактури, една платена в брой".
        //
        // Switching it ON PULLS THE CASH SIDE IN. Without that, ticking a row
        // whose начин на плащане is „Банков път" left Каса and both
        // cash-operation fields blank — three red cells and a blocked Generate —
        // and the only ways out were to invent a payment type or type the
        // accounts by hand. That is exactly the work this is meant to avoid, so
        // the setter fills them from the client's own cash-capable definition
        // („В брой" in the seed) the moment the switch goes on.
        //
        // What it does NOT do:
        //   * overwrite cash fields that already carry a value — a row that was
        //     ticked, edited, unticked and re-ticked keeps the user's accounts;
        //   * clear anything on the way OFF. The data staying put is the point:
        //     the flag forbids or allows the statement, it does not describe
        //     whether the row has a cash side.
        //
        // A client with no cash-capable definition at all fills nothing, and
        // strict validation tints the three cells — correct, because there is
        // genuinely nothing to book the payment against.
        private bool _hasSecondStatement;

        public bool HasSecondStatement
        {
            get { return _hasSecondStatement; }
            set
            {
                bool turningOn = value && !_hasSecondStatement;
                _hasSecondStatement = value;
                if (turningOn) FillCashSideFromClient();
            }
        }

        // The client's cash-capable начин на плащане — the one whose own
        // HasSecondStatement is set, which is where the Каса account and the
        // cash operation live. First match wins; a client with several has
        // already decided they are interchangeable for this purpose.
        private void FillCashSideFromClient()
        {
            var client = PurchaseAppState.ActiveClient;
            if (client == null) return;

            PurchasePaymentDefinition source = null;
            foreach (var d in client.PaymentDefinitions)
                if (d != null && d.HasSecondStatement) { source = d; break; }

            // Nothing pre-armed: settle for any definition that at least names a
            // Каса account, which is the field with no sensible fallback.
            if (source == null)
                foreach (var d in client.PaymentDefinitions)
                    if (d != null && !string.IsNullOrWhiteSpace(d.CashAccount)) { source = d; break; }

            if (source == null) return;

            if (string.IsNullOrWhiteSpace(CashAccount)) CashAccount = source.CashAccount;
            if (string.IsNullOrWhiteSpace(CashSubAccount)) CashSubAccount = source.CashSubAccount;
            if (string.IsNullOrWhiteSpace(CashOperationCode)) CashOperationCode = source.CashOperationCode;
            if (string.IsNullOrWhiteSpace(CashOperationName)) CashOperationName = source.CashOperationName;
        }

        // Счетоводна папка — Row 1 field 7. Seeded from the client, editable
        // per row and via the toolbar setter, exactly as on the sales side.
        public decimal FolderId { get; set; }

        // ===== PAYMENT MATCH =====
        public PurchasePaymentDefinition Payment { get; private set; }
        public bool PaymentMatched { get { return Payment != null; } }
        public string PaymentKey { get { return Payment == null ? null : Payment.Name; } }

        // Seed every per-row accounting field from the client's dictionary entry
        // matched on the raw payment string, then apply the default ДДС
        // третиране. Any prior user edits in the grid are discarded — same
        // contract (and same caveat) as SourceContainer.RecalculatePayment.
        public void RecalculatePayment()
        {
            var client = PurchaseAppState.ActiveClient;

            Payment = PurchasePaymentTranslator.Translate(RawPaymentType, client);

            if (Payment != null)
            {
                ExpenseAccount     = Payment.ExpenseAccount;
                ExpenseSubAccount  = Payment.ExpenseSubAccount;
                PayableAccount     = Payment.PayableAccount;
                PayableSubAccount  = Payment.PayableSubAccount;
                CashAccount        = Payment.CashAccount;
                CashSubAccount     = Payment.CashSubAccount;
                MainOperationCode  = Payment.MainOperationCode;
                MainOperationName  = Payment.MainOperationName;
                CashOperationCode  = Payment.CashOperationCode;
                CashOperationName  = Payment.CashOperationName;
                // Field, not property: re-seeding is not a user tick, and the
                // cash fields it would pull are being assigned right above from
                // this very definition.
                _hasSecondStatement = Payment.HasSecondStatement;
            }
            else
            {
                ExpenseAccount = ExpenseSubAccount = null;
                PayableAccount = PayableSubAccount = null;
                CashAccount = CashSubAccount = null;
                MainOperationCode = MainOperationName = null;
                CashOperationCode = CashOperationName = null;
                _hasSecondStatement = false;
            }

            // ===== ДДС третиране — resolution order =====
            //
            //   1. an explicit assignment (grid edit / mass setter) — never
            //      overwritten, which is what the `Treatment == null` guard buys;
            //   2. the client's per-supplier dictionary — EXPLICIT knowledge about
            //      this counterparty, so it beats the amounts (the 2% insurance
            //      premium that is really чл.47 освободена, not частичен кредит);
            //   3. the amounts themselves (PurchaseTreatmentInference);
            //   4. the client default, when nothing above could decide.
            if (Treatment == null)
            {
                TreatmentFromSupplier = false;
                TreatmentFromAmounts = false;

                PurchaseTreatmentDefinition resolved = client != null
                    ? client.FindSupplierTreatment(CounterpartyEIK, CounterpartyVAT)
                    : null;
                if (resolved != null) TreatmentFromSupplier = true;

                if (resolved == null && client != null && client.InferTreatmentFromAmounts)
                {
                    resolved = PurchaseTreatmentInference.Infer(AmountNet, AmountTax, client);
                    if (resolved != null) TreatmentFromAmounts = true;
                }

                Treatment = resolved
                            ?? (client != null ? client.DefaultTreatment : PurchaseTreatments.Default);
            }

            FolderId = client != null ? client.FolderId : 0m;
        }

        // ===== DERIVED AMOUNTS (VBA Obj_Inv_Row.Define_Row_DDS_Case) =====
        // A "без данъчен кредит" row books the GROSS to the expense account and
        // contributes no tax — the input VAT is part of the cost, not a
        // receivable. Every other treatment splits net / tax / gross normally.
        // Missing amounts read as 0 so a half-filled row can't throw here; strict
        // validation is what stops it reaching Generate.
        public decimal Foundation
        {
            get
            {
                if (Treatment != null && Treatment.BooksGross)
                    return AmountTotal ?? 0m;
                return AmountNet ?? 0m;
            }
        }

        public decimal Tax
        {
            get
            {
                if (Treatment != null && Treatment.BooksGross) return 0m;
                return AmountTax ?? 0m;
            }
        }

        public decimal Total { get { return AmountTotal ?? 0m; } }
        public decimal Qty { get { return Quantity ?? 0m; } }

        // A row with no money on it at all — база, ДДС and общо all zero or blank.
        //
        // The VBA calls this `Internal_Valid_Row = False`
        // (Obj_Inv_Row: „If Item_Amt_DDS = 0 And Item_Amt_Gross = 0 And
        // Item_Amt_Net = 0") and the free OCR lane calls it `IsValueRow`
        // (AiPurchaseLine). Both EXCLUDE such rows when deciding whether a
        // document is homogeneous, and this side has to do the same: the
        // amount-based inference sends a 0/0 row to „Без данъчен кредит"
        // (PurchaseTreatmentInference.Infer returns IdNoCredit before the
        // zero-net guard), so one stray blank line on an otherwise ordinary 20%
        // invoice used to drag the whole document into the mixed branch and emit
        // STTV 9 instead of 0.
        //
        // Quantity deliberately does NOT count — the VBA test is on the three
        // amounts only, and a quantity-carrying zero-value line still aggregates.
        public bool IsValueRow
        {
            get
            {
                return (AmountNet ?? 0m) != 0m
                    || (AmountTax ?? 0m) != 0m
                    || (AmountTotal ?? 0m) != 0m;
            }
        }

        // ===== DIARY AGGREGATORS (POK fields 9..13) =====
        // The treatment's bucket decides which pair of diary slots this row feeds.
        public decimal DiaryNoCredit
        {
            get { return Bucket == PurchaseDiaryBucket.NoCredit ? Foundation : 0m; }
        }

        public decimal DiaryFullNet
        {
            get { return Bucket == PurchaseDiaryBucket.Full ? Foundation : 0m; }
        }

        public decimal DiaryFullVat
        {
            get { return Bucket == PurchaseDiaryBucket.Full ? Tax : 0m; }
        }

        public decimal DiaryPartNet
        {
            get { return Bucket == PurchaseDiaryBucket.Partial ? Foundation : 0m; }
        }

        public decimal DiaryPartVat
        {
            get { return Bucket == PurchaseDiaryBucket.Partial ? Tax : 0m; }
        }

        private PurchaseDiaryBucket Bucket
        {
            get { return Treatment == null ? PurchaseDiaryBucket.None : Treatment.Bucket; }
        }

        // ===== GROUPING =====
        // Documents are keyed on (№ документ + ЕИК). Both are normalised so a
        // stray case or spacing difference doesn't split one invoice in two.
        // Rows missing a doc number fall back to their own identity, which keeps
        // them separate rather than silently merging every blank-numbered row.
        public string DocumentKey
        {
            get
            {
                string id = (DocID ?? "").Trim().ToUpperInvariant();
                string eik = (CounterpartyEIK ?? "").Trim().ToUpperInvariant();
                if (id.Length == 0) return "row:" + GetHashCode().ToString();
                return id + "|" + eik;
            }
        }

        private static decimal? ParseNullable(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            return CoreParser.SecureDecimal(input);
        }
    }
}
