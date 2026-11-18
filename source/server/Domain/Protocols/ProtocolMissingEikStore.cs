using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor.Protocols
{
    // Временна таблица for imported protocol rows that arrived without a usable
    // supplier identifier. Third sibling of MissingEikStore (sales) and
    // PurchaseMissingEikStore (purchases), and it follows their contract exactly.
    //
    // Those rows are NOT in ProtocolAppState.CurrentData — they never reach the
    // grid, the previews, the numbering or the output file until the user gives
    // them an identifier in ProtocolMissingEikForm and adds them. Without this
    // they would simply be dropped by RemoveInvalidRows, and a source sheet with
    // a partly-empty (or entirely absent) ЕИК column would quietly lose
    // documents from a ДДС declaration.
    //
    // ===== What „missing" means here =====
    // Since 2026-09-04 ЕИК is the mandatory identifier and ДДС № is derived from
    // it, so a row is parked when it has NEITHER — no ЕИК and no ДДС №. Keying
    // on the ЕИК alone (as the purchases store does) would park every row of a
    // file that carries only ДДС numbers, which is a perfectly good file.
    //
    // Nothing here is destructive: closing the review dialog leaves the rows
    // parked, and the form's „Редове без ЕИК (N)" button reopens the same set as
    // often as needed. A row leaves the store exactly once — when it is added.
    //
    // Lifetime is one import. Capture() resets first, so rows parked by one file
    // can never leak into the next. Nothing is persisted.
    //
    // Only the identifier leg is diverted here. Rows missing a parseable
    // document date are still dropped upstream — those are spreadsheet artifacts
    // (subtotal / grand-total lines), not documents worth rescuing, and a row
    // with no document date could not seed a protocol date anyway.
    public class ProtocolMissingEikStore
    {
        // Original position of every row of the import, pending or not, so an
        // added row goes back where it came from rather than at the end.
        // Reference-keyed: ProtocolRow has no identity field and does not
        // override Equals, which is exactly what we want.
        private readonly Dictionary<ProtocolRow, int> _originalIndex =
            new Dictionary<ProtocolRow, int>();

        private readonly List<ProtocolRow> _pending = new List<ProtocolRow>();

        private ProtocolRowCollection _target;
        private ProtocolClient _client;

        public IReadOnlyList<ProtocolRow> Pending { get { return _pending; } }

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

        // Moves every unidentifiable row out of `data` and into the store. Call
        // AFTER RemoveInvalidRows (so spreadsheet artifacts are already gone) and
        // AFTER RecalculateAll (so a rescued row's ground, amounts and dates are
        // already seeded), and BEFORE Renumber — a parked row must not consume a
        // protocol number.
        public void Capture(ProtocolRowCollection data, ProtocolClient client, bool eikColumnMapped)
        {
            Reset();
            if (data == null) return;

            _target = data;
            _client = client;
            EikColumnMapped = eikColumnMapped;

            for (int i = 0; i < data.Items.Count; i++)
                _originalIndex[data.Items[i]] = i;

            foreach (var row in data.Items.Where(IsUnidentified).ToList())
            {
                _pending.Add(row);
                data.Items.Remove(row);
            }
        }

        // A protocol's counterparty is routinely a FOREIGN supplier, so having
        // one identifier and not the other is normal and must not park the row.
        // Only a row with neither is unusable.
        public static bool IsUnidentified(ProtocolRow row)
        {
            return row != null
                && string.IsNullOrWhiteSpace(row.SupplierEik)
                && string.IsNullOrWhiteSpace(row.SupplierVat);
        }

        // Puts the given rows back into the collection they came from, each at
        // its original position relative to the rows still present, and drops
        // them from the store. Rows not in the store are ignored.
        //
        // Returns the rows actually added, so the caller can report a count.
        public List<ProtocolRow> Accept(IEnumerable<ProtocolRow> rows)
        {
            var added = new List<ProtocolRow>();
            if (rows == null || _target == null) return added;

            // Ascending original order, so a run of consecutive rescued rows
            // goes back in the order it was read from the file.
            var ordered = rows
                .Where(r => r != null && _pending.Contains(r))
                .OrderBy(OriginalIndexOf)
                .ToList();

            foreach (var row in ordered)
            {
                // The ДДС № is derived from the ЕИК, so a row rescued by typing
                // only an ЕИК still needs the copy made — and cleaned, exactly
                // as the importer would have done it.
                if (string.IsNullOrWhiteSpace(row.SupplierVat)
                    && !string.IsNullOrWhiteSpace(row.SupplierEik))
                    row.SupplierVat = ProtocolExcelDynamicImport.CleanIdentifier(row.SupplierEik);

                _target.Items.Insert(InsertPositionFor(row), row);
                _pending.Remove(row);

                added.Add(row);
            }

            // Re-seed once for the whole batch rather than per row: the rescued
            // rows were outside the collection when the import's RecalculateAll
            // ran, so their ground, amounts, operation and dates are unset.
            // RecalculateAll is idempotent, so re-running it over the rows that
            // were already there costs a pass and changes nothing.
            if (added.Count > 0 && _client != null)
                _target.RecalculateAll(_client);

            return added;
        }

        // Position that keeps the file's original order: just after the last
        // still-present row that came before this one. Rows the user deleted in
        // the meantime simply don't count, and a row whose predecessors are all
        // gone lands at the top.
        private int InsertPositionFor(ProtocolRow row)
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
        private int OriginalIndexOf(ProtocolRow row)
        {
            int idx;
            return _originalIndex.TryGetValue(row, out idx) ? idx : int.MaxValue;
        }
    }
}
