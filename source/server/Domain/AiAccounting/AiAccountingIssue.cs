namespace SchetiSalesConvertor.AiAccounting
{
    // What kind of problem a validation issue describes. Drives the highlight
    // colour in the review form (missing = red, duplicate = orange).
    public enum AiIssueType
    {
        MissingValue,            // a critical column the user must pre-configure is empty
        DuplicateDocument,       // same type + number + counterparty EIK as another doc
        AccountingDateViolation, // doc date's month is later than the tax period (col H)
        SubtotalExcludedColumn,  // base lands in ledger col 22..25, which must stay out of к.9
        // Web, 2026-12-06 — „Клиент във валута" only (Web/AiSales/AiSalesCurrency):
        // a document in another currency with no rate, or whose lines name
        // different currencies (col T). Cell-level ones are painted like a violation.
        CurrencyProblem,
    }

    // One validation problem found on a document.
    //
    // For MissingValue the (SourceRow, Column) pair pinpoints the exact cell to
    // highlight; the same logical field repeats on every line of an analytic
    // document, so the validator flags each row. For DuplicateDocument the
    // issue is document-level and the key columns (type / number / EIK) are
    // flagged on every line.
    public class AiAccountingIssue
    {
        public AiIssueType Type { get; set; }
        public int SourceRow { get; set; }   // 1-based worksheet row; 0 = doc-level
        public int Column { get; set; }      // 0-based AiAccountingColumns.*; -1 = doc-level
        public string Field { get; set; }    // short human label (BG)
        public string Message { get; set; }  // full sentence for the issues list

        // Stable "row|col" key used by the document's highlight lookup.
        public static string CellKey(int sourceRow, int column) => sourceRow + "|" + column;
    }
}
