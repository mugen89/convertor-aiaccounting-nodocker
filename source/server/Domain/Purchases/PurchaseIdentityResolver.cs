using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // Finds an ЕИК / ДДС № for a supplier that arrived with neither.
    //
    // Three sources, tried in this order — most trustworthy first:
    //
    //   1. the client's доставчик → ЕИК book (PurchaseSupplierIdentity), which
    //      the user built by fixing this same supplier on an earlier import;
    //   2. another row of THIS import that DOES carry an identifier for the same
    //      supplier — the common case where a client's export fills the column
    //      only on the first line of a run;
    //   3. the client's ДДС № речник, matched on its Доставчик column.
    //
    // Every source is matched on the normalised supplier NAME, exactly. See
    // PurchaseSupplierIdentity for why that is acceptable here and nowhere else
    // in the module.
    //
    // Nothing here writes: Resolve returns a proposal and the caller decides.
    public class PurchaseIdentityCandidate
    {
        public string Eik { get; set; }
        public string VatNumber { get; set; }
        public PurchaseIdentitySource Source { get; set; }

        public bool HasAny
        {
            get
            {
                return !string.IsNullOrWhiteSpace(Eik)
                    || !string.IsNullOrWhiteSpace(VatNumber);
            }
        }
    }

    public class PurchaseIdentityResolver
    {
        private readonly Dictionary<string, PurchaseIdentityCandidate> _byName =
            new Dictionary<string, PurchaseIdentityCandidate>(StringComparer.Ordinal);

        // `loaded` is the data already in the grid — pass PurchaseAppState
        // .CurrentData so a run whose first line carries the ЕИК can rescue the
        // rest of its own run.
        public PurchaseIdentityResolver(PurchaseClient client, PurchaseRowCollection loaded)
        {
            // Built in REVERSE priority order so the better source overwrites the
            // worse one on the same key.
            AddVatDictionary(client);
            AddLoadedRows(loaded);
            AddBook(client);
        }

        public PurchaseIdentityCandidate Resolve(string supplierName)
        {
            string key = PurchaseSupplierIdentity.Normalize(supplierName);
            if (key == null) return null;

            PurchaseIdentityCandidate c;
            return _byName.TryGetValue(key, out c) ? c : null;
        }

        private void Put(string name, string eik, string vat, PurchaseIdentitySource source)
        {
            string key = PurchaseSupplierIdentity.Normalize(name);
            if (key == null) return;

            var candidate = new PurchaseIdentityCandidate
            {
                Eik = Clean(eik),
                VatNumber = Clean(vat),
                Source = source,
            };
            if (!candidate.HasAny) return;

            _byName[key] = candidate;
        }

        private void AddBook(PurchaseClient client)
        {
            if (client == null || client.SupplierIdentities == null) return;
            foreach (var e in client.SupplierIdentities)
                if (e != null)
                    Put(e.SupplierName, e.Eik, e.VatNumber, PurchaseIdentitySource.Book);
        }

        private void AddLoadedRows(PurchaseRowCollection loaded)
        {
            if (loaded == null) return;
            foreach (var r in loaded.Items)
            {
                if (r == null) continue;
                if (string.IsNullOrWhiteSpace(r.CounterpartyEIK)
                    && string.IsNullOrWhiteSpace(r.CounterpartyVAT)) continue;

                Put(r.CounterpartyName, r.CounterpartyEIK, r.CounterpartyVAT,
                    PurchaseIdentitySource.LoadedGrid);
            }
        }

        // The ДДС № речник stores CounterpartyName purely as a description, but
        // it is a real name → number pair and the user already curated it, so it
        // is worth consulting as a last resort. VatSubstitute is the corrected
        // number, which is the one worth handing back.
        private void AddVatDictionary(PurchaseClient client)
        {
            if (client == null || client.VatSubstitutions == null) return;
            foreach (var v in client.VatSubstitutions)
            {
                if (v == null) continue;
                string vat = !string.IsNullOrWhiteSpace(v.VatSubstitute)
                    ? v.VatSubstitute : v.VatSearch;
                Put(v.CounterpartyName, null, vat, PurchaseIdentitySource.VatDictionary);
            }
        }

        private static string Clean(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        // ===== bulk application =====

        // Fills blank identifiers on `rows` in place. A row that already carries
        // an ЕИК or a ДДС № is never touched. When only one of the two is known,
        // the other is left alone — the ДДС №←ЕИК fallback belongs to the
        // importer and to the holding form's Add, not here.
        //
        // Returns the number of rows changed, by source.
        public Dictionary<PurchaseIdentitySource, int> FillBlanks(IEnumerable<PurchaseRow> rows)
        {
            var counts = new Dictionary<PurchaseIdentitySource, int>();
            if (rows == null) return counts;

            foreach (var r in rows)
            {
                if (r == null) continue;
                if (!string.IsNullOrWhiteSpace(r.CounterpartyEIK)) continue;
                if (!string.IsNullOrWhiteSpace(r.CounterpartyVAT)) continue;

                var c = Resolve(r.CounterpartyName);
                if (c == null) continue;

                if (!string.IsNullOrWhiteSpace(c.Eik)) r.CounterpartyEIK = c.Eik;
                if (!string.IsNullOrWhiteSpace(c.VatNumber)) r.CounterpartyVAT = c.VatNumber;

                int n;
                counts[c.Source] = counts.TryGetValue(c.Source, out n) ? n + 1 : 1;
            }

            return counts;
        }

        public static string Describe(PurchaseIdentitySource source)
        {
            switch (source)
            {
                case PurchaseIdentitySource.Book: return "речника „Доставчици\"";
                case PurchaseIdentitySource.LoadedGrid: return "други редове от файла";
                case PurchaseIdentitySource.VatDictionary: return "ДДС № речника";
                default: return "";
            }
        }
    }
}
