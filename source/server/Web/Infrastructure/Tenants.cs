using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // ===== Per-user data =====
    //
    // Every account is the web counterpart of one desktop installation: its own
    // clients, settings, dictionaries, templates and saved states, kept in its
    // own PostgreSQL schema (t_<user id>). The repositories name their tables
    // unqualified, so pointing the connection's search_path at that schema is
    // all the isolation takes — Db.Open() does it for the user of the current
    // request, and the repositories' SQL is untouched.
    //
    // The module client lists live here too, one set per user: the AppState
    // spines read the scope of the current request instead of process-wide
    // lists. Two tabs of the SAME user still share one list, as two windows of
    // one desktop install did.
    public sealed class TenantScope
    {
        public long UserId { get; }
        public string Schema { get; }

        // Guards the lazy loads below (EnsureLoaded of each spine).
        public readonly object LoadLock = new object();

        public readonly BindingList<Client> SalesClients = new BindingList<Client>();
        public bool SalesLoaded;

        public readonly BindingList<PurchaseClient> PurchaseClients = new BindingList<PurchaseClient>();
        public bool PurchasesLoaded;

        public readonly BindingList<ProtocolClient> ProtocolClients = new BindingList<ProtocolClient>();
        public bool ProtocolsLoaded;

        public readonly BindingList<ForeignClient> ForeignClients = new BindingList<ForeignClient>();
        public bool ForeignLoaded;

        // „Номенклатура документи" — loaded on first use (DocTypes.Current),
        // replaced by a NEW object when saved, which is what tells every row's
        // memo (DocTypeMemo) to resolve again.
        public DocTypeNomenclature DocTypes;

        public TenantScope(long userId)
        {
            UserId = userId;
            Schema = SchemaFor(userId);
        }

        public static string SchemaFor(long userId)
        {
            return "t_" + userId.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static class Tenants
    {
        private static readonly ConcurrentDictionary<long, TenantScope> All = new ConcurrentDictionary<long, TenantScope>();
        private static readonly AsyncLocal<TenantScope> Slot = new AsyncLocal<TenantScope>();

        public static TenantScope For(long userId)
        {
            return All.GetOrAdd(userId, id => new TenantScope(id));
        }

        // A deleted account: its cached lists go with it.
        public static void Forget(long userId)
        {
            TenantScope removed;
            All.TryRemove(userId, out removed);
        }

        // Fails closed: engine code that reaches for a client list outside a
        // signed-in request is a bug, never a reason to fall back to shared data.
        public static TenantScope Current
        {
            get
            {
                var t = Slot.Value;
                if (t == null) throw new InvalidOperationException("Няма влязъл потребител за тази заявка.");
                return t;
            }
        }

        public static TenantScope CurrentOrNull => Slot.Value;

        public static void Enter(TenantScope scope)
        {
            Slot.Value = scope;
        }

        public static void Exit()
        {
            Slot.Value = null;
        }
    }
}
