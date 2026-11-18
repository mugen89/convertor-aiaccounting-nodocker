using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.Purchases
{
    // Holding area („временна таблица") for imported purchase rows that arrived
    // without an ЕИК. Purchases counterpart of MissingEikStore.
    //
    // Those rows are NOT in PurchaseAppState.CurrentData — they never reach the
    // grid, the validator or the output file until the user gives them an ЕИК in
    // PurchaseMissingEikForm and adds them. Without this they would simply be
    // dropped by RemoveInvalidRows, and a source sheet with a partly-empty (or
    // entirely absent) ЕИК column would quietly lose documents.
    //
    // Nothing here is destructive: closing the review dialog leaves the rows
    // parked, and the form's „Редове без ЕИК (N)" button reopens the same set as
    // often as needed. A row leaves the store exactly once — when it is added.
    //
    // Lifetime is one import. Capture() resets first, so rows parked by one file
    // can never leak into the next. Nothing is persisted.
    //
    // Only the ЕИК leg is diverted here. Rows missing № документ or a parseable
    // date are still dropped upstream — those are spreadsheet artifacts
    // (subtotal / grand-total lines), not documents worth rescuing.
    public class PurchaseMissingEikStore
    {
        // Original position of every row of the import, pending or not, so an
        // added row goes back where it came from rather than at the end.
        // Reference-keyed: PurchaseRow has no identity field and does not
        // override Equals, which is exactly what we want.
        private readonly Dictionary<PurchaseRow, int> _originalIndex =
            new Dictionary<PurchaseRow, int>();

        private readonly List<PurchaseRow> _pending = new List<PurchaseRow>();

        private PurchaseRowCollection _target;

        public IReadOnlyList<PurchaseRow> Pending { get { return _pending; } }

        public int Count { get { return _pending.Count; } }

        public bool HasRows { get { return _pending.Count > 0; } }

        // True when the import template mapped no ЕИК column at all, as opposed
        // to "the column exists but some cells are blank". Only used to word the
        // review dialog's callout.
        public bool EikColumnMapped { get; private set; } = true;

        public void Reset()
        {
            _originalIndex.Clear();
            _pending.Clear();
            _target = null;
            EikColumnMapped = true;
        }

        // Moves every blank-ЕИК row out of `data` and into the store. Call AFTER
        // RemoveInvalidRows (so spreadsheet artifacts are already gone) and
        // AFTER RecalculateAll (so a rescued row's accounting fields are already
        // seeded — unlike the sales store, nothing further needs replaying here
        // because the purchases seed is entirely inside RecalculatePayment).
        public void Capture(PurchaseRowCollection data, bool eikColumnMapped)
        {
            Reset();
            if (data == null) return;

            _target = data;
            EikColumnMapped = eikColumnMapped;

            for (int i = 0; i < data.Items.Count; i++)
                _originalIndex[data.Items[i]] = i;

            foreach (var row in data.Items.Where(r => string.IsNullOrWhiteSpace(r.CounterpartyEIK)).ToList())
            {
                _pending.Add(row);
                data.Items.Remove(row);
            }
        }

        // Puts the given rows back into the collection they came from, each at
        // its original position relative to the rows still present, and drops
        // them from the store. Rows not in the store are ignored.
        //
        // Returns the rows actually added, so the caller can report a count.
        public List<PurchaseRow> Accept(IEnumerable<PurchaseRow> rows)
        {
            var added = new List<PurchaseRow>();
            if (rows == null || _target == null) return added;

            // Ascending original order, so a run of consecutive rescued rows
            // goes back in the order it was read from the file.
            var ordered = rows
                .Where(r => r != null && _pending.Contains(r))
                .OrderBy(OriginalIndexOf)
                .ToList();

            foreach (var row in ordered)
            {
                _target.Items.Insert(InsertPositionFor(row), row);
                _pending.Remove(row);

                // Re-seed: the row was outside the collection when the import's
                // RecalculateAll ran, and its ЕИК has just changed — which can
                // also change the ДДС № fallback the user relies on.
                row.RecalculatePayment();

                added.Add(row);
            }

            return added;
        }

        // Position that keeps the file's original order: just after the last
        // still-present row that came before this one. Rows the user deleted in
        // the meantime simply don't count, and a row whose predecessors are all
        // gone lands at the top.
        private int InsertPositionFor(PurchaseRow row)
        {
            int mine = OriginalIndexOf(row);

            int pos = 0;
            for (int i = 0; i < _target.Items.Count; i++)
                if (OriginalIndexOf(_target.Items[i]) < mine) pos = i + 1;

            return pos;
        }

        // Rows added by something other than an import have no recorded index;
        // treating them as "after everything" keeps them at the end rather than
        // scattering rescued rows around them.
        private int OriginalIndexOf(PurchaseRow row)
        {
            int idx;
            return _originalIndex.TryGetValue(row, out idx) ? idx : int.MaxValue;
        }
    }
}
