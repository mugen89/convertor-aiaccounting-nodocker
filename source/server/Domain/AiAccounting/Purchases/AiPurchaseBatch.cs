using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Whole parsed purchases OCR file. Stateless: client identity (A1 name / B1
    // EIK) comes from the file and is not persisted.
    public class AiPurchaseBatch
    {
        public string ClientName { get; set; }   // A1
        public string ClientEik { get; set; }    // B1
        public string SourcePath { get; set; }

        // When true, the accounting (posting) date equals the document date and
        // the col-H derivation is bypassed — same toggle semantics as the sales
        // batch. Default false: derive the accounting date from the tax period
        // (col H) and run the month-violation check. The «Сч. дата = дата на
        // документа» hub checkbox (unchecked by default) overrides this per run.
        public bool AccountingDateEqualsDocDate { get; set; }

        // Parsed from the FOREIGN purchases export (AiForeignPurchaseParser).
        // Every document is then a чужд контрагент: the file gets Row 1 + Row 2
        // only (gross debits, no 4531, no diary, no cash) and the ДДС goes
        // through the протокол. False on the ordinary lane — no change there.
        public bool ForeignLayout { get; set; }

        // „Вид Доставчик" on (foreign export only; „Валутни операции" alone
        // 2026-11-16 → 2026-12-06, either choice since): the file carries the
        // amount in the currency of every document that is not in EUR, so the
        // validator also checks the currency columns (U / Z) of those. Set by
        // the lane before validating, like AccountingDateEqualsDocDate.
        public bool CurrencyOperations { get; set; }

        public List<AiPurchaseDocument> Documents { get; } = new List<AiPurchaseDocument>();

        // True when any document carries a validation issue.
        public bool HasIssues
        {
            get
            {
                foreach (var d in Documents)
                    if (d.HasIssues) return true;
                return false;
            }
        }

        public int IssueDocumentCount
        {
            get
            {
                int n = 0;
                foreach (var d in Documents) if (d.HasIssues) n++;
                return n;
            }
        }
    }
}
