using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;

namespace SchetiSalesConvertor
{
    public class Client
    {
        // 0 = not yet persisted
        public long Id { get; set; }

        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }

        // Счетоводна папка. Whole numbers are the norm, but a fractional value
        // is legal — see the CoreParser folder helpers for the why. Range and
        // rendering rules live there too (CoreParser.TryParseFolder /
        // FormatFolder), so every entry point agrees.
        public decimal FolderId { get; set; }

        public BindingList<PaymentDefinition> PaymentDefinitions { get; set; }

        public List<ColumnPreference> ColumnPreferences { get; set; }

        // Per-client VAT substitution dictionary. Empty by default; populated
        // either through VatManagementForm (manual entry / Excel import) or by
        // ClientRepository.LoadAll on startup. Persisted in the VatSubstitutions
        // table; saved by ClientRepository.Save via wipe + reinsert.
        public BindingList<VatSubstitution> VatSubstitutions { get; set; }

        // Per-client copy of the DDS diary preferences (one entry per
        // DDSDiaryDefinitions.All seed entry, keyed by DDSDiaryDefinition.Id).
        // Mutable fields: DiaryKey, Info3, IsVisible, IsMain, ArgR/G/B.
        // Persisted in the ClientDDSDiaryPreferences table; reconciled
        // against the static list on load so newly-added diaries appear for
        // existing clients without a schema migration.
        public BindingList<DDSDiaryDefinition> DDSDiaryPreferences { get; set; }

        // Per-client boolean-flag bag. Holds the lock + default for the
        // "Diff. base" column on Form1, plus any future flags. Always
        // non-null (default-constructed in the ctor below). Persisted in
        // the ClientPreferences table as a single row keyed on ClientId.
        public ClientPreferences Preferences { get; set; }

        public Client(string name, string bulstat, string vatNumber)
        {
            Name = Normalize(name);
            // Bulstat is stored verbatim (just trimmed) — callers are expected
            // to pass the BG-prefixed VAT-style value (e.g. "BG123456789").
            // AddClientForm derives this from the EIK input; ClientSettingsForm
            // lets the user edit it directly.
            Bulstat = Normalize(bulstat);
            VatNumber = Normalize(vatNumber);
            FolderId = 0m;

            // Deep-copy the static seed so edits to this client's templates
            // don't bleed into other clients or the static list.
            PaymentDefinitions = new BindingList<PaymentDefinition>(PaymentDefinitionsStaticSeed());
            ColumnPreferences = new List<ColumnPreference>();
            VatSubstitutions = new BindingList<VatSubstitution>();
            DDSDiaryPreferences = new BindingList<DDSDiaryDefinition>(DDSDiaryPreferencesStaticSeed());
            // Default-constructed = safe defaults (DiffBaseDefaultValue=false,
            // DiffBaseLocked=true). Loaded preferences overwrite this in
            // ClientRepository.LoadAll if a row exists for the client.
            Preferences = new ClientPreferences();
        }

        private List<PaymentDefinition> PaymentDefinitionsStaticSeed()
        {
            var copy = new List<PaymentDefinition>(SchetiSalesConvertor.PaymentDefinitions.All.Count);
            foreach (var def in SchetiSalesConvertor.PaymentDefinitions.All)
                copy.Add(new PaymentDefinition(def));
            return copy;
        }

        private List<DDSDiaryDefinition> DDSDiaryPreferencesStaticSeed()
        {
            var copy = new List<DDSDiaryDefinition>(DDSDiaryDefinitions.All.Count);
            foreach (var def in DDSDiaryDefinitions.All)
                copy.Add(new DDSDiaryDefinition(def));
            return copy;
        }

        private string Normalize(string input)
        {
            return string.IsNullOrWhiteSpace(input)
                ? string.Empty
                : input.Trim();
        }

        private string NormalizeDigits(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return string.Empty;

            return CoreParser.ExtractDigits(input);
        }

        public override bool Equals(object obj)
        {
            if (obj == null || obj.GetType() != typeof(Client))
                return false;

            var other = (Client)obj;

            return Bulstat == other.Bulstat;
        }

        

        public override int GetHashCode()
        {
            return Bulstat.GetHashCode();
        }
    }
}