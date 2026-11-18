using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.Foreign
{
    // Временна таблица for imported documents that arrived without a usable
    // counterparty identifier. Fourth sibling of MissingEikStore (sales),
    // PurchaseMissingEikStore (purchases) and ProtocolMissingEikStore, and it
    // follows their contract.
    //
    // Those rows are NOT in ForeignAppState.CurrentData — they never reach the
    // grid, the previews, the numbering, either output file or the archive until
    // the user gives them an identifier here and adds them. Without this they
    // would be dropped by RemoveInvalidRows, and a source sheet with a partly
    // empty (or entirely absent) ЕИК column would quietly lose documents from a
    // ДДС declaration.
    //
    // ===== What „missing" means on THIS module =====
    // A row is parked when it has NEITHER an ЕИК NOR a ДДС №.
    //
    // Not „no ЕИК" — that is the purchases rule and it would be actively wrong
    // here. The counterparty on a чуждестранен документ is a foreign supplier
    // that routinely has no Bulgarian ЕИК at all; its identifier IS the ДДС/VAT
    // number. Keying on the ЕИК alone would park every row of a perfectly good
    // foreign invoice list — i.e. the entire normal case of this module.
    //
    // ===== What is deliberately NOT parked =====
    // A row carrying only an ЕИК. It is identified, so it belongs in the grid —
    // even though the ЕИК → ДДС № fallback makes it read as БЪЛГАРСКИ and it
    // will therefore produce no протокол. That is a classification question, not
    // an identity one: it is surfaced by the „БГ контрагент" column, the amber
    // ДДС № tint, the post-import warning and Generate's refusal of an empty
    // протоколи result. Diverting such rows here instead would hide a whole
    // legitimately-Bulgarian batch behind a dialog.
    //
    // Nothing here is destructive by accident: closing the review dialog leaves
    // the rows parked and the „Редове без ЕИК (N)" button reopens the same set
    // as often as needed. A row leaves the store exactly twice-over: when it is
    // added, or when the user explicitly discards it (Discard).
    //
    // Lifetime is one import. Capture() resets first, so rows parked by one file
    // can never leak into the next. Nothing is persisted.
    public class ForeignMissingEikStore
    {
        // Original position of every row of the import, pending or not, so an
        // added row goes back where it came from rather than at the end.
        // Reference-keyed: ForeignRow has no identity field and does not override
        // Equals, which is exactly what we want.
        private readonly Dictionary<ForeignRow, int> _originalIndex =
            new Dictionary<ForeignRow, int>();

        private readonly List<ForeignRow> _pending = new List<ForeignRow>();

        private ForeignRowCollection _target;
        private ForeignClient _client;

        public IReadOnlyList<ForeignRow> Pending { get { return _pending; } }

        public int Count { get { return _pending.Count; } }

        public bool HasRows { get { return _pending.Count > 0; } }

        // True when the import template mapped no ЕИК column at all, as opposed
        // to „the column exists but some cells are blank". Only used to word the
        // review dialog's callout.
        public bool EikColumnMapped { get; private set; } = true;

        public void Reset()
        {
            _originalIndex.Clear();
            _pending.Clear();
            _target = null;
            _client = null;
            EikColumnMapped = true;
        }

        // Moves every unidentifiable row out of `data` and into the store.
        //
        // Call AFTER RemoveInvalidRows (so spreadsheet artifacts are already
        // gone) and AFTER RecalculateAll (so a rescued row's третиране, основание
        // and dates are already seeded), and BEFORE Renumber — a parked row must
        // not burn a протокол number.
        public void Capture(ForeignRowCollection data, ForeignClient client, bool eikColumnMapped)
        {
            Reset();
            if (data == null) return;

            _target = data;
            _client = client;
            EikColumnMapped = eikColumnMapped;

            for (int i = 0; i < data.Items.Count; i++)
                _originalIndex[data.Items[i]] = i;

            var doomed = data.Items.Where(IsUnidentified).ToList();
            if (doomed.Count == 0) return;

            foreach (var row in doomed)
            {
                _pending.Add(row);
                data.Items.Remove(row);
            }

            // The row LIST changed, so the cached purchases/протоколи projections
            // are stale — they would still hand the emitters the parked rows.
            data.Invalidate();
        }

        // Neither identifier = unusable. See the class comment for why having one
        // and not the other is normal here and must not park the row.
        public static bool IsUnidentified(ForeignRow row)
        {
            return row != null
                && string.IsNullOrWhiteSpace(row.SupplierEIK)
                && string.IsNullOrWhiteSpace(row.SupplierVAT);
        }

        // Puts the given rows back into the collection they came from, each at
        // its original position relative to the rows still present, and drops
        // them from the store. Rows not in the store are ignored.
        //
        // Returns the rows actually added, so the caller can report a count.
        public List<ForeignRow> Accept(IEnumerable<ForeignRow> rows)
        {
            var added = new List<ForeignRow>();
            if (rows == null || _target == null) return added;

            // Ascending original order, so a run of consecutive rescued rows goes
            // back in the order it was read from the file.
            var ordered = rows
                .Where(r => r != null && _pending.Contains(r))
                .OrderBy(OriginalIndexOf)
                .ToList();

            foreach (var row in ordered)
            {
                // Whichever identifier is missing takes the other — the same
                // fallback THIS module's importer applies, so a rescued row is
                // indistinguishable from one that arrived complete.
                //
                // ⚠ A row rescued with an ЕИК only therefore reads as БЪЛГАРСКИ
                // and produces no протокол. That is the documented consequence of
                // the fallback, not a bug in the rescue; the dialog says so and
                // the „БГ контрагент" column shows it the moment the row lands.
                if (string.IsNullOrWhiteSpace(row.SupplierVAT)
                    && !string.IsNullOrWhiteSpace(row.SupplierEIK))
                    row.SupplierVAT = row.SupplierEIK;

                _target.Items.Insert(InsertPositionFor(row), row);
                _pending.Remove(row);

                added.Add(row);
            }

            if (added.Count == 0) return added;

            _target.Invalidate();

            // Re-seed ONLY the rescued rows.
            //
            // The protocols module re-runs RecalculateAll over the whole
            // collection here. This one deliberately does not: that call discards
            // every grid edit on every row, and rescuing one late document is
            // exactly the moment a user has already spent time correcting the
            // rest. The rescued rows were outside the collection when the
            // import's RecalculateAll ran, so they — and only they — need it.
            //
            // Called even when _client is null, and that is not carelessness:
            // the pass also seeds the протокол's DATE, which needs no client
            // (with none, SeedProtocolDates falls back to default preferences and
            // takes the document's own date). Guarding it on the client left a
            // rescued row with no протокол date — i.e. silently producing no
            // протокол at all — which is precisely the outcome this holding area
            // exists to prevent.
            _target.RecalculateRows(_client, added);

            return added;
        }

        // Permanently drops the given rows. The escape hatch for source lines
        // that are not documents at all and should never reach either file —
        // without it, a batch with three such lines can never be exported with
        // the holding area empty, and the user is left unsure whether they lost
        // something.
        //
        // Destructive, so the caller confirms first. Returns how many were
        // dropped.
        public int Discard(IEnumerable<ForeignRow> rows)
        {
            if (rows == null) return 0;

            int dropped = 0;
            foreach (var row in rows.Where(r => r != null).ToList())
            {
                if (!_pending.Remove(row)) continue;
                _originalIndex.Remove(row);
                dropped++;
            }

            return dropped;
        }

        // Position that keeps the file's original order: just after the last
        // still-present row that came before this one. Rows the user deleted in
        // the meantime simply don't count, and a row whose predecessors are all
        // gone lands at the top.
        private int InsertPositionFor(ForeignRow row)
        {
            int mine = OriginalIndexOf(row);

            int pos = 0;
            for (int i = 0; i < _target.Items.Count; i++)
                if (OriginalIndexOf(_target.Items[i]) < mine) pos = i + 1;

            return pos;
        }

        // Rows added by something other than an import have no recorded index;
        // treating them as „after everything" keeps them at the end rather than
        // scattering rescued rows around them.
        private int OriginalIndexOf(ForeignRow row)
        {
            int idx;
            return _originalIndex.TryGetValue(row, out idx) ? idx : int.MaxValue;
        }
    }
}
