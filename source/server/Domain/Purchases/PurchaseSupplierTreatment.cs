using System;
using System.Collections.Generic;
using System.Text;

namespace SchetiSalesConvertor.Purchases
{
    // ДДС третиране по доставчик — a per-client dictionary that maps a supplier
    // to the treatment their invoices always take.
    //
    // ===== Why this exists =====
    // The VBA reference appears to "derive" the treatment, but it does not: it
    // reads a treatment TEXT column, and separately dispatches ROW_DDS_CASE on
    // which of five pre-split credit-bucket columns (БезДК / ПъленДК основа /
    // ПъленДК ДДС / ЧастиченДК основа / ЧастиченДК ДДС) is non-zero. An
    // accountant had already made the allocation upstream; the VBA only read it
    // back. See Obj_Inv_Row.Define_Row_DDS_Case and AiPurchaseLine.RowCase,
    // which inherits the same premise because the OCR sheets carry the same
    // five columns.
    //
    // A client convention file in THIS module carries three amount columns —
    // Без ДДС, ДДС, Общо. From those you can compute the RATE, and the rate does
    // not determine the treatment:
    //
    //   * 20% / 9%  → пълен кредит is likely, but that is already the default,
    //                 so the rule buys nothing;
    //   * ДДС = 0   → ВОП, услуга от трета страна, освободена доставка
    //                 (чл.38-50), 163а, or a non-registered supplier. Five
    //                 treatments, one observable value;
    //   * anything else (an insurance premium taxed at 2%, say) is not ДДС at
    //     all and no arithmetic rule will notice.
    //
    // What DOES determine it, in a recurring-vendor bookkeeping workflow, is WHO
    // the supplier is. The same vendors turn up every month with the same
    // treatment. So the dictionary is keyed on the supplier, filled once, and
    // grows itself from the grid („Запомни" on PurchaseForm) — the same shape as
    // the payment-keyword dictionary that already seeds the accounts.
    //
    // ===== Matching =====
    // The key is matched against BOTH the row's ЕИК and its ДДС №, normalised to
    // upper-case alphanumerics. That covers the three shapes these files use
    // interchangeably in one column: a bare BG ЕИК (123456789), a prefixed EU
    // VAT number (IE7654321CD, EU123456789) and a free-text foreign
    // registration ("US EIN 12-3456789" → USEIN123456789). Normalisation also
    // means a user may paste the value with or without spaces and dashes.
    public class PurchaseSupplierTreatment
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        // The lookup key as the user typed it — ЕИК or ДДС №. Displayed
        // verbatim; matched through Normalize.
        public string SupplierKey { get; set; }

        // Informational only, so the settings grid is readable. Never matched
        // on: counterparty names arrive from client files in wildly
        // inconsistent spellings and would produce false hits.
        public string SupplierName { get; set; }

        // PurchaseTreatmentDefinition.Id (the VBA Buyer_Treatment_DDS value),
        // NOT a row id — so the mapping survives the treatment list being
        // reordered or re-seeded.
        public int TreatmentId { get; set; }

        public PurchaseSupplierTreatment() { }

        public PurchaseSupplierTreatment(string key, string name, int treatmentId)
        {
            SupplierKey = key;
            SupplierName = name;
            TreatmentId = treatmentId;
        }

        // Upper-case alphanumerics only. Returns null for anything that
        // normalises away to nothing, so a blank key can never match a row with
        // a blank ЕИК — the holding area exists for those rows and a silent
        // "" == "" hit would assign them a treatment at random.
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));

            return sb.Length == 0 ? null : sb.ToString();
        }
    }

    // Builds the {normalised key → treatment id} lookup once per import instead
    // of scanning the list per row. Rebuilt by PurchaseClient whenever the
    // BindingList changes, so a settings edit takes effect on the next Refresh
    // without any explicit invalidation call at the call sites.
    internal static class PurchaseSupplierIndex
    {
        public static Dictionary<string, int> Build(
            IEnumerable<PurchaseSupplierTreatment> entries)
        {
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            if (entries == null) return map;

            foreach (var e in entries)
            {
                if (e == null) continue;
                string key = PurchaseSupplierTreatment.Normalize(e.SupplierKey);
                if (key == null) continue;
                map[key] = e.TreatmentId; // last wins — mirrors wipe+reinsert order
            }

            return map;
        }
    }
}
