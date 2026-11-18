using System.Collections.Generic;
using System.ComponentModel;

namespace SchetiSalesConvertor.Purchases
{
    // Per-client flag bag for the purchases module. Persisted as a SINGLE row in
    // PurchasePreferences (UNIQUE on ClientId). Same expansion policy as
    // ClientPreferences: add a property here with a sane default + a column via
    // AddColumnIfMissing, always with a DEFAULT so existing rows backfill.
    public class PurchasePreferences
    {
        public long Id { get; set; }

        // Quantities ride the Row 2 debit blocks and the cash statement. Some
        // charts of accounts are value-only (количествени сметки off), in which
        // case the quantity slot must be blank rather than 0 — mirrors the AI
        // purchases hub's «Количествени сметки» toggle.
        public bool IncludeQuantities { get; set; } = true;

        // Row 2 debit-side equalization (Row2_Equalization.md). On by default;
        // exposed per client so a client that reconciles against raw full
        // precision can turn it off without a rebuild.
        public bool EqualizeRow2 { get; set; } = true;

        // Сч. дата = дата на документа. When false (the default) the accounting
        // date is derived from the tax period, matching both the VBA
        // (`Acc_Period_Date`) and the AI purchases lane.
        public bool AccountingDateEqualsDocDate { get; set; } = false;

        // Derive each row's ДДС третиране from its amounts on import
        // (PurchaseTreatmentInference). On by default — it is the whole
        // reason the treatment column arrives filled in rather than every
        // row landing on the client default. Exposed per client so a client
        // whose files carry no usable ДДС column can turn it off without a
        // rebuild.
        public bool InferTreatmentFromAmounts { get; set; } = true;

        // Foreign counterparties emit only Row 1 + Row 2; their ДДС goes into a
        // separate „протокол за самоначисляване" import. ON by default — with it
        // off, a purchase from abroad lands in дневник покупки as if it were
        // domestic, which is the wrong declaration.
        public bool ForeignHeaderOnly { get; set; } = true;

        // Guards the ДДС-третиране mass setter the same way DiffBaseLocked
        // guards the sales Diff. base setter: the treatment is normally derived
        // and a careless bulk flip has real consequences in the ДДС дневник.
        public bool TreatmentLocked { get; set; } = true;
    }

    // A purchases client. Deliberately a SEPARATE record from the sales `Client`
    // and stored in its own table (PurchaseClients) — per the product decision,
    // the name here is a working tag rather than a legal name, and nothing about
    // the two lists is meant to line up. Adding, renaming or deleting a purchase
    // client cannot touch the sales side.
    //
    // Structurally it mirrors Client: identity + four per-client child
    // collections, each deep-cloned from a static seed at construction time and
    // replaced wholesale by PurchaseRepository.LoadAll for a persisted client.
    public class PurchaseClient
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }

        // Счетоводна папка — Row 1 field 7. Decimal for the same reason as
        // Client.FolderId (one client numbers folders fractionally); rendering
        // rules live in CoreParser.FormatFolder so every entry point agrees.
        public decimal FolderId { get; set; }

        public BindingList<PurchasePaymentDefinition> PaymentDefinitions { get; set; }
        public List<ColumnPreference> ColumnPreferences { get; set; }
        public BindingList<VatSubstitution> VatSubstitutions { get; set; }
        public BindingList<PurchaseTreatmentDefinition> Treatments { get; set; }

        // ДДС третиране по доставчик. Empty for a new client and filled from the
        // grid over the first import or two — see PurchaseSupplierTreatment for
        // why the supplier, and not the amounts, is the thing worth keying on.
        public BindingList<PurchaseSupplierTreatment> SupplierTreatments { get; set; }

        // Доставчик → ЕИК / ДДС №. Filled from the holding area every time the
        // user rescues a row, so the same supplier is never retyped twice.
        public BindingList<PurchaseSupplierIdentity> SupplierIdentities { get; set; }

        public PurchasePreferences Preferences { get; set; }

        public PurchaseClient(string name, string bulstat, string vatNumber)
        {
            Name = Normalize(name);
            // Stored verbatim (trimmed). As on the sales side the caller passes
            // the BG-prefixed value; OutputGenerator strips it to digits for the
            // BULSTAT header line.
            Bulstat = Normalize(bulstat);
            VatNumber = Normalize(vatNumber);
            FolderId = 0m;

            PaymentDefinitions = new BindingList<PurchasePaymentDefinition>(
                PurchasePaymentDefinitions.Seed());
            ColumnPreferences = new List<ColumnPreference>();
            VatSubstitutions = new BindingList<VatSubstitution>();
            Treatments = new BindingList<PurchaseTreatmentDefinition>(TreatmentSeed());
            SupplierTreatments = new BindingList<PurchaseSupplierTreatment>();
            SupplierTreatments.ListChanged += (s, e) => _supplierIndex = null;
            SupplierIdentities = new BindingList<PurchaseSupplierIdentity>();
            SupplierIdentities.ListChanged += (s, e) => _identityIndex = null;
            Preferences = new PurchasePreferences();
        }

        private static List<PurchaseTreatmentDefinition> TreatmentSeed()
        {
            var copy = new List<PurchaseTreatmentDefinition>(PurchaseTreatments.All.Count);
            foreach (var t in PurchaseTreatments.All)
                copy.Add(new PurchaseTreatmentDefinition(t));
            return copy;
        }

        // The client's default ДДС третиране — applied to every imported row and
        // to any row whose file-supplied treatment text doesn't resolve. Falls
        // back to the static default so a client with a corrupted preference row
        // still imports.
        public PurchaseTreatmentDefinition DefaultTreatment
        {
            get
            {
                foreach (var t in Treatments)
                    if (t.IsDefault) return t;
                foreach (var t in Treatments)
                    if (t.IsVisible) return t;
                return PurchaseTreatments.Default;
            }
        }

        // ===== ДДС третиране по доставчик =====
        //
        // Rebuilt lazily and dropped by the BindingList's ListChanged, so an edit
        // in the settings form takes effect on the next Refresh with no explicit
        // invalidation at the call sites. Null until first use.
        private Dictionary<string, int> _supplierIndex;

        private Dictionary<string, int> SupplierIndex
        {
            get
            {
                if (_supplierIndex == null)
                    _supplierIndex = PurchaseSupplierIndex.Build(SupplierTreatments);
                return _supplierIndex;
            }
        }

        // The treatment this client has recorded for a supplier, or null when
        // the supplier is not in the dictionary — callers then fall back to
        // DefaultTreatment. ЕИК is tried first because it is the more stable
        // identifier; ДДС № catches the foreign suppliers that have no ЕИК at
        // all, and the rows whose ДДС № was copied from a blank ЕИК column.
        public PurchaseTreatmentDefinition FindSupplierTreatment(string eik, string vat)
        {
            var index = SupplierIndex;
            if (index.Count == 0) return null;

            int id;
            string key = PurchaseSupplierTreatment.Normalize(eik);
            if (key == null || !index.TryGetValue(key, out id))
            {
                key = PurchaseSupplierTreatment.Normalize(vat);
                if (key == null || !index.TryGetValue(key, out id)) return null;
            }

            foreach (var t in Treatments)
                if (t.Id == id) return t;

            // The dictionary points at a treatment this client no longer has
            // (hand-edited DB, or a seed that shrank). Treat it as a miss rather
            // than reaching into the static list behind the client's back.
            return null;
        }

        // Record `treatment` for a supplier, replacing any entry already stored
        // under the same normalised key. Returns false when the supplier cannot
        // be keyed at all (both ЕИК and ДДС № blank), which the caller reports
        // rather than silently dropping.
        public bool RememberSupplierTreatment(
            string eik, string vat, string name, PurchaseTreatmentDefinition treatment)
        {
            if (treatment == null) return false;

            string raw = !string.IsNullOrWhiteSpace(eik) ? eik : vat;
            string key = PurchaseSupplierTreatment.Normalize(raw);
            if (key == null) return false;

            foreach (var e in SupplierTreatments)
            {
                if (PurchaseSupplierTreatment.Normalize(e.SupplierKey) != key) continue;
                e.TreatmentId = treatment.Id;
                if (!string.IsNullOrWhiteSpace(name)) e.SupplierName = name.Trim();
                _supplierIndex = null;
                return true;
            }

            SupplierTreatments.Add(new PurchaseSupplierTreatment(
                raw.Trim(), (name ?? "").Trim(), treatment.Id));
            return true;
        }

        // ===== доставчик → ЕИК / ДДС № =====

        private Dictionary<string, PurchaseSupplierIdentity> _identityIndex;

        private Dictionary<string, PurchaseSupplierIdentity> IdentityIndex
        {
            get
            {
                if (_identityIndex == null)
                    _identityIndex = PurchaseSupplierIdentityIndex.Build(SupplierIdentities);
                return _identityIndex;
            }
        }

        // The saved ЕИК / ДДС № for a supplier name, or null. Exact match on the
        // normalised name — see PurchaseSupplierIdentity.
        public PurchaseSupplierIdentity FindSupplierIdentity(string supplierName)
        {
            string key = PurchaseSupplierIdentity.Normalize(supplierName);
            if (key == null) return null;

            PurchaseSupplierIdentity e;
            return IdentityIndex.TryGetValue(key, out e) ? e : null;
        }

        // Record (or update) a supplier's identifiers. Returns false when the
        // name cannot be keyed or nothing was supplied, which the caller
        // reports rather than dropping silently.
        public bool RememberSupplierIdentity(string supplierName, string eik, string vat)
        {
            string key = PurchaseSupplierIdentity.Normalize(supplierName);
            if (key == null) return false;

            string e = string.IsNullOrWhiteSpace(eik) ? null : eik.Trim();
            string v = string.IsNullOrWhiteSpace(vat) ? null : vat.Trim();
            if (e == null && v == null) return false;

            foreach (var entry in SupplierIdentities)
            {
                if (PurchaseSupplierIdentity.Normalize(entry.SupplierName) != key) continue;

                // Fill blanks, don't clobber: a later import that carries only a
                // ДДС № must not wipe an ЕИК the user typed by hand.
                if (e != null) entry.Eik = e;
                if (v != null) entry.VatNumber = v;
                _identityIndex = null;
                return true;
            }

            SupplierIdentities.Add(new PurchaseSupplierIdentity(
                (supplierName ?? "").Trim(), e, v));
            return true;
        }

        // Foreign-counterparty truncation, defaulting ON when a client has no
        // preferences row yet — same reasoning as InferTreatmentFromAmounts.
        public bool ForeignHeaderOnly
        {
            get { return Preferences == null || Preferences.ForeignHeaderOnly; }
        }

        // Amount-based treatment inference, defaulting ON when a client has
        // no preferences row yet (a fresh client must classify, not dump
        // everything on the default).
        public bool InferTreatmentFromAmounts
        {
            get { return Preferences == null || Preferences.InferTreatmentFromAmounts; }
        }

        // Resolve a treatment by its stable id (the frozen VBA
        // Buyer_Treatment_DDS value). Used by the amount-based inference,
        // which must not go through Label — labels are per-client renameable
        // and a renamed „Пълен данъчен кредит" would silently stop matching.
        // Returns null when the client's list has no such treatment.
        public PurchaseTreatmentDefinition FindTreatmentById(int id)
        {
            foreach (var t in Treatments)
                if (t.Id == id) return t;
            return null;
        }

        // Resolve a treatment by its per-client Label (what an import file would
        // carry) or, failing that, by LegacyId. Case-insensitive, trimmed.
        // Returns null when nothing matches — callers fall back to
        // DefaultTreatment so a row is never left without a treatment.
        public PurchaseTreatmentDefinition FindTreatment(string labelOrId)
        {
            if (string.IsNullOrWhiteSpace(labelOrId)) return null;

            string needle = labelOrId.Trim();

            foreach (var t in Treatments)
                if (string.Equals(t.Label?.Trim(), needle,
                        System.StringComparison.OrdinalIgnoreCase))
                    return t;

            int id;
            if (int.TryParse(needle, out id))
                foreach (var t in Treatments)
                    if (t.Id == id) return t;

            return null;
        }

        private static string Normalize(string input)
            => string.IsNullOrWhiteSpace(input) ? string.Empty : input.Trim();

        // Identity is the Bulstat, same as Client — two purchase clients with
        // the same Bulstat are the same client.
        public override bool Equals(object obj)
        {
            if (obj == null || obj.GetType() != typeof(PurchaseClient)) return false;
            return Bulstat == ((PurchaseClient)obj).Bulstat;
        }

        public override int GetHashCode() => (Bulstat ?? string.Empty).GetHashCode();

        public override string ToString() => Name ?? string.Empty;
    }
}
