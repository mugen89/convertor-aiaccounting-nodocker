using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor
{
    // Holding area ("временна таблица") for dynamic-import rows that arrived
    // without an ЕИК.
    //
    // Those rows are NOT in AppState.CurrentData — they never reach the grid,
    // the validator, or the output file until the user gives them an ЕИК in
    // MissingEikForm and adds them. Nothing here is destructive: closing the
    // review dialog leaves the rows parked, and Form1's „Редове без ЕИК"
    // button reopens the same set as many times as needed. A row leaves the
    // store exactly once — when it is added to the real collection.
    //
    // Lifetime is one import. Every import runner calls Reset() before it
    // binds new data, so rows parked by a previous file can never leak into
    // the next one. Nothing is persisted — the store dies with the process.
    public class MissingEikStore
    {
        // Original position of every row of the import, pending or not. Used
        // to slot an added row back where it came from rather than at the end.
        // Reference-keyed: SourceContainer has no identity field and does not
        // override Equals, which is exactly what we want here.
        private readonly Dictionary<SourceContainer, int> _originalIndex =
            new Dictionary<SourceContainer, int>();

        private readonly List<SourceContainer> _pending = new List<SourceContainer>();

        private SourceContainerCollection _target;

        // Diary + Diff_Base seeding are applied to the whole import right after
        // it is bound; a row that joins later has missed that pass, so the seed
        // is captured here and replayed in Accept.
        private DDSDiaryDefinition _seedDiary;
        private bool _seedDiffBase;

        public IReadOnlyList<SourceContainer> Pending => _pending;

        public int Count => _pending.Count;

        public bool HasRows => _pending.Count > 0;

        // True when the import's template mapped no ЕИК column at all (as
        // opposed to "the column exists but some cells are blank"). Only used
        // to word MissingEikForm's callout.
        public bool EikColumnMapped { get; private set; } = true;

        public void Reset()
        {
            _originalIndex.Clear();
            _pending.Clear();
            _target = null;
            _seedDiary = null;
            _seedDiffBase = false;
            EikColumnMapped = true;
        }

        // Moves every row with a blank ЕИК out of `data` and into the store.
        // Call AFTER RemoveInvalidRows (so spreadsheet artifacts are already
        // gone) and BEFORE the seeding pass, passing the same seed values that
        // pass is about to use.
        public void Capture(
            SourceContainerCollection data,
            bool eikColumnMapped,
            DDSDiaryDefinition seedDiary,
            bool seedDiffBase)
        {
            Reset();
            if (data == null) return;

            _target = data;
            EikColumnMapped = eikColumnMapped;
            _seedDiary = seedDiary;
            _seedDiffBase = seedDiffBase;

            for (int i = 0; i < data.Items.Count; i++)
                _originalIndex[data.Items[i]] = i;

            foreach (var row in data.Items.Where(r => string.IsNullOrWhiteSpace(r.CounterpartyEIK)).ToList())
            {
                _pending.Add(row);
                data.Items.Remove(row);
            }
        }

        // Puts the given rows back into the collection they came from, each at
        // its original position relative to the rows that are still there, and
        // drops them from the store. Rows not in the store are ignored.
        //
        // Returns the rows actually added, so the caller can seed them.
        public List<SourceContainer> Accept(IEnumerable<SourceContainer> rows)
        {
            var added = new List<SourceContainer>();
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

                // Replay the seeding the row missed by not being in the
                // collection when the import ran. RecalculatePayment also
                // re-seeds FolderId from the active client, which is the same
                // value the rest of the import started with.
                row.RecalculatePayment();
                if (_seedDiary != null) row.SetDDSDiary(_seedDiary);
                row.Diff_Base_Bool = _seedDiffBase;

                added.Add(row);
            }

            return added;
        }

        // Position that keeps the file's original order: just after the last
        // still-present row that came before this one. Rows the user deleted
        // in the meantime simply don't count, and a row whose predecessors are
        // all gone lands at the top.
        private int InsertPositionFor(SourceContainer row)
        {
            int mine = OriginalIndexOf(row);

            int pos = 0;
            for (int i = 0; i < _target.Items.Count; i++)
            {
                if (OriginalIndexOf(_target.Items[i]) < mine) pos = i + 1;
            }
            return pos;
        }

        // Rows added to the collection by something other than an import have
        // no recorded index; treating them as "after everything" keeps them at
        // the end rather than scattering rescued rows around them.
        private int OriginalIndexOf(SourceContainer row)
        {
            int idx;
            return _originalIndex.TryGetValue(row, out idx) ? idx : int.MaxValue;
        }
    }
}
