using System;
using System.ComponentModel;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Protocols
{
    // Static spine of the protocols module — the third counterpart of AppState
    // and PurchaseAppState, kept entirely separate from both.
    //
    // Nothing here is touched by the other two lanes and nothing here reads
    // them: all three modules can be opened one after the other in a session
    // without any one's active client, data or import state leaking.
    //
    // Loading is LAZY (EnsureLoaded). A user who never opens the protocols
    // module never triggers ProtocolRepository.Initialize(), so their database
    // is left untouched — see the safety contract on ProtocolRepository.
    //
    // Web port: Clients belongs to the signed-in user; the per-run fields live in the
    // workspace's ProtocolSession (Web/Infrastructure/Sessions.cs).
    public static class ProtocolAppState
    {
        // Per signed-in user (Web/Infrastructure/Tenants.cs).
        public static BindingList<ProtocolClient> Clients => Tenants.Current.ProtocolClients;

        private static ProtocolSession S => SessionContext.Protocols;

        public static ProtocolClient ActiveClient
        {
            get => S.ActiveClient;
            set => S.ActiveClient = value;
        }

        public static ProtocolRowCollection CurrentData
        {
            get => S.CurrentData;
            set => S.CurrentData = value;
        }

        // The template used by the most recent dynamic import. Drives the grid
        // column preset (an unmapped optional column stays hidden) and the
        // post-import warnings — same role AppState.CurrentDynamicTemplate and
        // PurchaseAppState.CurrentTemplate play for their lanes.
        public static ImportTemplate CurrentTemplate
        {
            get => S.CurrentTemplate;
            set => S.CurrentTemplate = value;
        }

        // Временна таблица — rows the last import could not identify.
        // Held here rather than on the form so it survives a client switch and a
        // grid rebuild, exactly as the sales and purchases stores do.
        public static ProtocolMissingEikStore MissingEik => S.MissingEik;

        // Счетоводната дата за пакета — one date for every protocol in the
        // batch, since a protocol is declared in the period it is issued in and
        // a batch is one period. Held here rather than on the client because it
        // is per-run, not a setting: defaults to the first of the current month
        // and is re-entered on the form before each generate.
        public static DateTime BatchAccountingDate
        {
            get => S.BatchAccountingDate;
            set => S.BatchAccountingDate = value;
        }

        // Датата на протоколите за пакета — used ONLY when the client does not
        // derive it from the document date (ProtocolPreferences
        // .ProtocolDateEqualsDocumentDate). Per-run like the accounting date,
        // and for the same reason: it belongs to this batch, not to the client.
        public static DateTime BatchProtocolDate
        {
            get => S.BatchProtocolDate;
            set => S.BatchProtocolDate = value;
        }


        // First call opens the DB (creating the protocol tables if needed) and
        // loads the client list; later calls are no-ops. Seeds a starter client
        // when the list is empty so the grid always has something to bind to,
        // mirroring PurchaseAppState.
        public static void EnsureLoaded()
        {
            var tenant = Tenants.Current;
            lock (tenant.LoadLock)
            {
                if (!tenant.ProtocolsLoaded)
                {
                    ProtocolRepository.Initialize();
                    var loaded = ProtocolRepository.LoadAll();

                    if (loaded.Count == 0)
                    {
                        var seed = new ProtocolClient("ДЕМО КЛИЕНТ (Протоколи)", "000000000", "BG000000000");
                        ProtocolRepository.Save(seed);
                        loaded.Add(seed);
                    }

                    Clients.Clear();
                    foreach (var c in loaded)
                        Clients.Add(c);

                    tenant.ProtocolsLoaded = true;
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
            lock (tenant.LoadLock) { tenant.ProtocolsLoaded = false; }
        }
    }
}
