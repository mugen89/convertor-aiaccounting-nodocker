using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // One purchase document (all lines sharing a column-A index).
    //
    // Debit side = the col-K accounts (expense/goods), one block per distinct
    // (K + analytic M), each carrying its Σ net + Σ quantity, plus a single D4531
    // input-VAT block for the document's Σ tax. Credit side = ONE payable account
    // (col AI, e.g. 401) carrying the Σ gross. This is the mirror of the sales
    // statement (1 debit vs N credits).
    // Implements IPurchaseEmitDocument so the shared PurchaseFileEmitter writes
    // this lane's file. Every member the contract asks for already existed under
    // exactly these names; only EmitAccounts (a typed view over Accounts) and
    // K8a (previously a hardcoded empty field inside the generator) are added
    // below, both behaviour-preserving.
    public class AiPurchaseDocument : SchetiSalesConvertor.Purchases.IPurchaseEmitDocument
    {
        // ===== HEADER (repeats across lines) =====
        public string DocumentIndex { get; set; }   // A
        public string DocCode { get; set; }          // C (Scheti doctype code)
        public string DocNumber { get; set; }        // D
        // Web, 2026-12-03: D as it came when it had Greek letters (DocNumber
        // carries them in Latin) — the header line's, like DocNumber. Null otherwise.
        public string DocNumberGreek { get; set; }
        public string RawDocDate { get; set; }       // E
        public string TaxPeriod { get; set; }        // H
        public string SupplierVat { get; set; }      // J

        // Set for every document of the FOREIGN export (AiForeignPurchaseParser).
        public bool ForeignLayout { get; set; }

        // The ordinary OCR lane has no БГ/чужд override: null = let the emitter
        // derive, a no-op there because PurchaseEmitOptions.ForeignHeaderOnly
        // is off. The foreign export is foreign by definition — false, so the
        // emitter truncates EVERY document, whatever its ДДС № looks like
        // (placeholders like 999999999999999Antro included).
        public bool? IsBulgarianOverride { get { return ForeignLayout ? false : (bool?)null; } }

        // No stamped accounting date on this lane — the OCR file carries a
        // данъчен период (col H) and the date is derived from it. Present
        // only to satisfy IPurchaseEmitDocument.
        public string RawAccountingDate { get { return null; } }
        public string Payment { get; set; }          // AH
        public string PayableAccount { get; set; }   // AI (credit)
        public string CashAccount { get; set; }      // AJ
        public string CashOpCode { get; set; }       // AM
        public string FolderCode { get; set; }       // AP
        public string Comment { get; set; }          // AO

        private string _supplierName;
        public string SupplierName                    // I — VBA UCase(CounterParty_Name)
        {
            get { return _supplierName; }
            set { _supplierName = value == null ? null : value.ToUpperInvariant(); }
        }

        public List<AiPurchaseLine> Lines { get; } = new List<AiPurchaseLine>();
        public List<AiPurchaseAccount> Accounts { get; } = new List<AiPurchaseAccount>();

        // Typed view over Accounts for the shared emitter. Same instances, same
        // order — the emitter only reads AccountCode / SubAccount / Net / Quantity.
        public IEnumerable<SchetiSalesConvertor.Purchases.IPurchaseEmitAccount> EmitAccounts
        {
            get { return Accounts; }
        }

        // Reverse charge (чл.163а) is not derivable from this lane's OCR export,
        // so the K8a field stays empty here — exactly what the generator emitted
        // before the field became part of the shared contract. The licensed
        // purchases module drives it from the row's ДДС третиране.
        public string K8a { get { return ""; } }
        private readonly Dictionary<string, AiPurchaseAccount> _byKey = new Dictionary<string, AiPurchaseAccount>();

        // ===== AGGREGATES =====
        public decimal SumNet { get; private set; }
        public decimal SumTax { get; private set; }
        public decimal SumGross { get; private set; }
        public decimal SumQty { get; private set; }

        public decimal AggrNoCredit { get; private set; }
        public decimal AggrFullNet { get; private set; }
        public decimal AggrFullVat { get; private set; }
        public decimal AggrPartNet { get; private set; }
        public decimal AggrPartVat { get; private set; }

        // ===== CURRENCY (foreign export, „Валутни операции") =====
        // The invoice currency of the lines (col U), upper-case — "EUR" for EUR
        // in any spelling or for a blank cell, as the parser reads the amounts.
        // Null when the lines disagree (MixedCurrency). SumCurrency = Σ col Z,
        // the document's total in that currency. Set by ResolveCurrency and read
        // only on the foreign export (IsForeignCurrency); on the ordinary one
        // the web lane works the currency out — Conversion below.
        public string Currency { get; private set; }
        public bool MixedCurrency { get; private set; }
        public decimal SumCurrency { get; private set; }

        // A document of the foreign export in ONE currency that is not EUR —
        // what „Вид Доставчик" books with its amount in that currency.
        public bool IsForeignCurrency =>
            ForeignLayout && !MixedCurrency && Currency != null && Currency != "EUR";

        // IPurchaseEmitDocument: Σ Z for such a document, null otherwise. Read
        // only when PurchaseEmitOptions.CurrencyOperations is on.
        public decimal? CurrencyAmount => IsForeignCurrency ? SumCurrency : (decimal?)null;

        // Set by AiPurchaseValidator when „Вид Доставчик" is on and this
        // document is (or partly is) in a currency other than EUR: then every
        // line needs its Z, and conflicting U cells are tinted in the editor.
        public bool CurrencyChecked { get; set; }

        // ===== INTO EURO (ordinary export — web, 2026-12-15) =====
        // The ordinary export has the amounts in the invoice's own currency
        // (col T) and, unlike the foreign one, no total in euro. After every
        // validation the web lane works out the document's currency and the rate
        // it takes (Web/AiPurchases/AiPurchasesCurrency); the file is written
        // through AiPurchaseEuroDocument, which does the dividing. The amounts
        // of this class stay as the export has them. Null on the foreign export
        // and wherever the web lane is not involved — then nothing is converted.
        public AiAccountingCurrency Conversion { get; set; }

        // „Курс към дата…": the day the user picked for the rate; null = the
        // document date. Survives edits and new checks, not a new file.
        public DateTime? RateDate { get; set; }

        // The problem is in col T itself — the lines name different currencies
        // or an unknown one: the editor paints those cells. Set with Conversion.
        public bool CurrencyCellsWrong { get; set; }

        // ===== DERIVED (set by Resolve) =====
        public string MainOperationCode { get; private set; }
        public string MainOperationName { get; private set; }

        // ===== OPERATION-NAME OVERRIDE (operations editor) =====
        // The user may override ONLY the operation NAME string that becomes Row 3
        // VidStock — the operation CODE (col AK, Row 2) is never touched here,
        // because the code is the INTERNAL software op code and the name is the
        // GOVERNMENT-facing diary string (they are decoupled). Output-only; the
        // override survives ResolveMainOperation (re-applied every time).
        //   ResolvedOperationName = the name derived from the data (biggest-net
        //   account), before any override; MainOperationName = the effective name.
        //
        // A MISSING code (or name) is a different problem and is fixed in the
        // FIX-ISSUES editor, which writes the real cells — see
        // AiPurchaseReviewForm's document-level operation setter.
        public string ResolvedOperationName { get; private set; }
        public string OperationNameOverride { get; private set; }
        public bool HasOperationOverride => OperationNameOverride != null;

        // Government/etalon cap on the operation name field. Enforced on output
        // (AiPurchaseOutput.CapOperationName) AND input (editor box + setter).
        public const int OperationNameMaxLength = 30;

        // Set (non-blank) or clear (null/blank) the override; strips "|" (BMScety
        // separator) and truncates to the cap, then re-applies. Idempotent.
        public void SetOperationNameOverride(string name)
        {
            string clean = name == null ? null : name.Replace("|", "").Trim();
            if (clean != null && clean.Length > OperationNameMaxLength)
                clean = clean.Substring(0, OperationNameMaxLength);
            OperationNameOverride = string.IsNullOrEmpty(clean) ? null : clean;
            ApplyOperationOverride();
        }

        private void ApplyOperationOverride()
        {
            MainOperationName = OperationNameOverride ?? ResolvedOperationName;
        }
        public string DdsVid { get; private set; }          // Row 3 col 5
        public int DiaryIndex { get; private set; }         // STTV col 4 (0 normal / 9 special)
        public bool DdsAccountExists { get; private set; }  // emit D4531?
        public bool DifferentBase { get; private set; }     // Row 3 DiffDO "T"
        // False for "без ДДС дневник" documents (col AG = "Да"): the POK diary
        // (Row 3) AND the STTV row are BOTH omitted from the export. Set by
        // ResolveDiary from NoDiaryFlag; Row 1 / Row 2 / cash settlement are
        // unaffected. See NoDiaryFlag.
        public bool EmitRow3 { get; private set; } = true;
        // Same gate for the STTV row — a "без ДДС дневник" document writes
        // neither POK nor STTV (only Row 1, Row 2 and the cash settlement).
        public bool EmitSttv => EmitRow3;

        // "без ДДС дневник" flag (col AG). True when ANY line carries "Да"
        // (case-insensitive) — we over-protect for multi-line documents where the
        // OCR may stamp the flag on only one line (typically the first). Such a
        // document does not enter the purchases VAT diary, so it emits NEITHER
        // Row 3 (POK) NOR the STTV row.
        public bool NoDiaryFlag
        {
            get
            {
                foreach (var l in Lines)
                {
                    string v = AiAccParse.Norm(l.RawNoDiary);
                    if (v != null && v.Trim().Equals("да", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
        }

        public bool IsCash =>
            AiAccParse.Norm(Payment) != null &&
            AiAccParse.Norm(Payment).IndexOf("брой", StringComparison.OrdinalIgnoreCase) >= 0;

        // ===== VALIDATION =====
        // Human-readable problems found by AiPurchaseValidator (missing accounts /
        // folder / operation, etc.). De-duplicated. Drives review-grid tinting and
        // the export warning.
        public List<string> Issues { get; } = new List<string>();
        public bool HasIssues => Issues.Count > 0;

        // Set by AiPurchaseValidator when this document shares its (code + number +
        // EIK) key with another. Drives duplicate-key cell tinting in the editor.
        public bool IsDuplicate { get; set; }

        // Set by AiPurchaseValidator when the tax period (col H) is an earlier month
        // than the document date, so the accounting date can't be derived without
        // changing month. Only evaluated when the accounting date is NOT forced to
        // the document date (the hub's «Сч. дата = дата на документа» toggle off).
        public bool HasDateViolation { get; set; }

        public void AddIssue(string message)
        {
            if (!string.IsNullOrEmpty(message) && !Issues.Contains(message))
                Issues.Add(message);
        }

        public void ResetValidation()
        {
            Issues.Clear();
            IsDuplicate = false;
            HasDateViolation = false;
            CurrencyChecked = false;
            CurrencyCellsWrong = false;
        }

        // A cell the fix editor should paint red: a critical column left empty.
        // Mirrors the validator's critical set, resolved per line so flash-fill and
        // paste can target exactly the offending cells:
        //   • K (Дт сметка), AP (папка) — always required, per value line;
        //   • AI (Кт сметка) — the single payable;
        //   • AK/AL (операция) — only when the document's resolved op is missing
        //     (a present main-account op clears the flag on every line);
        //   • AJ/AM (каса/операция брой) — only for cash documents.
        //
        // Foreign layout: the total (the EUR amount) is required; the operation
        // NAME and the cash columns are not — a foreign document stops after
        // Row 2, so neither the diary string nor the cash settlement is written.
        // With „Валутни операции" a non-EUR document also needs Z (the amount
        // in the currency) on every line.
        public bool IsMissingCell(int sourceRow, int src)
        {
            var line = FindLine(sourceRow);
            if (line == null) return false;
            if (AiAccParse.Norm(line.RawCell(src)) != null) return false; // non-empty → fine

            switch (src)
            {
                case AiPurchaseColumns.AcctCode:
                case AiPurchaseColumns.PayableAccount:
                case AiPurchaseColumns.FolderCode:
                    return true;
                case AiPurchaseColumns.SellerTotal:
                    return ForeignLayout;
                case AiPurchaseColumns.CurrencyTotal:
                    return CurrencyChecked;
                case AiPurchaseColumns.OperationCode:
                    return AiAccParse.Norm(MainOperationCode) == null;
                case AiPurchaseColumns.OperationName:
                    return !ForeignLayout && AiAccParse.Norm(ResolvedOperationName) == null;
                case AiPurchaseColumns.CashAccount:
                case AiPurchaseColumns.CashOpCode:
                    return !ForeignLayout && IsCash;
                default:
                    return false;
            }
        }

        // A cell the editor should paint as an accounting-date violation: the
        // document date (E) and the tax period (H), on every line, when this
        // document has a month violation. The user fixes either column (or re-checks
        // «Сч. дата = дата на документа» to ignore and post on the document date).
        // With „Валутни операции", a document whose lines name different
        // currencies has its U cells painted the same way — and so has a
        // document of the ordinary export its T cells (CurrencyCellsWrong).
        public bool IsViolationCell(int sourceRow, int src)
        {
            if (HasDateViolation && (src == AiPurchaseColumns.DocDate || src == AiPurchaseColumns.TaxPeriod))
                return true;
            return src == AiPurchaseColumns.Currency && (CurrencyCellsWrong || (CurrencyChecked && MixedCurrency));
        }

        public AiPurchaseLine FindLine(int sourceRow)
        {
            foreach (var l in Lines)
                if (l.SourceRow == sourceRow) return l;
            return null;
        }

        public void AddLine(AiPurchaseLine line)
        {
            Lines.Add(line);
            Fold(line);
        }

        // Fold one line into the account buckets + aggregates. Split out of AddLine
        // so Recompute can re-run it over the (edited) line list without re-adding.
        private void Fold(AiPurchaseLine line)
        {
            string acctCode = AiAccParse.Norm(line.AcctCode);
            string sub = AiAccParse.Norm(line.AnalyticCode);
            string key = (acctCode ?? "") + "|" + (sub ?? "");

            AiPurchaseAccount acc;
            if (!_byKey.TryGetValue(key, out acc))
            {
                acc = new AiPurchaseAccount { AccountCode = acctCode, SubAccount = sub };
                _byKey[key] = acc;
                Accounts.Add(acc);
            }
            acc.Observe(line.Foundation, line.Tax, line.Total, line.Quantity,
                        AiAccParse.Norm(line.OperationCode), AiAccParse.Norm(line.OperationName));

            SumNet += line.Foundation;
            SumTax += line.Tax;
            SumGross += line.Total;
            SumQty += line.Quantity;

            AggrNoCredit += line.NoCredit;
            AggrFullNet += line.FullNet;
            AggrFullVat += line.FullVat;
            AggrPartNet += line.PartNet;
            AggrPartVat += line.PartVat;
        }

        // Copy the repeating document-level fields off a representative line
        // (the first). Single source of truth shared by the parser and Recompute,
        // so an edit to a header column on line 1 propagates to the document.
        public void ApplyHeader(AiPurchaseLine line)
        {
            DocumentIndex  = AiAccParse.Norm(line.GroupIndex);
            DocCode        = line.DocCode;
            DocNumber      = line.DocNumber;
            DocNumberGreek = line.DocNumberGreek;   // web, 2026-12-03
            RawDocDate     = line.RawDocDate;
            TaxPeriod      = line.TaxPeriod;
            SupplierName   = line.SupplierName;
            SupplierVat    = line.SupplierVat;
            Payment        = line.Payment;
            PayableAccount = line.PayableAccount;
            CashAccount    = line.CashAccount;
            CashOpCode     = line.CashOpCode;
            FolderCode     = line.FolderCode;
            Comment        = line.Comment;
        }

        // Rebuild the whole document from its (edited) Lines: re-derive the header,
        // clear + re-fold the account buckets and aggregates, then re-resolve the
        // main operation + diary coefficients. The operation-name override survives
        // (ResolveMainOperation re-applies it). Used by the fix editor after edits.
        public void Recompute()
        {
            Accounts.Clear();
            _byKey.Clear();
            SumNet = SumTax = SumGross = SumQty = 0m;
            AggrNoCredit = AggrFullNet = AggrFullVat = AggrPartNet = AggrPartVat = 0m;

            if (Lines.Count > 0) ApplyHeader(Lines[0]);

            foreach (var line in Lines) Fold(line);
            ResolveMainOperation();
        }

        // Promote the biggest-net account's operation and derive the diary
        // coefficients (DDSVid / STTV index / 4531 existence / DiffDO).
        public void ResolveMainOperation()
        {
            AiPurchaseAccount big = null;
            foreach (var a in Accounts)
                if (big == null || a.Net > big.Net) big = a;

            MainOperationCode = big?.OperationCode;
            ResolvedOperationName = big?.OperationName;
            ApplyOperationOverride(); // keep a user override across re-resolve

            ResolveDiary();
            ResolveCurrency();
        }

        // The document's currency and its Σ Z. Runs after the parse and after
        // every editor edit (both end in ResolveMainOperation), so a corrected U
        // or Z cell is picked up like any other.
        private void ResolveCurrency()
        {
            string currency = null;
            bool mixed = false;
            decimal sum = 0m;
            for (int i = 0; i < Lines.Count; i++)
            {
                sum += Lines[i].CurrencyTotal;
                string c = CurrencyCode(Lines[i].Currency);
                if (i == 0) currency = c;
                else if (!string.Equals(currency, c, StringComparison.Ordinal)) mixed = true;
            }
            Currency = mixed ? null : currency;
            MixedCurrency = mixed;
            SumCurrency = sum;
        }

        // "EUR" for EUR in any spelling the export uses, or for a blank cell;
        // otherwise the code upper-cased ("usd" → "USD").
        public static string CurrencyCode(string raw)
        {
            string c = AiAccParse.Norm(raw);
            if (AiForeignPurchaseParser.IsEuro(c)) return "EUR";
            return c.ToUpperInvariant();
        }

        // Homogeneous documents map cleanly; mixed/reverse cases fall back to a
        // single "other" outcome (DDSVid 3, STTV 9) — a placeholder until we have
        // confirmed mixed / reverse-charge sample data (this is the "dynamic
        // analytics" area the VBA patched heavily). All-zero rows are excluded
        // from the case set (they still count toward quantity in AddLine).
        private void ResolveDiary()
        {
            // "без ДДС дневник" (col AG = "Да") documents skip Row 3 + STTV.
            // The DDSVid / DiaryIndex below are still computed (harmless) but not
            // emitted while EmitRow3 is false.
            EmitRow3 = !NoDiaryFlag;

            var cases = new HashSet<int>();
            foreach (var l in Lines)
                if (l.IsValueRow) cases.Add(l.RowCase);
            if (cases.Count == 0) cases.Add(-1);

            if (cases.Count == 1 && cases.Contains(1))       // всички — пълен кредит
            {
                DdsVid = "1"; DiaryIndex = 0; DdsAccountExists = true; DifferentBase = false;
            }
            else if (cases.Count == 1 && cases.Contains(2))  // всички — частичен кредит
            {
                DdsVid = "2"; DiaryIndex = 0; DdsAccountExists = true; DifferentBase = false;
            }
            else if (cases.Count == 1 && cases.Contains(0))  // всички — без кредит
            {
                DdsVid = "0"; DiaryIndex = 9; DdsAccountExists = false; DifferentBase = false;
            }
            else                                             // смесен / друг (provisional)
            {
                DdsVid = "3"; DiaryIndex = 9;
                DdsAccountExists = Math.Abs(AggrFullVat) + Math.Abs(AggrPartVat) > 0m;
                DifferentBase = true;
            }
        }
    }
}
