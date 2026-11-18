using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // A workspace is one browser tab's working set for one module — the web
    // counterpart of one open desktop window. It owns the SessionSet the engine
    // statics resolve to, stable ids for the grid rows, the undo journal and
    // whatever per-module scratch state a lane needs (an AI batch, uploaded
    // files, the last generated archive).
    //
    // Workspaces live in memory, exactly as the desktop's working data lived in
    // the process: imported rows were never persisted there either. Saved states
    // (checkpoints) are the explicit, persisted way back — see Sales/Checkpoints.
    public sealed class Workspace
    {
        public string Id { get; }
        public string Module { get; }
        public long UserId { get; private set; }
        // A visitor without an account (AI Accounting lanes only — see Guests):
        // UserId is 0 then, and this is the visitor's id.
        public string GuestId { get; private set; }
        public bool IsGuest => GuestId != null;

        // The visitor signed in: the tab now belongs to the account.
        internal void AdoptBy(long userId)
        {
            UserId = userId;
            GuestId = null;
        }
        public SessionSet Sessions { get; } = new SessionSet();
        public RowIdMap Rows { get; } = new RowIdMap();
        public GridUndoStack Undo { get; } = new GridUndoStack();
        public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

        // Per-module state that is not part of the engine's SessionSet.
        private readonly Dictionary<string, object> _bag = new Dictionary<string, object>(StringComparer.Ordinal);

        public Workspace(long userId, string id, string module, string guestId = null)
        {
            UserId = userId;
            Id = id;
            Module = module;
            GuestId = guestId;
        }

        public T Get<T>(string key) where T : class
        {
            object v;
            return _bag.TryGetValue(key, out v) ? v as T : null;
        }

        public T GetOrAdd<T>(string key, Func<T> create) where T : class
        {
            object v;
            if (_bag.TryGetValue(key, out v) && v is T t) return t;
            var created = create();
            _bag[key] = created;
            return created;
        }

        public void Set(string key, object value)
        {
            if (value == null) _bag.Remove(key);
            else _bag[key] = value;
        }
    }

    public static class Workspaces
    {
        private static readonly ConcurrentDictionary<string, Workspace> All =
            new ConcurrentDictionary<string, Workspace>(StringComparer.Ordinal);

        // Idle workspaces are dropped after this long. A tab left open over a
        // weekend comes back empty, as a desktop window closed over the weekend
        // would — the checkpoints are what survive.
        private static readonly TimeSpan IdleLimit = TimeSpan.FromHours(36);

        // Keyed by user as well: a tab id is chosen by the browser, so it can
        // never reach another account's working set.
        public static Workspace Get(long userId, string id, string module, out bool created)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 80)
                throw new ApiException("Липсва идентификатор на работната сесия.");

            string key = userId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + module + ":" + id;
            bool made = false;
            var ws = All.GetOrAdd(key, _ => { made = true; return new Workspace(userId, id, module); });
            created = made;
            ws.LastSeenUtc = DateTime.UtcNow;
            return ws;
        }

        // A visitor's tab (AI Accounting lanes only). Its own key space ("g:…"),
        // which a user id prefix ("<digits>:") can never match. Visitors share
        // a cap: the least recently used visitor workspace makes room.
        private const int MaxGuestWorkspaces = 300;
        private const string GuestPrefix = "g:";

        public static Workspace GetGuest(string guestId, string id, string module, out bool created)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 80)
                throw new ApiException("Липсва идентификатор на работната сесия.");
            if (string.IsNullOrEmpty(guestId))
                throw new ApiException("Липсва идентификатор на посетителя.");

            string key = GuestPrefix + guestId + ":" + module + ":" + id;
            Workspace ws;
            created = false;
            if (!All.TryGetValue(key, out ws))
            {
                var guests = All.Where(kv => kv.Key.StartsWith(GuestPrefix, StringComparison.Ordinal)).ToList();
                if (guests.Count >= MaxGuestWorkspaces)
                    foreach (var old in guests.OrderBy(kv => kv.Value.LastSeenUtc).Take(guests.Count - MaxGuestWorkspaces + 1))
                        All.TryRemove(old.Key, out _);
                bool made = false;
                ws = All.GetOrAdd(key, _ => { made = true; return new Workspace(0, id, module, guestId); });
                created = made;
            }
            ws.LastSeenUtc = DateTime.UtcNow;
            return ws;
        }

        // Sign-in from a page a visitor was working on: the visitor's open tabs
        // (AI Accounting lanes — the only ones a visitor has) carry over to the
        // account, so a half-done conversion is not lost by signing in. A tab
        // the account already has keeps the account's.
        public static int AdoptGuest(string guestId, long userId)
        {
            if (string.IsNullOrEmpty(guestId)) return 0;
            string prefix = GuestPrefix + guestId + ":";
            string owner = userId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
            int n = 0;
            foreach (var kv in All.ToArray())
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string key = owner + kv.Key.Substring(prefix.Length);
                Workspace ws;
                if (All.ContainsKey(key) || !All.TryRemove(kv.Key, out ws)) continue;
                ws.AdoptBy(userId);
                All[key] = ws;
                n++;
            }
            return n;
        }

        public static bool HasGuest(string guestId, string id, string module)
        {
            return All.ContainsKey(GuestPrefix + guestId + ":" + module + ":" + id);
        }

        public static int GuestCount()
        {
            return All.Keys.Count(k => k.StartsWith(GuestPrefix, StringComparison.Ordinal));
        }

        // A deleted or blocked account: its open tabs lose their working sets.
        public static void DropUser(long userId)
        {
            string prefix = userId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
            foreach (var key in All.Keys.ToArray())
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    All.TryRemove(key, out _);
        }

        public static int CountFor(long userId)
        {
            string prefix = userId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
            return All.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        public static void Sweep()
        {
            var cutoff = DateTime.UtcNow - IdleLimit;
            var guestCutoff = DateTime.UtcNow - Guests.GuestIdle;
            foreach (var kv in All.ToArray())
                if (kv.Value.LastSeenUtc < (kv.Value.IsGuest ? guestCutoff : cutoff))
                    All.TryRemove(kv.Key, out _);
        }
    }

    // Stable integer ids for row objects, so the browser can address a row
    // across requests. Keyed by reference — the engine's row types have no
    // identity of their own (and SourceContainer must not grow one: the
    // checkpoint format and the reflective search both walk its properties).
    public sealed class RowIdMap
    {
        private readonly Dictionary<object, int> _ids = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, object> _rows = new Dictionary<int, object>();
        private int _next = 1;

        public int IdOf(object row)
        {
            int id;
            if (_ids.TryGetValue(row, out id)) return id;
            id = _next++;
            _ids[row] = id;
            _rows[id] = row;
            return id;
        }

        public T Find<T>(int id) where T : class
        {
            object row;
            return _rows.TryGetValue(id, out row) ? row as T : null;
        }

        public List<T> FindMany<T>(IEnumerable<int> ids) where T : class
        {
            var list = new List<T>();
            if (ids == null) return list;
            var seen = new HashSet<int>();
            foreach (var id in ids)
            {
                if (!seen.Add(id)) continue;
                var row = Find<T>(id);
                if (row != null) list.Add(row);
            }
            return list;
        }

        // Forget every row that is no longer part of the live set. Called when
        // the full state is serialised, so the map never pins rows an import or
        // a delete has discarded.
        public void Retain(IEnumerable<object> live)
        {
            var keep = new HashSet<object>(live ?? Enumerable.Empty<object>(), ReferenceEqualityComparer.Instance);
            foreach (var kv in _ids.ToList())
            {
                if (keep.Contains(kv.Key)) continue;
                _ids.Remove(kv.Key);
                _rows.Remove(kv.Value);
            }
        }
    }

    // A user-facing refusal: rendered by the browser as a warning dialog with
    // this text, never as a crash.
    public sealed class ApiException : Exception
    {
        public string Title { get; }
        public int Status { get; }

        public ApiException(string message, string title = null, int status = 400) : base(message)
        {
            Title = title ?? "Внимание";
            Status = status;
        }
    }
}
