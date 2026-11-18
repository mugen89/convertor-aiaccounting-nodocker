using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // One distinct DEBIT account inside a document's Row 2 — the fold of every
    // row sharing an (ExpenseAccount + ExpenseSubAccount) pair.
    public class PurchaseDocumentAccount : IPurchaseEmitAccount
    {
        public string AccountCode { get; set; }
        public string SubAccount { get; set; }

        public decimal Net { get; private set; }
        public decimal Tax { get; private set; }
        public decimal Gross { get; private set; }
        public decimal Quantity { get; private set; }
        public int LineCount { get; private set; }

        // Operation captured on FIRST occurrence, matching AiPurchaseAccount.
        public string OperationCode { get; set; }
        public string OperationName { get; set; }

        public void Observe(PurchaseRow row)
        {
            Net += row.Foundation;
            Tax += row.Tax;
            Gross += row.Total;
            Quantity += row.Qty;
            LineCount++;

            if (string.IsNullOrEmpty(OperationCode) && !string.IsNullOrEmpty(row.MainOperationCode))
                OperationCode = row.MainOperationCode;
            if (string.IsNullOrEmpty(OperationName) && !string.IsNullOrEmpty(row.MainOperationName))
                OperationName = row.MainOperationName;
        }
    }

    // A purchase document assembled from one or more grid rows sharing a
    // DocumentKey (№ документ + ЕИК).
    //
    // Implements IPurchaseEmitDocument, so PurchaseFileEmitter writes it with the
    // very same code that writes the free OCR lane — see IPurchaseEmitDocument.
    //
    // The ДДС дневник outcome is DERIVED, never picked. The rules are the VBA's
    // (OBJ_Invoice.Set_General_Data) and match AiPurchaseDocument.ResolveDiary:
    // a homogeneous document maps straight from its single treatment; a mixed one
    // falls through to the "друг" outcome.
    public class PurchaseDocument : IPurchaseEmitDocument
    {
        public List<PurchaseRow> Rows { get; } = new List<PurchaseRow>();
        public List<PurchaseDocumentAccount> Accounts { get; } = new List<PurchaseDocumentAccount>();
        private readonly Dictionary<string, PurchaseDocumentAccount> _byKey =
            new Dictionary<string, PurchaseDocumentAccount>();

        // ===== HEADER (from the first row of the group) =====
        public string RawDocDate { get; private set; }
        public string TaxPeriod { get; private set; }
        public string RawAccountingDate { get; private set; }
        public string DocCode { get; private set; }
        public string DocNumber { get; private set; }
        public string SupplierVat { get; private set; }
        public bool? IsBulgarianOverride { get; private set; }
        public string SupplierName { get; private set; }
        public string FolderCode { get; private set; }
        public string PayableAccount { get; private set; }
        public string CashAccount { get; private set; }
        public string CashOpCode { get; private set; }
        public string Comment { get; private set; }
        public bool IsCash { get; private set; }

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

        // ===== DERIVED =====
        public string MainOperationCode { get; private set; }
        public string MainOperationName { get; private set; }
        public string DdsVid { get; private set; }
        public int DiaryIndex { get; private set; }
        public bool DdsAccountExists { get; private set; }
        public bool DifferentBase { get; private set; }
        public string K8a { get; private set; }
        public bool EmitRow3 { get; private set; }

        public IEnumerable<IPurchaseEmitAccount> EmitAccounts { get { return Accounts; } }

        public void AddRow(PurchaseRow row)
        {
            if (Rows.Count == 0) ApplyHeader(row);
            Rows.Add(row);
            Fold(row);
        }

        // Document-level fields come off the FIRST row of the group. A file that
        // repeats them on every line is the norm; a file that fills them only on
        // the first line also works. Contradictory values on later lines are
        // ignored here — the validator is what surfaces them.
        private void ApplyHeader(PurchaseRow row)
        {
            RawDocDate     = row.RawDocDate;
            TaxPeriod      = row.TaxPeriod;
            // Header field like every other one: off the FIRST row. The setter
            // writes the same date to every row of a document (it acts on grid
            // rows, and a document's rows are contiguous), so a disagreement
            // here is not a case a normal fold produces.
            RawAccountingDate = row.RawAccountingDate;
            DocCode        = row.DocumentTypeCode.HasValue
                             ? row.DocumentTypeCode.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                             : null;
            DocNumber      = row.DocID;
            SupplierVat    = row.CounterpartyVAT;
            // Document-level, off the first row, like every other header field.
            // Rows of one document share a counterparty by construction (the
            // grouping key includes the ЕИК), so a per-row disagreement is not a
            // case that can arise from a normal fold.
            IsBulgarianOverride = row.IsBulgarianOverride;
            SupplierName   = row.CounterpartyName;
            // Whole folders print as plain integers ("5"); a fractional one keeps
            // the file's comma decimal separator ("2,5") so it reads like every
            // other number in the export. The emitter's IntCode passes a
            // non-integral value straight through, so the comma must be applied
            // here rather than left to it.
            FolderCode     = CoreParser
                             .FormatFolder(row.FolderId, System.Globalization.CultureInfo.InvariantCulture)
                             .Replace(".", ",");
            PayableAccount = row.PayableAccount;
            CashAccount    = row.CashAccount;
            CashOpCode     = row.CashOperationCode;
            Comment        = row.Comment;
            IsCash         = row.HasSecondStatement;
        }

        private void Fold(PurchaseRow row)
        {
            string acct = Trimmed(row.ExpenseAccount);
            string sub = Trimmed(row.ExpenseSubAccount);
            string key = (acct ?? "") + "|" + (sub ?? "");

            PurchaseDocumentAccount acc;
            if (!_byKey.TryGetValue(key, out acc))
            {
                acc = new PurchaseDocumentAccount { AccountCode = acct, SubAccount = sub };
                _byKey[key] = acc;
                Accounts.Add(acc);
            }
            acc.Observe(row);

            SumNet   += row.Foundation;
            SumTax   += row.Tax;
            SumGross += row.Total;
            SumQty   += row.Qty;

            AggrNoCredit += row.DiaryNoCredit;
            AggrFullNet  += row.DiaryFullNet;
            AggrFullVat  += row.DiaryFullVat;
            AggrPartNet  += row.DiaryPartNet;
            AggrPartVat  += row.DiaryPartVat;
        }

        // Promote the biggest-net account's operation to the statement operation
        // (VBA Operations_Values_Setter sorts the accumulators by net descending
        // and takes the first with a valid operation; AiPurchaseDocument does the
        // same), then derive the diary outcome.
        public void Resolve()
        {
            PurchaseDocumentAccount big = null;
            foreach (var a in Accounts)
                if (big == null || a.Net > big.Net) big = a;

            MainOperationCode = big != null ? big.OperationCode : null;
            MainOperationName = big != null ? big.OperationName : null;

            // Fall back to any row that carries an operation — a document whose
            // biggest account happens to be the one with a blank operation should
            // still export rather than emit an empty op code.
            if (string.IsNullOrEmpty(MainOperationCode))
                foreach (var r in Rows)
                    if (!string.IsNullOrEmpty(r.MainOperationCode)) { MainOperationCode = r.MainOperationCode; break; }
            if (string.IsNullOrEmpty(MainOperationName))
                foreach (var r in Rows)
                    if (!string.IsNullOrEmpty(r.MainOperationName)) { MainOperationName = r.MainOperationName; break; }

            ResolveDiary();
        }

        // ===== Дневник outcome — transcribed from VBA OBJ_Invoice.Set_General_Data =====
        //
        // A document folds MANY grid rows into ONE diary line, so the per-row
        // treatments have to collapse into a single (DDSVid, STTV index, DiffDO,
        // K8a, 4531?) tuple. The VBA decides that in two halves — "simple" when
        // every row lands in the same bucket, "mixed" otherwise — and the halves
        // are NOT symmetric, which is why this is a transcription rather than a
        // tidy rule.
        //
        // Homogeneity is tested on ROW CASE, not on treatment identity — VBA
        // compares `Obj_Inv_Row.ROW_DDS_CASE`, which is derived from which bucket
        // carries value. That matters: „Без данъчен кредит" and „Необлагаема с
        // ДДС" are two treatments with ONE row case and identical outcome fields,
        // and testing identity would send such a document down the mixed branch
        // for no reason.
        //
        // Two deliberate departures from the VBA, both marked below:
        //   * the branch tests use the treatment's OUTCOME (bucket / K8a /
        //     EmitDiaryRows) instead of an equality against a specific enum
        //     member. The VBA's enum equalities leave holes — a document of all
        //     „Необлагаема" rows matches no branch at all and silently keeps
        //     whatever the initialiser left behind;
        //   * `DdsAccountExists` in the mixed branches follows "is there
        //     reclaimable VAT" rather than the VBA's hard False. With rows that
        //     book gross alongside rows that book net, dropping D4531 leaves
        //     Row 2's debits short by exactly the credit rows' tax and the
        //     statement does not balance. See Purchases_Module.md.
        private void ResolveDiary()
        {
            // Only rows that carry money take part in the homogeneity test —
            // VBA `Internal_Valid_Row`, free lane `IsValueRow`. See
            // PurchaseRow.IsValueRow for why this is load-bearing: without it a
            // single blank 0/0/0 line is inferred as „Без данъчен кредит" and
            // flips an ordinary all-20% invoice into the mixed branch, which
            // emits STTV 9 where both the VBA and the free lane emit 0.
            var treatments = new List<PurchaseTreatmentDefinition>();
            foreach (var r in Rows)
                if (r.Treatment != null && r.IsValueRow) treatments.Add(r.Treatment);

            // Every row valueless: fall back to the unfiltered set so an all-zero
            // document behaves exactly as it did before rather than losing its
            // treatment entirely. Such a document is a validation problem, not a
            // diary problem.
            if (treatments.Count == 0)
                foreach (var r in Rows)
                    if (r.Treatment != null) treatments.Add(r.Treatment);

            if (treatments.Count == 0)
            {
                // No treatment anywhere (rows never went through
                // RecalculatePayment). Emit nothing into the diary rather than
                // guessing — the validator flags the document.
                DdsVid = "0"; DiaryIndex = 0; DdsAccountExists = false;
                DifferentBase = false; K8a = ""; EmitRow3 = false;
                return;
            }

            var first = treatments[0];

            // VBA `simple_Case`: every row shares the first row's ROW_DDS_CASE.
            bool simple = true;
            foreach (var t in treatments)
                if (t.RowCase != first.RowCase) { simple = false; break; }

            // VBA `Different_base`: any row whose case is < 0 (nothing in any
            // bucket — reverse charge / out of diary), or any row carrying a
            // чл.163а marker. The marker itself is a property of the SUPPLY, so
            // the first non-empty one wins for the whole document.
            DifferentBase = false;
            K8a = "";
            foreach (var t in treatments)
            {
                if (t.RowCase < 0) DifferentBase = true;
                if (!string.IsNullOrEmpty(t.K8a))
                {
                    DifferentBase = true;
                    if (K8a.Length == 0) K8a = t.K8a;
                }
            }

            // VBA x / y / z, over the document aggregates.
            decimal x = Abs(AggrFullVat) + Abs(AggrPartVat);                    // → 4531?
            decimal y = Abs(AggrNoCredit) + Abs(AggrFullNet) + Abs(AggrFullVat)
                      + Abs(AggrPartNet) + Abs(AggrPartVat);                    // anything at all?
            decimal z = Abs(AggrFullNet) + Abs(AggrFullVat)
                      + Abs(AggrPartNet) + Abs(AggrPartVat);                    // anything creditable?

            EmitRow3 = true;

            if (simple)
            {
                if (first.RowCase == 1)              // всички редове — пълен кредит
                {
                    DiaryIndex = 0; DdsVid = "1";
                    DdsAccountExists = Math.Abs(SumTax) > 0m;
                    DifferentBase = false;
                }
                else if (first.RowCase == 2)         // всички редове — частичен кредит
                {
                    DiaryIndex = 0; DdsVid = "2";
                    DdsAccountExists = Math.Abs(SumTax) > 0m;
                    DifferentBase = false;
                }
                else if (first.Bucket == PurchaseDiaryBucket.NoCredit && AggrNoCredit != 0m)
                {
                    // Без данъчен кредит / Необлагаема, with value: the whole
                    // gross is declared in к.9 and there is no input VAT to book.
                    DiaryIndex = 9; DdsVid = "0"; DdsAccountExists = false;
                    DifferentBase = false;
                }
                else if (K8a.Length > 0)             // обратно начисляване чл.163а
                {
                    // Fills NO amount column — the ledger line exists purely to
                    // carry the marker. This is the зърно / отпадъци case.
                    //
                    // OPEN QUESTION — DiaryIndex on a PURE чл.163а document.
                    // Deferred by the user 2026-09-02 as an extremely rare case;
                    // DO NOT change it without a real accepted file. 9 is what
                    // the VBA writes (BT_Reverse_Sign_Case_01/02 →
                    // Purchases_Diary_Index = 9), so 9 is what we write. The
                    // unease is real though: unlike every other 9, this document
                    // produces a diary row with EVERY amount slot empty, so
                    // "the ledger line carries the VAT instead of the statement"
                    // — the justification for 9 everywhere else — does not
                    // actually hold here. 0 is the plausible alternative; 11
                    // („Отложен Д.К.") is the tempting one and the VBA
                    // contradicts it. See Purchases_Module.md, „OPEN — STTV for
                    // a PURE чл.163а (K8a) document".
                    //
                    // The MIXED branch below is NOT affected — 9 there is
                    // confirmed correct.
                    DiaryIndex = 9; DdsVid = "3"; DdsAccountExists = false;
                }
                else if (!first.EmitDiaryRows
                         || (first.Bucket == PurchaseDiaryBucket.NoCredit && DifferentBase))
                {
                    // „Не влиза в дневник покупки", and the odd no-credit
                    // document that has nothing to declare. No POK row at all.
                    DiaryIndex = 0; DdsVid = "0"; DdsAccountExists = false;
                    DifferentBase = false;
                    EmitRow3 = false;
                }
                else
                {
                    // Nothing above matched — where the VBA falls through and
                    // keeps stale state. Inherit the treatment's own outcome,
                    // which is what a homogeneous document means by definition.
                    DiaryIndex = first.DiaryIndex;
                    DdsVid = first.DdsVid;
                    DdsAccountExists = first.DdsAccountExists && Math.Abs(SumTax) > 0m;
                    EmitRow3 = first.EmitDiaryRows;
                }

                return;
            }

            // ===== MIXED =====
            // The everyday case this exists for: покупка + транспорт on one
            // invoice, two treatments in the detail, ONE line in the ledger.
            DiaryIndex = 9;

            if (y == 0m)
            {
                // Nothing in any bucket. Normally means the document is entirely
                // reverse-charge, which still has to be declared — hence the K8a
                // test: with a marker the line stays (зърнени култури), without
                // one there is nothing to say and the row is dropped.
                DdsVid = "3";
                DifferentBase = true;
                DdsAccountExists = false;
                if (K8a.Length == 0) EmitRow3 = false;
            }
            else if (z > 0m)
            {
                // Some rows carry creditable amounts, some don't. VBA: DDS_VID 0.
                DdsVid = "0";
                DdsAccountExists = x > 0m;   // departure — see the class comment
            }
            else
            {
                // Only no-credit amounts, but the rows disagree on case (one is
                // out of the diary / reverse charge).
                DdsVid = "3";
                DdsAccountExists = x > 0m;
            }
        }

        private static decimal Abs(decimal v) { return v < 0 ? -v : v; }

        // Account codes and analytics go through the same normalizer the OCR lane
        // uses, NOT a plain Trim(). Two reasons:
        //   * "-" is a widespread "not applicable" sentinel in the spreadsheets
        //     clients send. Trimmed it survives and lands in the file as a real
        //     analytic ("D304|-|…"), which Счетоводство+ then rejects.
        //   * Norm also strips "|", so a stray separator in a source cell can't
        //     break the row structure.
        // A value that norms away becomes null → the block emits an empty sub,
        // and a null ACCOUNT is caught by the grid's strict validation before
        // Generate (PurchaseForm.IsBlank uses the same normalizer).
        private static string Trimmed(string s)
        {
            return AiAccounting.AiAccParse.Norm(s);
        }
    }
}
