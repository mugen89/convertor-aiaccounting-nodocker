using System;
using System.Collections.Generic;
using System.Text;

namespace SchetiSalesConvertor.Purchases
{
    // Доставчик → ЕИК / ДДС № — the per-client address book that stops the same
    // supplier being retyped into the holding area every month.
    //
    // ===== Why a THIRD dictionary =====
    // The module already has two supplier-keyed stores and this is neither:
    //
    //   PurchaseVatSubstitutions   ДДС № → друг ДДС №   (fix a wrong number)
    //   PurchaseSupplierTreatments ЕИК/ДДС № → третиране (fix the VAT treatment)
    //   PurchaseSupplierIdentities ИМЕ → ЕИК + ДДС №     (this one — supply the
    //                                                     identifier at all)
    //
    // They key on different things and answer different questions, and the whole
    // point of this one is that it is reachable when the row has NO identifier —
    // which is exactly when the other two cannot be looked up.
    //
    // ===== Matching is on the NAME, exactly =====
    // Every other lookup in this module deliberately refuses to match on the
    // counterparty name, because names arrive from client files in inconsistent
    // spellings. Here there is nothing else to match on: a parked row has no
    // ЕИК and no ДДС №, only a name.
    //
    // The risk is contained by matching EXACTLY after normalisation — upper-case,
    // punctuation dropped, internal whitespace collapsed — never fuzzily. So
    // „ANTHROPIC, PBC" and „ANTHROPIC PBC" are one supplier, and „ANTHROPIC" is
    // NOT. Invoice exports name a vendor the same way every month, which is what
    // makes exact matching enough; a near-miss simply leaves the row parked,
    // which is the safe failure.
    public class PurchaseSupplierIdentity
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        // As the user typed / as the file spelled it. Displayed verbatim,
        // matched through Normalize.
        public string SupplierName { get; set; }

        public string Eik { get; set; }
        public string VatNumber { get; set; }

        public PurchaseSupplierIdentity() { }

        public PurchaseSupplierIdentity(string name, string eik, string vat)
        {
            SupplierName = name;
            Eik = eik;
            VatNumber = vat;
        }

        public bool HasAnyIdentifier
        {
            get
            {
                return !string.IsNullOrWhiteSpace(Eik)
                    || !string.IsNullOrWhiteSpace(VatNumber);
            }
        }

        // Upper-case, letters and digits kept, everything else collapsed to a
        // single space, ends trimmed. Returns null for anything that normalises
        // away to nothing, so a blank name can never match a blank name.
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var sb = new StringBuilder(raw.Length);
            bool pendingSpace = false;

            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c))
                {
                    if (pendingSpace && sb.Length > 0) sb.Append(' ');
                    pendingSpace = false;
                    sb.Append(char.ToUpperInvariant(c));
                }
                else
                {
                    pendingSpace = true;
                }
            }

            return sb.Length == 0 ? null : sb.ToString();
        }
    }

    internal static class PurchaseSupplierIdentityIndex
    {
        public static Dictionary<string, PurchaseSupplierIdentity> Build(
            IEnumerable<PurchaseSupplierIdentity> entries)
        {
            var map = new Dictionary<string, PurchaseSupplierIdentity>(StringComparer.Ordinal);
            if (entries == null) return map;

            foreach (var e in entries)
            {
                if (e == null || !e.HasAnyIdentifier) continue;
                string key = PurchaseSupplierIdentity.Normalize(e.SupplierName);
                if (key == null) continue;
                map[key] = e;   // last wins — mirrors wipe+reinsert order
            }

            return map;
        }
    }

    // Where a filled-in identifier came from. Reported back to the user so an
    // auto-fill reads as a traceable action rather than magic.
    public enum PurchaseIdentitySource
    {
        None = 0,
        Book,        // the client's saved доставчик → ЕИК book
        LoadedGrid,  // another row of THIS import that already has an identifier
        VatDictionary, // the client's ДДС № речник (matched on its Доставчик column)
    }
}
