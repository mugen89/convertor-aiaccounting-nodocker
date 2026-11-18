using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // One distinct accounting account participating in a document's statement.
    //
    // A document's lines can point at several accounts (e.g. 701 vs 602 vs
    // 703). We collapse the lines into one AiAccountingAccount per distinct
    // account and accumulate the values landing on it. The operation captured
    // is the FIRST one seen for that account (first-write-wins); later lines
    // only add to the running totals.
    //
    // AiAccountingDocument then picks the account with the largest value and
    // promotes its operation to the statement's main operation.
    public class AiAccountingAccount
    {
        // ===== IDENTITY =====
        public string MainAccountCode { get; set; }
        public string MainAccountName { get; set; }

        public bool HasSub { get; set; }
        public string SubAccountCode { get; set; }
        public string SubAccountName { get; set; }

        // ===== OPERATION (first occurrence wins) =====
        public string OperationCode { get; set; }
        public string OperationName { get; set; }

        // ===== VALUE TRACKING =====
        public decimal TotalBase { get; private set; }   // Σ taxable base
        public decimal TotalVat { get; private set; }     // Σ VAT
        public decimal TotalAmount { get; private set; }  // Σ gross total
        public decimal TotalQuantity { get; private set; }// Σ col S (Колич.)
        public int LineCount { get; private set; }

        // Sort key used to find the "biggest" account. Gross total is the
        // natural magnitude; falls back to base when totals are absent.
        public decimal Magnitude => TotalAmount != 0 ? TotalAmount : TotalBase;

        // Stable grouping key: main code + sub code.
        public string Key => (MainAccountCode ?? "") + "|" + (SubAccountCode ?? "");

        // Add one line's contribution. Operation/name fields are only taken
        // the first time (when still unset), preserving first-write-wins.
        public void Observe(decimal? baseAmt, decimal? vat, decimal? total, decimal? quantity,
                            string operationCode, string operationName)
        {
            TotalBase += baseAmt ?? 0;
            TotalVat += vat ?? 0;
            TotalAmount += total ?? 0;
            TotalQuantity += quantity ?? 0;
            LineCount++;

            if (string.IsNullOrEmpty(OperationCode) && !string.IsNullOrEmpty(operationCode))
                OperationCode = operationCode;
            if (string.IsNullOrEmpty(OperationName) && !string.IsNullOrEmpty(operationName))
                OperationName = operationName;
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            string main = (MainAccountCode ?? "—") + "  " + (MainAccountName ?? "");
            sb.AppendLine("Сметка: " + main.Trim());
            if (HasSub)
                sb.AppendLine("Аналитичност: " + (SubAccountCode ?? "—") + "  " + (SubAccountName ?? ""));
            sb.AppendLine("Операция: " + (OperationCode ?? "—") + "  " + (OperationName ?? ""));
            sb.AppendLine("Редове: " + LineCount);
            sb.AppendLine("Σ количество: " + TotalQuantity.ToString("0.###"));
            sb.AppendLine("Σ основа / ДДС / общо: "
                + TotalBase.ToString("0.00") + " / "
                + TotalVat.ToString("0.00") + " / "
                + TotalAmount.ToString("0.00"));
            return sb.ToString();
        }
    }
}
