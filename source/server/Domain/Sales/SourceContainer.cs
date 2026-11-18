//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
//using System.Threading.Tasks;

namespace SchetiSalesConvertor
{
    
    using System;


        public class SourceContainer
        {
            // ===== NON-MANDATORY =====
            public string Country { get; set; }
            public string Product { get; set; }
            public string Reference { get; set; }
            public string Comment { get; set; }

            public string PaymentCurrency { get; set; }
            public decimal? ExchangeRate { get; set; }

            // Populated by the Фактуриране importer (column M). Free-text pointer
            // to a related document (not used in output yet).
            public string MiscRelatedDocument { get; set; }

            // Bank account string captured by the Фактуриране.BG importer.
            // Not used in output yet — held for future enrichment.
            public string IBAN { get; set; }

            // Location/object captured by the Microinvest Склад ПРО importer.
            // Not used in output yet — held for future enrichment.
            public string Subject_Location { get; set; }

            // Issuer (main entity) and issuer branch/office. Populated by the
            // BlackSeaSoftware importer from columns J and K respectively.
            // Not used in output yet — held for future enrichment.
            public string IssuerMain { get; set; }
            public string IssuerSub { get; set; }


            // ===== MANDATORY RAW INPUT =====
            public string DocTypeStr { get; set; }
            public int? DocTypeCode { get; set; }

            // Cached translator result. Invalidates whenever DocTypeStr is
            // reassigned (ReferenceEquals catches any setter call) or the
            // account's „Номенклатура документи" is replaced. The grid queries
            // DocumentType / DocumentTypeCode for every visible cell paint, so
            // memoising the lookup is a measurable win on large imports.
            private DocTypeMemo _documentType;

            public DocumentTypeDefinition DocumentType
            {
                get { return _documentType.Resolve(DocTypeStr); }
            }

            public string DocID { get; set; }

            public string RawDocDate { get; set; }   // keep RAW

            // Cached parsed DocDate. CoreParser.SecureDate is regex+culture-heavy;
            // the grid hits DocDate every CellFormatting call (directly for the
            // DocDate column, indirectly via AccountingDate's fallback and via
            // IsAccountingDateInvalid). Reference-comparing the raw string against
            // the cached key auto-invalidates whenever RawDocDate is reassigned.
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

            public string CounterpartyName { get; set; }
            public string CounterpartyEIK { get; set; }
            public string CounterpartyVAT { get; set; }

            public string RawPaymentType { get; set; }

            public string DocumentCurrency { get; set; } = "EUR";


            // ===== AMOUNTS (RAW) =====
            public string RawAmountNet { get; set; }
            public string RawAmountTax { get; set; }
            public string RawAmountTotal { get; set; }


            // ===== PARSED AMOUNTS =====
            // Cached decimals — same rationale as DocDate. ParseNullable hits
            // CoreParser.SecureDecimal (regex + culture). The grid reads these
            // for at least three visible columns per row per repaint.
            private string _rawAmountNetCache;
            private decimal? _amountNetCache;
            private string _rawAmountTaxCache;
            private decimal? _amountTaxCache;
            private string _rawAmountTotalCache;
            private decimal? _amountTotalCache;

            public decimal? AmountNet
            {
                get
                {
                    if (!ReferenceEquals(_rawAmountNetCache, RawAmountNet))
                    {
                        _rawAmountNetCache = RawAmountNet;
                        _amountNetCache = ParseNullable(RawAmountNet);
                    }
                    return _amountNetCache;
                }
            }

            public decimal? AmountTax
            {
                get
                {
                    if (!ReferenceEquals(_rawAmountTaxCache, RawAmountTax))
                    {
                        _rawAmountTaxCache = RawAmountTax;
                        _amountTaxCache = ParseNullable(RawAmountTax);
                    }
                    return _amountTaxCache;
                }
            }

            public decimal? AmountTotal
            {
                get
                {
                    if (!ReferenceEquals(_rawAmountTotalCache, RawAmountTotal))
                    {
                        _rawAmountTotalCache = RawAmountTotal;
                        _amountTotalCache = ParseNullable(RawAmountTotal);
                    }
                    return _amountTotalCache;
                }
            }

            // „ДДС %" — display only, never written to the output. ДДС as a
            // percentage of the base, rounded to 2 decimals. A zero base is 0%
            // when there is no ДДС either, otherwise undefined (null).
            public decimal? VatRate
            {
                get
                {
                    decimal? net = AmountNet, tax = AmountTax;
                    if (net == null || tax == null) return null;
                    if (net.Value == 0m) return tax.Value == 0m ? 0m : (decimal?)null;
                    decimal rate = Math.Round(tax.Value / net.Value * 100m, 2, MidpointRounding.AwayFromZero);
                    // 19,99% / 20,01% and 8,99% / 9,01% read as the standard rate
                    foreach (decimal std in new[] { 20m, 9m })
                        if (Math.Abs(rate - std) <= 0.01m) return std;
                    return rate;
                }
            }

            // Which standard rate the amounts fit: 20, 9 or 0 — or null for
            // anything else (usually a mixed-rate document). Judged on the
            // amounts, not on VatRate: ДДС is rounded to the cent, so a small
            // invoice at 20% can read 20.11% and still be an ordinary one.
            public int? VatRateStandard
            {
                get
                {
                    decimal? net = AmountNet, tax = AmountTax;
                    if (net == null || tax == null) return null;
                    foreach (int rate in new[] { 20, 9, 0 })
                        if (Math.Abs(tax.Value - net.Value * rate / 100m) <= 0.01m) return rate;
                    return null;
                }
            }


            // ===== CALCULATION FLAGS (placeholder) =====
            public bool IsTotalCalculated { get; set; }
            public bool IsNetCalculated { get; set; }
            public bool IsTaxCalculated { get; set; }

            public decimal? TaxPercent { get; set; }
            public string DDSDiaryStr { get; set; }

            // ===== DDS DIARY =====
            public DDSDiaryDefinition DDSDiary { get; private set; }

            public void SetDDSDiary(DDSDiaryDefinition diary)
            {
                DDSDiary = diary;
            }

            // ===== DOCUMENT TYPE =====
            public int? DocumentTypeCode => DocumentType?.SchetiCode;

            // ===== DDS =====
            public string DDSKey => DDSDiary?.DiaryKey;

            // Settable twin used by the DataGridViewComboBoxColumn for per-row editing.
            // Reading returns the key string; writing looks up the definition and stores it.
            //
            // Lookup goes against the ACTIVE CLIENT's DDSDiaryPreferences (per-
            // client list, so user-renamed DiaryKeys resolve correctly) and
            // falls back to the static seed if no client is active. We deliberately
            // do not look across all clients — a row carrying a stale key from a
            // different client just doesn't resolve, and the grid combo will show
            // the missing-value state instead of silently rebinding to the wrong
            // diary.
            public string DDSKeyDisplay
            {
                get => DDSDiary?.DiaryKey;
                set
                {
                    var client = AppState.ActiveClient;
                    DDSDiaryDefinition def = null;
                    if (client != null && client.DDSDiaryPreferences != null)
                    {
                        foreach (var d in client.DDSDiaryPreferences)
                        {
                            if (d.DiaryKey == value) { def = d; break; }
                        }
                    }
                    if (def == null)
                        def = DDSDiaryDefinitions.All.Find(d => d.DiaryKey == value);
                    if (def != null) SetDDSDiary(def);
                }
            }

            // ===== CLIENT =====
            public string ClientName => Client?.Name;

            // ===== PAYMENT =====
            public string PaymentKey => Payment?.Name;

        // Per-row accounting fields. Seeded from Payment template by
        // RecalculatePayment(); user can override in the main grid.
        // OutputGenerator reads these, NOT Payment directly.
        public string DebitAccount { get; set; }
        public string DebitSubAccount { get; set; }
        public string CreditAccount { get; set; }
        public string CreditSubAccount { get; set; }
        public string CashAccount { get; set; }
        public string CashSubAccount { get; set; }

        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }
        public string CashOperationCode { get; set; }
        public string CashOperationStr { get; set; }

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

        // RESTORE ONLY — assigns the backing field and deliberately SKIPS the
        // property's FillCashSideFromClient side effect.
        //
        // Used by CheckpointStore when rebuilding a row from a saved snapshot.
        // Going through the property would be wrong there: turning the flag on
        // fills blank cash fields from the client's cash-capable definition,
        // so a row saved with the flag set but the Каса fields deliberately
        // empty would come back with values the user never entered. A restore
        // has to reproduce what was saved, not re-run the convenience.
        //
        // Callers are responsible for the ordering — see CheckpointStore's
        // restore sequence (RecalculatePayment first, then the stored
        // accounting fields, then this).
        internal void RestoreSecondStatementFlag(bool value)
        {
            _hasSecondStatement = value;
        }

        // The client's cash-capable начин на плащане — the one whose own
        // HasSecondStatement is set, which is where the Каса account and the
        // cash operation live. First match wins; a client with several has
        // already decided they are interchangeable for this purpose.
        private void FillCashSideFromClient()
        {
            var client = AppState.ActiveClient;
            if (client == null) return;

            PaymentDefinition source = null;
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
            if (string.IsNullOrWhiteSpace(CashOperationStr)) CashOperationStr = source.CashOperationStr;
        }

        // Drives row 3 column 6 in the output: true → "T", false → "F".
        // Editable per-row in the grid; mass-toggleable via Form1.btnApplyDiffBase.
        public bool Diff_Base_Bool { get; set; }

        // Row 3 field 8 — the чл.163а "8a" marker ("", "01" or "02").
        // Empty on every imported row; only ever set by hand, either in the
        // opt-in "8a" grid column or via Form1's 8a setter, and only for
        // clients whose ClientPreferences.Has8aTreatment is on. Setting it
        // rewrites the row's Row 3 amount slots — see Marker8a and
        // OutputGenerator.BuildProdColumns. Not persisted (no imported row is).
        //
        // The setter normalises, so "1" typed straight into the grid cell is
        // stored as "01" and the grid echoes the padded value back.
        private string _marker8a = SchetiSalesConvertor.Marker8a.None;
        public string Marker8a
        {
            get { return _marker8a; }
            set { _marker8a = SchetiSalesConvertor.Marker8a.Normalize(value); }
        }

        // Seeded from AppState.ActiveClient.FolderId; editable per row.
        // Decimal rather than int: the value is normally whole, but one client
        // numbers its folders fractionally (2,5). Formatting rules live in
        // CoreParser.FormatFolder — a whole value still prints as "5".
        public decimal FolderId { get; set; }

        // ===== ACCOUNTING DATE =====
        // Vestigial: kept as a settable property in case we ever need to
        // restore independent accounting-date behaviour. Per QA decision the
        // AccountingDate getter now ignores it and always mirrors DocDate.
        public string RawAccountingDate { get; set; }

            public bool PaymentMatched => Payment != null;
            public bool DocumentTypeMatched => DocumentType != null;

        // ===== Дата на осчетоводяване (accounting date) =====
        //
        // Null on every imported row: no importer maps it, so out of the box
        // AccountingDate still mirrors DocDate exactly as before. It is set
        // ONLY in bulk, from Form1's "Дата на осчетоводяване" dialog.
        //
        // Kept as a DateTime? rather than reusing the vestigial
        // RawAccountingDate string — the value comes from a date picker, never
        // from a file, so there is nothing to parse and no locale to guess.
        public DateTime? AccountingDateOverride { get; set; }

        // The accounting date that reaches the output file (Row 1 field 6).
        //
        // With no override this is DocDate, unchanged from the previous
        // locked-to-DocDate behaviour. With one, it is the chosen date —
        // CLAMPED so it can never fall before the document's own date:
        //
        //     AccountingDate = max(override, DocDate)
        //
        // The clamp lives in the GETTER, not at the point the user picks a
        // date, deliberately. Editing DocDate in the grid afterwards would
        // otherwise be able to push the document past its own accounting date
        // and silently reintroduce the very state this guards against. Here the
        // invariant re-derives on every read, so it simply cannot be violated —
        // and the grid shows the clamped value immediately.
        public DateTime? AccountingDate
        {
            get
            {
                var doc = DocDate;
                if (AccountingDateOverride == null) return doc;
                if (doc == null) return AccountingDateOverride;
                return AccountingDateOverride.Value < doc.Value
                    ? doc
                    : AccountingDateOverride;
            }
        }

        // True when the clamp above is actually doing something — i.e. the user
        // picked a date EARLIER than this row's document date, so the row keeps
        // its document date instead. Drives the preview count in
        // AccountingDateForm so the substitution is visible before it happens
        // rather than being discovered afterwards in the output.
        public bool IsAccountingDateClamped
        {
            get
            {
                return AccountingDateOverride != null
                    && DocDate != null
                    && AccountingDateOverride.Value < DocDate.Value;
            }
        }

        // Would the given candidate be clamped on THIS row? Same rule as above,
        // asked ahead of time — the dialog needs the count before committing.
        public bool WouldClampAccountingDate(DateTime candidate)
        {
            return DocDate != null && candidate < DocDate.Value;
        }


            // ===== ENRICHMENT =====
            private Client _client;

            public Client Client => AppState.ActiveClient;
            //{
            //    get
            //    {
            //        if (_client == null)
            //            _client = new Client(CounterpartyName, CounterpartyEIK, CounterpartyVAT);

            //        return _client;
            //    }
            //}

            public PaymentDefinition Payment { get; private set; }

        public void RecalculatePayment()
        {
            // 🔴 force full reset
            Payment = null;

            var result = Services.PaymentTranslator.Translate(RawPaymentType);

            Payment = result;

            // Seed per-row accounting fields from the matched template.
            // Any prior user overrides in the grid are discarded here.
            if (Payment != null)
            {
                DebitAccount       = Payment.DebitAccount;
                DebitSubAccount    = Payment.DebitSubAccount;
                CreditAccount      = Payment.CreditAccount;
                CreditSubAccount   = Payment.CreditSubAccount;
                CashAccount        = Payment.CashAccount;
                CashSubAccount     = Payment.CashSubAccount;
                MainOperationCode  = Payment.MainOperationCode;
                MainOperationName  = Payment.MainOperationName;
                CashOperationCode  = Payment.CashOperationCode;
                CashOperationStr   = Payment.CashOperationStr;
                // Field, not property: re-seeding is not a user tick, and the
                // cash fields it would pull are being assigned right above from
                // this very definition.
                _hasSecondStatement = Payment.HasSecondStatement;
            }
            else
            {
                DebitAccount       = null;
                DebitSubAccount    = null;
                CreditAccount      = null;
                CreditSubAccount   = null;
                CashAccount        = null;
                CashSubAccount     = null;
                MainOperationCode  = null;
                MainOperationName  = null;
                CashOperationCode  = null;
                CashOperationStr   = null;
                _hasSecondStatement = false;
            }

            FolderId = AppState.ActiveClient?.FolderId ?? 0m;
        }



        // ===== HELPERS =====
        private decimal? ParseNullable(string input)
            {
                if (string.IsNullOrWhiteSpace(input))
                    return null;

                return CoreParser.SecureDecimal(input);
            }
        }
    
}
