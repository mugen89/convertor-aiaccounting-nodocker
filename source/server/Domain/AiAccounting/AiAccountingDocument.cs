using System.Collections.Generic;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // One document (invoice) = all line rows sharing the same column-A index.
    //
    // Document-level fields are taken from the document's first line (they
    // repeat across every line). Lines fold into Accounts (one per distinct
    // accounting account); the biggest account's operation becomes the
    // statement's main operation.
    public class AiAccountingDocument
    {
        public string DocumentIndex { get; set; }   // column A

        // ===== DOCUMENT-LEVEL (repeated across lines) =====
        public string DocType { get; set; }
        public string DocCode { get; set; }
        public string DocNumber { get; set; }
        // Web, 2026-12-03: the number as it came when it had Greek letters
        // (DocNumber carries them in Latin) — the header line's. Null otherwise.
        public string DocNumberGreek { get; set; }
        public string RawDocDate { get; set; }
        public string TaxPeriod { get; set; }
        public string CounterpartyName { get; set; }
        public string CounterpartyVat { get; set; }
        public string PaymentMethod { get; set; }
        public string DebitAccount { get; set; }
        public string FolderCode { get; set; }

        // ===== CHILDREN =====
        public List<AiAccountingLine> Lines { get; } = new List<AiAccountingLine>();
        public List<AiAccountingAccount> Accounts { get; } = new List<AiAccountingAccount>();

        // ===== RESOLVED STATEMENT HEAD (set by ResolveMainOperation) =====
        public AiAccountingAccount MainAccount { get; private set; }
        public string MainOperationCode { get; private set; }
        public string MainOperationName { get; private set; }

        // ===== OPERATION-NAME OVERRIDE (operations editor) =====
        // The user may override ONLY the operation NAME string that becomes Row 3
        // VidStock — the operation CODE (Row 2) is left untouched. The override
        // lives on the document (not the account) so it survives Recompute():
        // ResolveMainOperation() re-applies it every time. Output-only — no raw
        // cell is written, so the splitter / re-import are unaffected.
        //
        // ResolvedOperationName = the name as derived from the data (biggest
        // account), BEFORE any override; MainOperationName = the effective name
        // the output uses (override when set, else the resolved one).
        //
        // The operation CODE is instead corrected in the FIX-ISSUES editor, which
        // writes the real cells (see AiAccountingSalesForm's document-level
        // operation setter) — a missing code is a data gap, not a presentation
        // choice, so it is fixed at the source rather than layered over.
        public string ResolvedOperationName { get; private set; }
        public string OperationNameOverride { get; private set; }
        public bool HasOperationOverride => OperationNameOverride != null;

        // Hard cap on an operation name — a government/etalon limit on the field
        // that displays at the institution. Enforced on output (CapOperationName)
        // AND on input (the operations editor's name box + SetOperationNameOverride),
        // so the stored override equals exactly what the file emits.
        public const int OperationNameMaxLength = 30;

        // Set (non-blank) or clear (null/blank) the operation-name override and
        // re-apply it to MainOperationName. Idempotent. The pipe "|" is the
        // BMScety field separator, so it is stripped here defensively — the
        // override is shown raw in the editor grid, so we keep it pipe-free at the
        // source (output also strips it, but this keeps UI and file consistent).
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

        // True when this is a cash-settled document. The cash-only critical
        // fields (AQ/AR), the second BMScety statement and the review form's cash
        // setter all key off it. Mirrors AiPurchaseDocument.IsCash so both lanes
        // answer the question the same way; AiAccountingOutput keeps its own copy
        // because it reads the first line's raw cell rather than the folded header.
        public bool IsCash
        {
            get
            {
                string p = AiAccParse.Norm(PaymentMethod);
                return p != null && p.IndexOf(CashPaymentMarker, System.StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        private const string CashPaymentMarker = "В брой";

        // ===== VALIDATION =====
        // Issues holds the human-readable messages (used by Describe and the
        // issues list); ValidationIssues holds the structured form that the
        // review grid uses to highlight individual cells. The validator keeps
        // the two in sync.
        public List<string> Issues { get; } = new List<string>();
        public List<AiAccountingIssue> ValidationIssues { get; } = new List<AiAccountingIssue>();
        public bool HasIssues => Issues.Count > 0;

        // Document-level duplicate flag (same type + number + EIK as another).
        public bool IsDuplicate { get; set; }

        // Set by the „к.9 / к.10 без к.22–24" action (AiAccountingBatch.
        // ApplySubtotalExclusion): the bases in AI / AJ / AK still go to
        // к.22 / к.23 / к.24, but are left out of к.9 — the ledger defines
        // к.9 = к.11…к.21 (DDSDiaryDefinition.SubtotalExcludedFirstCol). No cell
        // is changed; only how Row 3 totals the document. Survives Recompute and
        // re-validation; while set, the validator does not raise the к.22+ problem.
        public bool SubtotalExclusionApplied { get; set; }

        // Any line with a non-zero base in a к.22+ bucket (AI / AJ / AK).
        public bool HasSubtotalExcludedBase => AiAccountingOutput.HasSubtotalExcludedBase(this);

        // ===== „Клиент във валута" (web, 2026-12-06) =====
        // The file comes in euro (col Y); col T names the invoice currency. With
        // the option on (AiAccountingBatch.ClientCurrency) the web lane
        // (Web/AiSales/AiSalesCurrency) fills Currency after every validation —
        // null while it is off. The engine reads only Currency.Amount, and only
        // when AiAccountingOutput.Generate is given the receivable's code.
        public AiAccountingCurrency Currency { get; set; }

        // The day the user picked for the rate („Курс към дата…"); null = the
        // document date. Survives Recompute and re-validation, like
        // SubtotalExclusionApplied.
        public System.DateTime? CurrencyRateDate { get; set; }

        // Cells (worksheet row + column) that carry a missing critical value.
        private readonly HashSet<string> _missingCells = new HashSet<string>();

        // Cells flagged by the accounting-date (tax-period) month violation.
        private readonly HashSet<string> _violationCells = new HashSet<string>();

        // Record one structured issue and, for cell-level ones, the highlight
        // coordinate. Keeps the textual Issues list de-duplicated by message.
        public void AddIssue(AiAccountingIssue issue)
        {
            if (issue == null) return;
            ValidationIssues.Add(issue);
            if (issue.SourceRow > 0 && issue.Column >= 0)
            {
                if (issue.Type == AiIssueType.MissingValue)
                    _missingCells.Add(AiAccountingIssue.CellKey(issue.SourceRow, issue.Column));
                else if (issue.Type == AiIssueType.AccountingDateViolation
                      || issue.Type == AiIssueType.SubtotalExcludedColumn
                      || issue.Type == AiIssueType.CurrencyProblem)
                    _violationCells.Add(AiAccountingIssue.CellKey(issue.SourceRow, issue.Column));
            }
            if (!string.IsNullOrEmpty(issue.Message) && !Issues.Contains(issue.Message))
                Issues.Add(issue.Message);
        }

        // Is the cell at (worksheet row, column) flagged as a missing value?
        public bool IsMissingCell(int sourceRow, int column)
            => _missingCells.Contains(AiAccountingIssue.CellKey(sourceRow, column));

        // Is the cell at (worksheet row, column) flagged by the accounting-date
        // month violation (col H tax period vs col E document date)?
        public bool IsViolationCell(int sourceRow, int column)
            => _violationCells.Contains(AiAccountingIssue.CellKey(sourceRow, column));

        // Wipe all validation state so the validator can re-run idempotently
        // (e.g. after the user edits a value in the fix form).
        public void ResetValidation()
        {
            Issues.Clear();
            ValidationIssues.Clear();
            _missingCells.Clear();
            _violationCells.Clear();
            IsDuplicate = false;
        }

        // Re-derive the document from its (possibly edited) lines: refresh the
        // repeated header fields, rebuild the credit accounts, and re-resolve the
        // main operation. Called after a cell edit in the fix form so the output
        // reflects the correction.
        public void Recompute()
        {
            if (Lines.Count > 0)
                AiAccountingRowMapper.ApplyDocHeader(this, Lines[0]);
            Accounts.Clear();
            foreach (var line in Lines)
                AiAccountingRowMapper.FoldInto(this, line);
            ResolveMainOperation();
        }

        // ===== DOCUMENT-LEVEL AMOUNT AGGREGATES =====
        // Σ over all lines. For a synthetic doc (one line) these equal that
        // line's values; for an analytic doc they roll the line-items up.
        public decimal SumNet => Sum(l => l.SellerBase);   // Σ col V
        public decimal SumTax => Sum(l => l.SellerVat);    // Σ col X
        public decimal SumTotal => Sum(l => l.SellerTotal);// Σ col Y

        private decimal Sum(System.Func<AiAccountingLine, decimal?> sel)
        {
            decimal s = 0m;
            foreach (var l in Lines)
            {
                decimal? v = sel(l);
                if (v.HasValue) s += v.Value;
            }
            return s;
        }

        // Find-or-create an account by its identity, then fold the line's
        // values into it. Centralises the "first operation wins" + value
        // accumulation. The parser/validator decides which columns supply the
        // identity; this just routes them.
        public AiAccountingAccount UpsertAccount(
            string mainCode, string mainName,
            string subCode, string subName,
            string operationCode, string operationName,
            decimal? baseAmt, decimal? vat, decimal? total, decimal? quantity)
        {
            string key = (mainCode ?? "") + "|" + (subCode ?? "");
            AiAccountingAccount acc = null;
            foreach (var a in Accounts)
            {
                if (a.Key == key) { acc = a; break; }
            }
            if (acc == null)
            {
                acc = new AiAccountingAccount
                {
                    MainAccountCode = mainCode,
                    MainAccountName = mainName,
                    SubAccountCode = subCode,
                    SubAccountName = subName,
                    HasSub = !string.IsNullOrEmpty(subCode) || !string.IsNullOrEmpty(subName)
                };
                Accounts.Add(acc);
            }
            acc.Observe(baseAmt, vat, total, quantity, operationCode, operationName);
            return acc;
        }

        // Pick the account with the largest magnitude and promote its
        // operation to the statement's main operation.
        public void ResolveMainOperation()
        {
            MainAccount = null;
            foreach (var a in Accounts)
            {
                if (MainAccount == null || a.Magnitude > MainAccount.Magnitude)
                    MainAccount = a;
            }
            MainOperationCode = MainAccount?.OperationCode;
            ResolvedOperationName = MainAccount?.OperationName;
            ApplyOperationOverride(); // keep a user override across recompute
        }

        public string Title
        {
            get
            {
                string num = AiAccParse.Norm(DocNumber) ?? ("#" + DocumentIndex);
                string cp = AiAccParse.Norm(CounterpartyName);
                return cp == null ? num : num + "  —  " + cp;
            }
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Документ № " + (AiAccParse.Norm(DocNumber) ?? "—") + "   (индекс " + DocumentIndex + ")");
            sb.AppendLine("Вид: " + (AiAccParse.Norm(DocType) ?? "—") + "   Код: " + (AiAccParse.Norm(DocCode) ?? "—"));
            sb.AppendLine("Дата: " + (AiAccParse.Norm(RawDocDate) ?? "—") + "   Данъчен период: " + (AiAccParse.Norm(TaxPeriod) ?? "—"));
            sb.AppendLine("Контрагент: " + (AiAccParse.Norm(CounterpartyName) ?? "—") + "   ЕИК/ДДС: " + (AiAccParse.Norm(CounterpartyVat) ?? "—"));
            sb.AppendLine("Плащане: " + (AiAccParse.Norm(PaymentMethod) ?? "—") + "   Дт: " + (AiAccParse.Norm(DebitAccount) ?? "—") + "   Папка: " + (AiAccParse.Norm(FolderCode) ?? "—"));
            sb.AppendLine("Редове: " + Lines.Count + "   Сметки: " + Accounts.Count);
            if (MainAccount != null)
                sb.AppendLine("Главна операция: " + (MainOperationCode ?? "") + "  " + (MainOperationName ?? "—"));
            if (HasIssues)
            {
                sb.AppendLine();
                sb.AppendLine("ПРОБЛЕМИ:");
                foreach (var i in Issues) sb.AppendLine("  • " + i);
            }
            return sb.ToString();
        }
    }
}
