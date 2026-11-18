using System;
using System.ComponentModel;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Foreign
{
    // Static spine of the „Чуждестранни документи" module — the fourth
    // counterpart of AppState / PurchaseAppState / ProtocolAppState.
    //
    // ===== The one place this module DOES touch the other two =====
    // Every derived getter on PurchaseRow and ProtocolRow reaches for the ACTIVE
    // client of its own module: PurchaseRow.AccountingDate reads
    // PurchaseAppState.ActiveClient for the «Сч. дата = дата на документа»
    // preference, PurchaseRow.TreatmentDisplay resolves labels against it,
    // ProtocolRow.GroundDisplay and the български skip rule read
    // ProtocolAppState.ActiveClient. Those statics are the modules' public
    // contract with their own row types, and re-deriving the row types to avoid
    // them would mean re-deriving both output specs.
    //
    // So while this module is open, Attach() POINTS those two statics at the
    // nested settings objects of the active ForeignClient, and Detach() puts the
    // originals back on close. That is a pointer swap and nothing more:
    //
    //   * it never calls PurchaseAppState.EnsureLoaded / ProtocolAppState
    //     .EnsureLoaded, so neither module's tables are created or read;
    //   * it never hands the nested clients to PurchaseRepository or
    //     ProtocolRepository, so nothing is written to their tables either;
    //   * it restores what it found, so a user who opens this module and then
    //     the purchases one finds their own client still selected.
    //
    // Web port: the per-run fields — and the Attach bookkeeping — live in the
    // workspace's ForeignSession. A „Чуждестранни документи" workspace is its own
    // tab, so the swap only ever touches that workspace's purchase / protocol
    // sessions, never another tab's.
    public static class ForeignAppState
    {
        // Per signed-in user (Web/Infrastructure/Tenants.cs).
        public static BindingList<ForeignClient> Clients => Tenants.Current.ForeignClients;

        private static ForeignSession S => SessionContext.Foreign;

        public static ForeignClient ActiveClient
        {
            get => S.ActiveClient;
            set => S.ActiveClient = value;
        }

        public static ForeignRowCollection CurrentData
        {
            get => S.CurrentData;
            set => S.CurrentData = value;
        }

        // The template used by the most recent dynamic import. Drives the grid
        // column preset (an unmapped optional column stays hidden) and the
        // post-import warnings — same role the other three lanes' template
        // fields play.
        public static ImportTemplate CurrentTemplate
        {
            get => S.CurrentTemplate;
            set => S.CurrentTemplate = value;
        }

        // Временна таблица — documents the last import could not identify (no
        // ЕИК AND no ДДС №). Held here rather than on the form so it survives a
        // client switch and a grid rebuild, exactly as the three sibling stores
        // do. See ForeignMissingEikStore for why „no ЕИК" alone is deliberately
        // NOT the rule on this module.
        public static ForeignMissingEikStore MissingEik => S.MissingEik;

        // True when the importer fell back to copying ЕИК into ДДС № for at
        // least one row. Drives the pale-amber VAT tint and the post-import
        // warning.
        //
        // ⚠ On THIS module it is more than cosmetic. The ЕИК → ДДС № fallback
        // writes a bare 9- or 13-digit value, which
        // PurchaseCounterpartyOrigin.IsBulgarian reads as БЪЛГАРСКИ — so on such
        // a file every document looks domestic, no протокол is produced and the
        // покупки file books input VAT that was never charged. Generate refuses
        // an empty протоколи result outright and says so.
        public static bool VatFromEikFallback
        {
            get => S.VatFromEikFallback;
            set => S.VatFromEikFallback = value;
        }

        // Счетоводната дата за пакета — one date for every протокол in the run,
        // since a протокол is declared in the period it is issued in and a batch
        // is one period. Per-run, not a setting, exactly as on the protocols
        // module.
        public static DateTime BatchAccountingDate
        {
            get => S.BatchAccountingDate;
            set => S.BatchAccountingDate = value;
        }

        // Датата на протоколите за пакета — used ONLY when the client does not
        // derive it from the document date.
        public static DateTime BatchProtocolDate
        {
            get => S.BatchProtocolDate;
            set => S.BatchProtocolDate = value;
        }


        // First call opens the DB (creating the Foreign tables if needed) and
        // loads the client list; later calls are no-ops. Seeds a starter client
        // when the list is empty so the grid always has something to bind to,
        // mirroring the other three modules.
        public static void EnsureLoaded()
        {
            var tenant = Tenants.Current;
            lock (tenant.LoadLock)
            {
                if (!tenant.ForeignLoaded)
                {
                    ForeignRepository.Initialize();
                    var loaded = ForeignRepository.LoadAll();

                    if (loaded.Count == 0)
                    {
                        var seed = new ForeignClient("ДЕМО КЛИЕНТ (Чуждестранни)", "000000000", "BG000000000");
                        ForeignRepository.Save(seed);
                        loaded.Add(seed);
                    }

                    Clients.Clear();
                    foreach (var c in loaded)
                        Clients.Add(c);

                    tenant.ForeignLoaded = true;
                }
            }

            if (ActiveClient == null || !Clients.Contains(ActiveClient))
                ActiveClient = Clients.Count > 0 ? Clients[0] : null;
        }

        // Forces the next EnsureLoaded() to re-read from the DB.
        public static void Invalidate()
        {
            var tenant = Tenants.Current;
            lock (tenant.LoadLock) { tenant.ForeignLoaded = false; }
        }

        // Point the two sibling modules' statics at this client's nested
        // settings. Idempotent — calling it again for a different client swaps
        // the pointers without losing what was originally saved, so a client
        // change inside the form does not have to Detach first.
        public static void Attach(ForeignClient client)
        {
            if (client == null) return;

            if (!S.Attached)
            {
                S.SavedPurchaseClient = PurchaseAppState.ActiveClient;
                S.SavedPurchaseData = PurchaseAppState.CurrentData;
                S.SavedProtocolClient = ProtocolAppState.ActiveClient;
                S.SavedProtocolData = ProtocolAppState.CurrentData;
                S.Attached = true;
            }

            client.SyncIdentity();

            PurchaseAppState.ActiveClient = client.Purchases;
            ProtocolAppState.ActiveClient = client.Protocols;

            // The two row collections are what PurchaseGridColumnCatalog's
            // treatment combo scans for labels that are hidden but in use. Point
            // them at this module's projections so a hidden-but-used treatment
            // still renders, and so nothing of the other modules' data is
            // visible from here.
            PurchaseAppState.CurrentData = CurrentData == null ? null : CurrentData.PurchaseProjection;
            ProtocolAppState.CurrentData = CurrentData == null ? null : CurrentData.ProtocolProjection;
        }

        // Re-point the projections after the data set changes (import, delete,
        // client switch). Cheap enough to call from anywhere that rebinds.
        public static void RefreshProjections()
        {
            if (!S.Attached) return;
            PurchaseAppState.CurrentData = CurrentData == null ? null : CurrentData.PurchaseProjection;
            ProtocolAppState.CurrentData = CurrentData == null ? null : CurrentData.ProtocolProjection;
        }

        // Put the sibling modules back exactly as they were found.
        public static void Detach()
        {
            if (!S.Attached) return;

            PurchaseAppState.ActiveClient = S.SavedPurchaseClient;
            PurchaseAppState.CurrentData = S.SavedPurchaseData;
            ProtocolAppState.ActiveClient = S.SavedProtocolClient;
            ProtocolAppState.CurrentData = S.SavedProtocolData;

            S.SavedPurchaseClient = null;
            S.SavedPurchaseData = null;
            S.SavedProtocolClient = null;
            S.SavedProtocolData = null;
            S.Attached = false;
        }
    }
}
