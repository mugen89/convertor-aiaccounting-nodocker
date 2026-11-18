using System.ComponentModel;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Purchases
{
    // Static spine of the purchases module — the counterpart of AppState, kept
    // entirely separate from it.
    //
    // Nothing here is touched by the sales lane and nothing here reads AppState:
    // the two modules can be open one after the other in a session without
    // either one's active client, data or import state leaking into the other.
    //
    // Loading is LAZY (EnsureLoaded). A user who never opens the purchases
    // module never triggers PurchaseRepository.Initialize(), so their database
    // is left untouched — see the safety contract on PurchaseRepository.
    //
    // Web port: Clients belongs to the signed-in user; the per-run fields live in the
    // workspace's PurchaseSession (Web/Infrastructure/Sessions.cs).
    public static class PurchaseAppState
    {
        // Per signed-in user (Web/Infrastructure/Tenants.cs).
        public static BindingList<PurchaseClient> Clients => Tenants.Current.PurchaseClients;

        private static PurchaseSession S => SessionContext.Purchases;

        public static PurchaseClient ActiveClient
        {
            get => S.ActiveClient;
            set => S.ActiveClient = value;
        }

        public static PurchaseRowCollection CurrentData
        {
            get => S.CurrentData;
            set => S.CurrentData = value;
        }

        // Holding area for imported rows that arrived without an ЕИК. These are
        // deliberately NOT in CurrentData — they reach the grid only once the
        // user gives them an ЕИК in PurchaseMissingEikForm and adds them. Every
        // import Capture()s into it, so rows parked by one file never leak into
        // the next. See PurchaseMissingEikStore.
        public static PurchaseMissingEikStore MissingEik => S.MissingEik;

        // The template used by the most recent dynamic import. Drives the grid
        // column preset (an unmapped optional column stays hidden) and the
        // post-import warnings — same role AppState.CurrentDynamicTemplate plays
        // for sales.
        public static ImportTemplate CurrentTemplate
        {
            get => S.CurrentTemplate;
            set => S.CurrentTemplate = value;
        }

        // True when the importer fell back to copying ЕИК into ДДС № for at
        // least one row. Drives the pale-amber VAT tint and the post-import
        // warning, exactly as on the sales side.
        public static bool VatFromEikFallback
        {
            get => S.VatFromEikFallback;
            set => S.VatFromEikFallback = value;
        }


        // First call opens the DB (creating the purchases tables if needed) and
        // loads the client list; later calls are no-ops. Seeds a starter client
        // when the list is empty so the grid always has something to bind to,
        // mirroring Program.Main's DEFAULT CLIENT behaviour on the sales side.
        //
        // Web port: the active client is per workspace, so a workspace that has
        // none yet (first visit) gets the first client of the user's list.
        public static void EnsureLoaded()
        {
            var tenant = Tenants.Current;
            lock (tenant.LoadLock)
            {
                if (!tenant.PurchasesLoaded)
                {
                    PurchaseRepository.Initialize();
                    var loaded = PurchaseRepository.LoadAll();

                    if (loaded.Count == 0)
                    {
                        var seed = new PurchaseClient("ДЕМО КЛИЕНТ (Покупки)", "000000000", "BG000000000");
                        PurchaseRepository.Save(seed);
                        loaded.Add(seed);
                    }

                    Clients.Clear();
                    foreach (var c in loaded)
                        Clients.Add(c);

                    tenant.PurchasesLoaded = true;
                }
            }

            if (ActiveClient == null || !Clients.Contains(ActiveClient))
                ActiveClient = Clients.Count > 0 ? Clients[0] : null;
        }

        // Forces the next EnsureLoaded() to re-read from the DB. Used after a
        // client is added or deleted so the in-memory list can't drift from
        // storage.
        public static void Invalidate()
        {
            var tenant = Tenants.Current;
            lock (tenant.LoadLock) { tenant.PurchasesLoaded = false; }
        }
    }
}
