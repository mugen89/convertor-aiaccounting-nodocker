using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // The imported row set. Mirror of SourceContainerCollection, minus the
    // sales-only diary setters and plus the purchases mass setters.
    public class PurchaseRowCollection
    {
        public List<PurchaseRow> Items { get; } = new List<PurchaseRow>();

        public void Add(PurchaseRow item) { Items.Add(item); }

        public int Count { get { return Items.Count; } }

        // Re-run payment matching and re-seed every per-row accounting field.
        // Called once after an import and again whenever the client or its
        // dictionary changes — user edits made in the grid are lost, which is
        // the same (deliberate) contract the sales module has.
        public void RecalculateAll()
        {
            foreach (var item in Items)
                item.RecalculatePayment();
        }

        public void SetAllTreatments(PurchaseTreatmentDefinition treatment)
        {
            foreach (var item in Items)
                item.SetTreatment(treatment);
        }

        // Drops sub-total / grand-total / blank artifact rows that spreadsheets
        // drag in. Verbatim rule from SourceContainerCollection.RemoveInvalidRows:
        // a row survives only when № документ, ЕИК and a parseable date are all
        // present. Subtotal rows typically carry a label in the doc-number column
        // and nothing else, so the all-three test catches them.
        //
        // requireCounterpartyEik = false waives ONLY the ЕИК leg, for templates
        // that map no ЕИК column at all — there every row is blank on ЕИК by
        // construction, so the strict rule would empty the grid instead of
        // filtering it. The user fills the column afterwards with the toolbar
        // setter, and strict validation still blocks Generate until they do.
        public int RemoveInvalidRows(bool requireCounterpartyEik = true)
        {
            return Items.RemoveAll(r =>
                string.IsNullOrWhiteSpace(r.DocID) ||
                (requireCounterpartyEik && string.IsNullOrWhiteSpace(r.CounterpartyEIK)) ||
                r.DocDate == null);
        }

        // How many DOCUMENTS the current rows will collapse into. Surfaced on the
        // form so a mistyped № документ — which silently merges two invoices into
        // one statement — is visible before Generate rather than after import.
        public int DistinctDocumentCount
        {
            get
            {
                var seen = new HashSet<string>();
                foreach (var r in Items)
                    if (r.DocDate != null)
                        seen.Add(r.DocumentKey);
                return seen.Count;
            }
        }
    }
}
