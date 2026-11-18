using System.ComponentModel;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor
{
    // Web port: the client LIST belongs to the signed-in user (one desktop
    // install per account — Web/Infrastructure/Tenants.cs), shared by that
    // user's tabs as the desktop shared it between forms; every per-run field
    // below reads and writes the SalesSession of the workspace the current
    // request belongs to (Web/Infrastructure/Sessions.cs). The engine's call
    // sites are unchanged.
    public static class AppState
    {
        public static BindingList<Client> Clients => Tenants.Current.SalesClients;

        // Program.Main of the desktop build, per user and on first use: schema,
        // client list, a DEFAULT CLIENT when the list is empty.
        public static void EnsureLoaded()
        {
            var t = Tenants.Current;
            lock (t.LoadLock)
            {
                if (t.SalesLoaded) return;
                DB.ClientRepository.Initialize();
                var loaded = DB.ClientRepository.LoadAll();
                if (loaded.Count == 0)
                {
                    var seed = new Client("DEFAULT CLIENT", "000000000", "BG000000000");
                    DB.ClientRepository.Save(seed);
                    loaded.Add(seed);
                }
                t.SalesClients.Clear();
                foreach (var c in loaded) t.SalesClients.Add(c);
                t.SalesLoaded = true;
            }
        }

        private static SalesSession S => SessionContext.Sales;

        public static Client ActiveClient
        {
            get => S.ActiveClient;
            set => S.ActiveClient = value;
        }

        public static SourceContainerCollection CurrentData
        {
            get => S.CurrentData;
            set => S.CurrentData = value;
        }

        // Holding area for dynamic-import rows that arrived without an ЕИК.
        // These are deliberately NOT in CurrentData — they reach the grid only
        // once the user gives them an ЕИК in MissingEikForm and adds them.
        // Every import runner Reset()s it, so rows parked by one file never
        // leak into the next. See MissingEikStore.
        public static MissingEikStore MissingEik => S.MissingEik;

        public static DDSDiaryDefinition DefaultDDSDiary
        {
            get => S.DefaultDDSDiary;
            set => S.DefaultDDSDiary = value;
        }

        // Tracks which Excel import populated CurrentData this session.
        // null = nothing imported yet (treated like Static — column settings remain editable).
        // Drives Form1.RebuildGridColumns: Static / null -> client's stored ColumnPreferences;
        // any other value -> the matching preset from GridColumnCatalog.BuildImportPreset.
        // btnColumnSettings is enabled only when this is null or Static.
        public static ExcelImportSource? CurrentImportSource
        {
            get => S.CurrentImportSource;
            set => S.CurrentImportSource = value;
        }

        // Dynamic-import state. Only meaningful while CurrentImportSource ==
        // Dynamic; reset to defaults at the start of every non-Dynamic import
        // so the tint/preset doesn't leak across sources.
        //
        //   CurrentDynamicTemplate — the (possibly ad-hoc) template used for
        //     the current import. Drives GridColumnCatalog.BuildDynamicPreset
        //     so the optional Comment / MiscRelatedDocument / Subject_Location
        //     columns appear only when the template mapped them.
        //   DynamicVatFromEikFallback — true if CounterpartyVAT was unmapped
        //     and ExcelDynamicImport fell back to copying EIK. Drives the
        //     pale-amber VAT tint and the post-import warning dialog.
        public static ImportTemplate CurrentDynamicTemplate
        {
            get => S.CurrentDynamicTemplate;
            set => S.CurrentDynamicTemplate = value;
        }

        public static bool DynamicVatFromEikFallback
        {
            get => S.DynamicVatFromEikFallback;
            set => S.DynamicVatFromEikFallback = value;
        }

        // True when the Shterevi (CSV/TXT) import fell back to copying EIK into
        // CounterpartyVAT for at least one row. Drives the same post-import
        // warning + pale-amber VAT tint as DynamicVatFromEikFallback, but for
        // the Shterevi source. Reset on every non-Shterevi import.
        public static bool ShtereviVatFromEikFallback
        {
            get => S.ShtereviVatFromEikFallback;
            set => S.ShtereviVatFromEikFallback = value;
        }
    }
}
