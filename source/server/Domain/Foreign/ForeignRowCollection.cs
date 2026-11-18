using System;
using System.Collections.Generic;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Foreign
{
    // The imported document set of the „Чуждестранни документи" module.
    //
    // ===== The two projections =====
    // The collection holds ForeignRows, but both emitters want their own
    // module's collection type. Rather than copying data across at Generate
    // time — which is where a merged module would start to drift — the two
    // projections are VIEWS over the very same PurchaseRow / ProtocolRow
    // objects the grid is editing:
    //
    //   PurchaseProjection.Items[i] is ReferenceEquals(Items[i].Purchase)
    //   ProtocolProjection.Items[i] is ReferenceEquals(Items[i].Protocol)
    //
    // So a grid edit is visible to the emitters with no copy step, and there is
    // no second source of truth to keep in sync. They are rebuilt (not mutated)
    // whenever the row list changes, which is what Invalidate marks.
    //
    // Both projections carry EVERY row, българските included. The протокол side
    // does not filter here — each ProtocolRow carries an OutputOverride stamped
    // by ForeignRow.ApplyOrigin, and the emitter's own skip predicate reads it.
    // Keeping the excluded rows in the list is what lets ProtocolRowCollection
    // .Renumber hand out grid-visible provisional numbers and then take them
    // back for the file, exactly as it does on the protocols module.
    public class ForeignRowCollection
    {
        public List<ForeignRow> Items { get; } = new List<ForeignRow>();

        public void Add(ForeignRow item)
        {
            if (item == null) return;
            Items.Add(item);
            Invalidate();
        }

        public int Count { get { return Items.Count; } }

        // ===== projections =====

        private PurchaseRowCollection _purchases;
        private ProtocolRowCollection _protocols;

        public PurchaseRowCollection PurchaseProjection
        {
            get
            {
                if (_purchases == null)
                {
                    _purchases = new PurchaseRowCollection();
                    foreach (var r in Items) _purchases.Add(r.Purchase);
                }
                return _purchases;
            }
        }

        public ProtocolRowCollection ProtocolProjection
        {
            get
            {
                if (_protocols == null)
                {
                    _protocols = new ProtocolRowCollection();
                    foreach (var r in Items) _protocols.Add(r.Protocol);
                }
                return _protocols;
            }
        }

        // Drop the cached projections. Call after ANY change to the row LIST
        // (add / remove / reorder). A change to a row's CONTENT needs nothing —
        // the projections hold the same objects.
        public void Invalidate()
        {
            _purchases = null;
            _protocols = null;
        }

        // ===== recalculation =====

        public void RecalculateAll(ForeignClient client)
        {
            RecalculateRows(client, Items);
        }

        // The same seeding pass over a SUBSET.
        //
        // Exists for the временна таблица: a row rescued from the holding area
        // was outside the collection when the import's RecalculateAll ran, so it
        // alone needs seeding. Re-running the full pass there would discard every
        // grid edit on every other row — see ForeignMissingEikStore.Accept.
        public void RecalculateRows(ForeignClient client, IEnumerable<ForeignRow> rows)
        {
            if (rows == null) return;

            // Materialise: callers pass live lists, and Recalculate does not
            // mutate the collection but a future one might.
            var targets = new List<ForeignRow>(rows);

            foreach (var row in targets)
                if (row != null) row.Recalculate(client);

            SeedProtocolDates(client, force: false, rows: targets);
        }

        // Seeds every протокол's own date. `force: false` fills blanks only (the
        // post-import pass); `force: true` is the explicit „Приложи датите"
        // action and overwrites.
        public void SeedProtocolDates(ForeignClient client, bool force)
        {
            SeedProtocolDates(client, force, Items);
        }

        public void SeedProtocolDates(ForeignClient client, bool force, IEnumerable<ForeignRow> rows)
        {
            if (rows == null) return;

            var prefs = (client != null && client.Protocols != null ? client.Protocols.Preferences : null)
                        ?? new ProtocolPreferences();

            DateTime? fixedDate = prefs.ProtocolDateEqualsDocumentDate
                ? (DateTime?)null
                : (DateTime?)ForeignAppState.BatchProtocolDate;

            foreach (var row in rows)
                if (row != null) row.SeedProtocolDate(fixedDate, force);
        }

        // ===== numbering =====
        //
        // Both passes delegate to the protocols module's own implementation over
        // the projection — same code, same client, same result.
        //
        // ===== Why the GRID pass is the OUTPUT pass here =====
        // The protocols module keeps them apart: its grid pass numbers every
        // VALID row, excluded or not, so nothing reads as „missing" and ticking
        // „Във файла" does not make numbers jump under the cursor. That is right
        // there, where exclusion is a per-row escape hatch on an otherwise
        // eligible protocol.
        //
        // Here it is not. A български контрагент does not produce a протокол at
        // ALL — the document goes to покупки with its full set of rows and there
        // is nothing to number. Showing it a provisional number would be showing
        // a number for a document that will never carry one, which is worse than
        // a blank. So the grid runs the OUTPUT pass too, and what is on screen is
        // always what would be written.
        public string Renumber(ForeignClient client)
        {
            if (client == null) return null;
            return ProtocolProjection.RenumberForOutput(client.Protocols);
        }

        public string RenumberForOutput(ForeignClient client)
        {
            if (client == null) return null;
            return ProtocolProjection.RenumberForOutput(client.Protocols);
        }

        // ===== counts =====

        // Документи, които влизат в ПОКУПКИТЕ — every dated one, foreign
        // included (a foreign document enters truncated, it is not dropped).
        public int PurchaseDocumentCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items) if (r.MakesPurchase) n++;
                return n;
            }
        }

        // Документи, за които ще се издаде ПРОТОКОЛ.
        public int ProtocolCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items) if (r.MakesProtocol) n++;
                return n;
            }
        }

        // Български контрагенти — loaded and visible either way; the flag only
        // decides whether a протокол is produced.
        public int BulgarianCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items) if (r.IsBulgarian) n++;
                return n;
            }
        }

        // Чужди документи that reached the grid without a usable classification.
        // Generate refuses these rather than borrowing another rule-set's ДДС
        // columns.
        public int UnclassifiedCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items) if (r.ProtocolUnclassified) n++;
                return n;
            }
        }

        // Протоколи that would be written with no number.
        public int UnnumberedProtocolCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items)
                    if (r.MakesProtocol && string.IsNullOrWhiteSpace(r.ProtocolNo)) n++;
                return n;
            }
        }

        // Протоколи чиято счетоводна дата е ПРЕДИ датата на документа — only
        // reachable by a hand edit, since every setter clamps.
        public int ProtocolDateBeforeDocumentCount
        {
            get
            {
                int n = 0;
                foreach (var r in Items) if (r.ProtocolDateBeforeDocument) n++;
                return n;
            }
        }

        // Same readout the purchases module surfaces: two documents that share a
        // (№ документ + ЕИК) key are one mistyped number away from being merged
        // into a single statement. Here a row IS a document, so any duplicate is
        // a genuine collision worth flagging.
        public int DuplicateKeyCount
        {
            get
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int dupes = 0;
                foreach (var r in Items)
                {
                    if (r.DocDate == null) continue;
                    if (!seen.Add(r.DocumentKey)) dupes++;
                }
                return dupes;
            }
        }

        // The latest document date in the batch — the earliest счетоводна дата
        // that can serve the whole batch without clamping anything.
        public DateTime? LatestDocumentDate()
        {
            DateTime? max = null;
            foreach (var row in Items)
            {
                var d = row.DocDate;
                if (d != null && (max == null || d.Value > max.Value)) max = d.Value;
            }
            return max;
        }

        // ===== mass setters =====

        public void SetAllTreatments(PurchaseTreatmentDefinition treatment)
        {
            if (treatment == null) return;
            foreach (var r in Items) r.Purchase.SetTreatment(treatment);
        }

        public void SetAllFolders(decimal folder)
        {
            foreach (var r in Items) r.FolderId = folder;
        }

        public void SetAllVatRates(decimal rate)
        {
            foreach (var r in Items) r.ApplyVatRate(rate);
        }

        public void SetAllCreditRights(string caption)
        {
            foreach (var r in Items) r.CreditRightDisplay = caption;
        }

        public void SetAllGrounds(string label)
        {
            foreach (var r in Items) r.GroundDisplay = label;
        }

        // Счетоводната дата на ПОКУПКИТЕ. Null clears the stamp and hands the
        // rows back to the derivation. Returns how many were clamped forward.
        public int SetAllAccountingDates(DateTime? date)
        {
            int clamped = 0;
            foreach (var r in Items) if (r.SetAccountingDate(date)) clamped++;
            return clamped;
        }

        // Счетоводната дата на ПРОТОКОЛИТЕ — a different date, deliberately:
        // the покупка is booked in the invoice's period, the протокол in the
        // period it is issued in. Returns how many were clamped forward.
        public int SetAllProtocolAccountingDates(DateTime? date)
        {
            int clamped = 0;
            foreach (var r in Items) if (r.SetProtocolAccountingDate(date)) clamped++;
            return clamped;
        }

        public void SetAllOperations(string code, string salesName, string purchasesName)
        {
            foreach (var r in Items)
            {
                if (!string.IsNullOrWhiteSpace(code)) r.OperationCode = code;
                if (!string.IsNullOrWhiteSpace(salesName)) r.OperationNameSales = salesName;
                if (!string.IsNullOrWhiteSpace(purchasesName)) r.OperationNamePurchases = purchasesName;
            }
        }

        public void SetAllOrigin(bool bulgarian)
        {
            foreach (var r in Items) r.IsBulgarian = bulgarian;
        }

        // ===== cleanup =====

        // Drops the sub-total / grand-total / blank artifact rows spreadsheets
        // drag in.
        //
        // The rule is the PROTOCOLS module's softer one, not the purchases
        // module's strict all-three test — and deliberately: the counterparty on
        // a чуждестранен документ routinely has no ЕИК, so requiring one would
        // empty the grid. A row survives when it has a parseable document date
        // AND some way to identify the supplier AND an amount — the three things
        // a subtotal line never has together.
        public int RemoveInvalidRows()
        {
            int removed = Items.RemoveAll(r =>
                r.DocDate == null ||
                (string.IsNullOrWhiteSpace(r.SupplierName) &&
                 string.IsNullOrWhiteSpace(r.SupplierVAT) &&
                 string.IsNullOrWhiteSpace(r.SupplierEIK)) ||
                !HasAnyAmount(r));

            if (removed > 0) Invalidate();
            return removed;
        }

        public int Remove(IEnumerable<ForeignRow> rows)
        {
            if (rows == null) return 0;

            var doomed = new HashSet<ForeignRow>(rows);
            int removed = Items.RemoveAll(r => doomed.Contains(r));
            if (removed > 0) Invalidate();
            return removed;
        }

        private static bool HasAnyAmount(ForeignRow r)
        {
            return !string.IsNullOrWhiteSpace(r.RawAmountNet)
                || !string.IsNullOrWhiteSpace(r.RawAmountTax)
                || !string.IsNullOrWhiteSpace(r.RawAmountTotal);
        }
    }
}
