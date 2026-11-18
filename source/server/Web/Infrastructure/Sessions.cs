using System;
using System.Threading;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // ===== Per-workspace engine state =====
    //
    // The desktop engine keeps its working set in four static "spines"
    // (AppState, PurchaseAppState, ProtocolAppState, ForeignAppState) — one
    // window, one user, one set of statics. In the web build every browser tab
    // owns a workspace, and each workspace owns one SessionSet: the same fields,
    // held per workspace instead of per process.
    //
    // The statics are kept as the engine's API (dozens of engine call sites read
    // AppState.ActiveClient and friends), but their per-run fields now read and
    // write the SessionSet that SessionContext points at for the current
    // request. The client LISTS belong to the signed-in user (Tenants.cs) and
    // are shared by that user's tabs, exactly as the desktop shared one list
    // between every form: settings edited in one tab are the same objects every
    // other tab of the same user is using.

    public sealed class SalesSession
    {
        public Client ActiveClient;
        public SourceContainerCollection CurrentData;
        public readonly MissingEikStore MissingEik = new MissingEikStore();
        public DDSDiaryDefinition DefaultDDSDiary;
        public ExcelImportSource? CurrentImportSource;
        public ImportTemplate CurrentDynamicTemplate;
        public bool DynamicVatFromEikFallback;
        public bool ShtereviVatFromEikFallback;
    }

    public sealed class PurchaseSession
    {
        public PurchaseClient ActiveClient;
        public PurchaseRowCollection CurrentData;
        public readonly PurchaseMissingEikStore MissingEik = new PurchaseMissingEikStore();
        public ImportTemplate CurrentTemplate;
        public bool VatFromEikFallback;
    }

    public sealed class ProtocolSession
    {
        public ProtocolClient ActiveClient;
        public ProtocolRowCollection CurrentData;
        public ImportTemplate CurrentTemplate;
        public readonly ProtocolMissingEikStore MissingEik = new ProtocolMissingEikStore();
        public DateTime BatchAccountingDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        public DateTime BatchProtocolDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    }

    public sealed class ForeignSession
    {
        public ForeignClient ActiveClient;
        public ForeignRowCollection CurrentData;
        public ImportTemplate CurrentTemplate;
        public readonly ForeignMissingEikStore MissingEik = new ForeignMissingEikStore();
        public bool VatFromEikFallback;
        public DateTime BatchAccountingDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        public DateTime BatchProtocolDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        // ForeignAppState.Attach/Detach bookkeeping (what Attach displaced).
        public PurchaseClient SavedPurchaseClient;
        public PurchaseRowCollection SavedPurchaseData;
        public ProtocolClient SavedProtocolClient;
        public ProtocolRowCollection SavedProtocolData;
        public bool Attached;
    }

    public sealed class SessionSet
    {
        public readonly SalesSession Sales = new SalesSession();
        public readonly PurchaseSession Purchases = new PurchaseSession();
        public readonly ProtocolSession Protocols = new ProtocolSession();
        public readonly ForeignSession Foreign = new ForeignSession();
    }

    // Which SessionSet the statics resolve to on this logical call flow.
    public static class SessionContext
    {
        private static readonly AsyncLocal<SessionSet> Slot = new AsyncLocal<SessionSet>();

        // Used for work that runs outside any workspace (startup seeding,
        // template management). Never holds imported data for long.
        private static readonly SessionSet Detached = new SessionSet();

        public static SessionSet Current
        {
            get { return Slot.Value ?? Detached; }
        }

        public static void Enter(SessionSet set)
        {
            Slot.Value = set;
        }

        public static void Exit()
        {
            Slot.Value = null;
        }

        public static SalesSession Sales => Current.Sales;
        public static PurchaseSession Purchases => Current.Purchases;
        public static ProtocolSession Protocols => Current.Protocols;
        public static ForeignSession Foreign => Current.Foreign;
    }
}
