using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace SchetiSalesConvertor
{
    // A BindingList<T> that a DataGridView can actually sort.
    //
    // Lives in the ROOT namespace, not in a module's, because two lanes now want
    // it: the „Чуждестранни документи" временна таблица and the sales module's
    // ДДС № речник. Both bind a grid the user has to work through by hand, and
    // both were unsortable for the same reason.
    //
    // ===== Why this exists =====
    // `BindingList<T>` reports `SupportsSortingCore = false`, so a bound
    // DataGridView disables header-click sorting entirely — no glyph, no
    // response. Everything else about it (change notification, the grid picking
    // up edits) is what we want, so the fix is the two overrides below rather
    // than a different collection type.
    //
    // The sort is IN PLACE on the underlying list, which matters: the dialog
    // maps a grid row back to its item through `DataBoundItem`, and anything
    // that replaced the list would break that mapping.
    //
    // Stable within a sort (List.Sort is not, so ties are broken by original
    // index) because a jumping row order on re-sort is exactly the thing that
    // makes a grid feel unlike a spreadsheet.
    public class SortableBindingList<T> : BindingList<T>
    {
        private bool _sorted;
        private ListSortDirection _direction = ListSortDirection.Ascending;
        private PropertyDescriptor _property;

        public SortableBindingList() { }

        public SortableBindingList(IList<T> items) : base(items) { }

        protected override bool SupportsSortingCore { get { return true; } }
        protected override bool IsSortedCore { get { return _sorted; } }
        protected override ListSortDirection SortDirectionCore { get { return _direction; } }
        protected override PropertyDescriptor SortPropertyCore { get { return _property; } }

        protected override void ApplySortCore(PropertyDescriptor property, ListSortDirection direction)
        {
            _property = property;
            _direction = direction;

            var items = Items as List<T>;
            if (items == null) return;

            // Decorate with the original index so equal keys keep their relative
            // order — List.Sort is unstable on its own.
            var indexed = new List<KeyValuePair<int, T>>(items.Count);
            for (int i = 0; i < items.Count; i++)
                indexed.Add(new KeyValuePair<int, T>(i, items[i]));

            int sign = direction == ListSortDirection.Descending ? -1 : 1;

            indexed.Sort((a, b) =>
            {
                int c = Compare(property.GetValue(a.Value), property.GetValue(b.Value));
                if (c != 0) return sign * c;
                return a.Key.CompareTo(b.Key);
            });

            items.Clear();
            foreach (var pair in indexed) items.Add(pair.Value);

            _sorted = true;
            OnListChanged(new ListChangedEventArgs(ListChangedType.Reset, -1));
        }

        protected override void RemoveSortCore()
        {
            _sorted = false;
            _property = null;
        }

        // Blank-last on ascending, whichever way the column is pointed.
        //
        // In this dialog the sortable columns are mostly identifiers and amounts
        // that are EMPTY on most rows — that is why the rows are in the holding
        // area at all. Sorting „ЕИК" and getting twenty blanks first would be a
        // useless sort, so nulls and empty strings always sink.
        private static int Compare(object x, object y)
        {
            bool xEmpty = IsEmpty(x);
            bool yEmpty = IsEmpty(y);

            if (xEmpty && yEmpty) return 0;
            if (xEmpty) return 1;
            if (yEmpty) return -1;

            var cx = x as IComparable;
            if (cx != null)
            {
                try { return cx.CompareTo(y); }
                catch { /* mixed types — fall through to text */ }
            }

            return string.Compare(x.ToString(), y.ToString(), StringComparison.CurrentCultureIgnoreCase);
        }

        private static bool IsEmpty(object v)
        {
            if (v == null) return true;
            var s = v as string;
            return s != null && s.Trim().Length == 0;
        }
    }
}
