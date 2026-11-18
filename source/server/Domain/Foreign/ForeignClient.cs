using System;
using System.Collections.Generic;
using System.ComponentModel;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Foreign
{
    // Per-client settings that belong to the MERGED module itself, as opposed to
    // the purchases half or the protocols half (which keep their own preference
    // bags inside the two nested clients).
    public class ForeignPreferences
    {
        public long Id { get; set; }

        // Последната папка, в която са записани изходните файлове. Pre-selects
        // the folder picker on the next Generate — a user exports into the same
        // place month after month.
        public string LastExportFolder { get; set; } = "";

        // Отвори папката след генериране. On by default: the whole point of the
        // folder flow is that two files land at once, and the user wants to see
        // both of them.
        public bool OpenFolderAfterExport { get; set; } = true;

        // Кои изходи се произвеждат. Both on is the normal state and the reason
        // the module exists; the switches are here for the rare re-run of one
        // half (a покупки file rejected by Счетоводство+ and re-imported, with
        // the протоколи already filed).
        public bool EmitPurchases { get; set; } = true;
        public bool EmitProtocols { get; set; } = true;

        // Записвай всяко генериране в архива. On by default — the archive is
        // what the PDF протоколи are built from later, so switching it off
        // throws away the only copy of the data.
        public bool ArchiveOnGenerate { get; set; } = true;
    }

    // A client of the „Чуждестранни документи" module.
    //
    // ===== Why it OWNS a PurchaseClient and a ProtocolClient =====
    // The module produces both outputs from one grid, and both writers are used
    // verbatim: PurchaseFileEmitter wants a PurchaseClient, ProtocolFileEmitter
    // wants a ProtocolClient, and every derived getter on PurchaseRow /
    // ProtocolRow reaches for the ACTIVE client of its own module. Re-deriving
    // either settings tree here would mean re-deriving both output specs, which
    // are argued at length in Purchases_Module.md and Protocols_Module.md.
    //
    // So a ForeignClient carries one of each as nested settings objects. They
    // are real PurchaseClient / ProtocolClient instances — the same settings
    // forms edit them — but they live in `Foreign*` tables and are NEVER handed
    // to PurchaseRepository or ProtocolRepository. A user of this module does
    // not appear in the purchases or protocols client dropdowns, and vice versa.
    //
    // ===== Why the settings are COPIED, not referenced =====
    // A reference would mean editing the чуждестранни settings silently changes
    // what the purchases module exports next month. The copy is taken once, on
    // creation, from whichever existing client the user points at — and from
    // then on the two are independent. That is the „copy from" the user asked
    // for: a head start, not a live link.
    public class ForeignClient
    {
        // 0 = not yet persisted.
        public long Id { get; set; }

        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }

        // Счетоводна папка — Row 1 field 7 on BOTH outputs. Held here and pushed
        // down into the two nested clients by SyncIdentity, so the user sets one
        // folder rather than two that can disagree.
        public decimal FolderId { get; set; }

        // Grid columns of the MERGED grid — a disjoint set from either module's,
        // since this grid shows both halves at once.
        public List<ColumnPreference> ColumnPreferences { get; set; }

        // The two nested settings trees. Never null after construction.
        public PurchaseClient Purchases { get; set; }
        public ProtocolClient Protocols { get; set; }

        public ForeignPreferences Preferences { get; set; }

        public ForeignClient(string name, string bulstat, string vatNumber)
        {
            Name = Normalize(name);
            Bulstat = Normalize(bulstat);
            VatNumber = Normalize(vatNumber);
            FolderId = 0m;

            ColumnPreferences = new List<ColumnPreference>();
            Preferences = new ForeignPreferences();

            // Both nested clients start from their own module's seed — the same
            // starting point a brand-new purchases / protocols client gets.
            Purchases = new PurchaseClient(Name, Bulstat, VatNumber);
            Protocols = new ProtocolClient(Name, Bulstat, VatNumber);

            SyncIdentity();
        }

        // Push the shared identity down into both nested clients.
        //
        // Load-bearing: the BULSTAT header line of each output file is read off
        // the nested client, and Row 1's счетоводна папка is seeded from its
        // FolderId. Called after construction, after the settings form, and
        // immediately before every Generate — cheap, and it makes „the two
        // halves disagreed about the ЕИК" unrepresentable.
        public void SyncIdentity()
        {
            if (Purchases != null)
            {
                Purchases.Id = Id;
                Purchases.Name = Name;
                Purchases.Bulstat = Bulstat;
                Purchases.VatNumber = VatNumber;
                Purchases.FolderId = FolderId;
            }

            if (Protocols != null)
            {
                Protocols.Id = Id;
                Protocols.Name = Name;
                Protocols.Bulstat = Bulstat;
                Protocols.VatNumber = VatNumber;
                Protocols.FolderId = FolderId;
            }
        }

        // ===== „Копирай настройките от…" =====
        //
        // Both take a client of the OTHER module and deep-copy its dictionaries
        // onto this one's nested settings. Every clone gets Id = 0 so the
        // Foreign tables insert fresh rows rather than colliding with the source
        // module's primary keys.
        //
        // The identity fields (name / ЕИК / ДДС № / папка) are deliberately NOT
        // copied — this client has its own, entered in the Add dialog. Only the
        // dictionaries and the output flags travel.

        public void CopyPurchaseSettingsFrom(PurchaseClient src)
        {
            if (src == null) return;

            var target = new PurchaseClient(Name, Bulstat, VatNumber);

            target.PaymentDefinitions.Clear();
            foreach (var d in src.PaymentDefinitions)
                if (d != null) target.PaymentDefinitions.Add(new PurchasePaymentDefinition(d));

            target.Treatments.Clear();
            foreach (var t in src.Treatments)
                if (t != null) target.Treatments.Add(new PurchaseTreatmentDefinition(t));

            target.VatSubstitutions.Clear();
            foreach (var v in src.VatSubstitutions)
                if (v != null)
                    target.VatSubstitutions.Add(new VatSubstitution
                    {
                        VatSearch = v.VatSearch,
                        VatSubstitute = v.VatSubstitute,
                        CounterpartyName = v.CounterpartyName,
                    });

            target.SupplierTreatments.Clear();
            foreach (var s in src.SupplierTreatments)
                if (s != null)
                    target.SupplierTreatments.Add(new PurchaseSupplierTreatment
                    {
                        SupplierKey = s.SupplierKey,
                        SupplierName = s.SupplierName,
                        TreatmentId = s.TreatmentId,
                    });

            target.SupplierIdentities.Clear();
            foreach (var s in src.SupplierIdentities)
                if (s != null)
                    target.SupplierIdentities.Add(new PurchaseSupplierIdentity
                    {
                        SupplierName = s.SupplierName,
                        Eik = s.Eik,
                        VatNumber = s.VatNumber,
                    });

            var sp = src.Preferences ?? new PurchasePreferences();
            target.Preferences = new PurchasePreferences
            {
                IncludeQuantities = sp.IncludeQuantities,
                EqualizeRow2 = sp.EqualizeRow2,
                AccountingDateEqualsDocDate = sp.AccountingDateEqualsDocDate,
                InferTreatmentFromAmounts = sp.InferTreatmentFromAmounts,
                ForeignHeaderOnly = sp.ForeignHeaderOnly,
                TreatmentLocked = sp.TreatmentLocked,
            };

            Purchases = target;
            SyncIdentity();
        }

        public void CopyProtocolSettingsFrom(ProtocolClient src)
        {
            if (src == null) return;

            var target = new ProtocolClient(Name, Bulstat, VatNumber);

            target.MarkerPresets.Clear();
            foreach (var p in src.MarkerPresets)
                if (p != null) target.MarkerPresets.Add(new ProtocolMarkerPreset(p));

            target.VatSubstitutions.Clear();
            foreach (var v in src.VatSubstitutions)
                if (v != null)
                    target.VatSubstitutions.Add(new VatSubstitution
                    {
                        VatSearch = v.VatSearch,
                        VatSubstitute = v.VatSubstitute,
                        CounterpartyName = v.CounterpartyName,
                    });

            target.SupplierGrounds.Clear();
            foreach (var g in src.SupplierGrounds)
                if (g != null)
                    target.SupplierGrounds.Add(new ProtocolSupplierGround
                    {
                        SupplierKey = g.SupplierKey,
                        SupplierName = g.SupplierName,
                        GroundId = g.GroundId,
                        CreditRight = g.CreditRight,
                    });

            var sp = src.Preferences ?? new ProtocolPreferences();
            target.Preferences = new ProtocolPreferences
            {
                // Номерацията НЕ се копира: „последен използван №" describes
                // what the source client has already filed, and inheriting it
                // would hand this client someone else's burnt numbers.
                LastDocumentId = "",
                AutoAdvanceNumbering = sp.AutoAdvanceNumbering,
                ProtocolDateEqualsDocumentDate = sp.ProtocolDateEqualsDocumentDate,
                AccountingDateEqualsDocumentDate = sp.AccountingDateEqualsDocumentDate,
                SkipBulgarianCounterparties = sp.SkipBulgarianCounterparties,
                DocumentTypeCode = sp.DocumentTypeCode,
                TaxDebitAccount = sp.TaxDebitAccount,
                TaxCreditAccount = sp.TaxCreditAccount,
                NoCreditDebitAccount = sp.NoCreditDebitAccount,
                OperationCode = sp.OperationCode,
                OperationName = sp.OperationName,
                OperationNamePurchases = sp.OperationNamePurchases,
                CommentPrefix = sp.CommentPrefix,
                CommentIncludeDate = sp.CommentIncludeDate,
                DefaultVatRate = sp.DefaultVatRate,
                GroundLocked = sp.GroundLocked,
                OutputVersion = sp.OutputVersion,
            };

            Protocols = target;
            SyncIdentity();
        }

        private static string Normalize(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "" : value.Trim();
        }

        public override string ToString() { return Name ?? string.Empty; }
    }
}
