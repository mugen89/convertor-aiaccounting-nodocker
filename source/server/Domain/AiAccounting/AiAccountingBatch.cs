using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting
{
    // Whole parsed "AI Acc Analitic.xlsx" file.
    //
    // Client identity comes from the file itself (A1 = name, B1 = EIK) and is
    // NOT persisted — this import is stateless (no DB, no AppState client).
    public class AiAccountingBatch
    {
        public string ClientName { get; set; }   // A1
        public string ClientEik { get; set; }    // B1

        // Source file path, for display / re-runs.
        public string SourcePath { get; set; }

        // When true, the accounting (posting) date is ALWAYS the document date —
        // the tax-period (col H) derivation and its month-violation check are
        // bypassed entirely. Set from the launcher checkbox at test time and read
        // by both AiAccountingValidator and AiAccountingOutput, so a single toggle
        // governs validation and output alike. Default false = dynamic col-H rule.
        public bool AccountingDateEqualsDocDate { get; set; }

        // Web, 2026-12-06: „Клиент във валута" (with «Количествени сметки»;
        // since 2026-12-07 „Вид Клиент", on its own) was on for this test —
        // set by the launcher at test time like the toggle above. The
        // web lane then books a document in another currency with its amount
        // in that currency on the receivable (AiAccountingDocument.Currency).
        // Default false = the file exactly as before.
        public bool ClientCurrency { get; set; }

        public List<AiAccountingDocument> Documents { get; } = new List<AiAccountingDocument>();

        // True when any document carries a validation issue → the review form
        // should be shown in production (in dev we always show it).
        public bool HasIssues
        {
            get
            {
                foreach (var d in Documents)
                    if (d.HasIssues) return true;
                return false;
            }
        }

        // ===== к.9 / к.10 без к.22–24 =====
        //
        // Documents with a base in к.22 / к.23 / к.24 that are still waiting for
        // the action, and those it has been applied to.
        public int SubtotalExclusionPendingCount
        {
            get
            {
                int n = 0;
                foreach (var d in Documents)
                    if (!d.SubtotalExclusionApplied && d.HasSubtotalExcludedBase) n++;
                return n;
            }
        }

        public int SubtotalExclusionAppliedCount
        {
            get
            {
                int n = 0;
                foreach (var d in Documents)
                    if (d.SubtotalExclusionApplied && d.HasSubtotalExcludedBase) n++;
                return n;
            }
        }

        // One click for the whole file: marks EVERY document with a к.22+ base.
        // Returns how many were marked. The caller re-validates.
        public int ApplySubtotalExclusion()
        {
            int n = 0;
            foreach (var d in Documents)
            {
                if (d.SubtotalExclusionApplied || !d.HasSubtotalExcludedBase) continue;
                d.SubtotalExclusionApplied = true;
                n++;
            }
            return n;
        }
    }
}
