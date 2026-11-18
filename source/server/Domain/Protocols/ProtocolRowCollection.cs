using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.Protocols
{
    // The imported row set. Mirror of PurchaseRowCollection / SourceContainer-
    // Collection, minus everything that belongs to a document with expense
    // lines, plus the two things only protocols have: numbering and the
    // batch-wide accounting date.
    public class ProtocolRowCollection
    {
        public List<ProtocolRow> Items { get; } = new List<ProtocolRow>();

        public void Add(ProtocolRow item) { Items.Add(item); }

        public int Count { get { return Items.Count; } }

        // Re-seed every derived per-row field from the client. Called once after
        // an import and again whenever the client or its dictionaries change.
        // Per-row grid edits are lost, which is the same (deliberate) contract
        // the other two modules have.
        // `batchProtocolDate` is the date the client issues its protocols on,
        // used only when the client does NOT derive it from the document date.
        // Null = derive.
        public void RecalculateAll(ProtocolClient client, DateTime? batchProtocolDate = null)
        {
            if (client == null) return;

            var prefs = client.Preferences ?? new ProtocolPreferences();

            DateTime? fixedDate = prefs.ProtocolDateEqualsDocumentDate
                ? (DateTime?)null
                : batchProtocolDate;

            foreach (var row in Items)
            {
                // FIRST, before anything looks at a treatment: the amounts.
                // A marker preset set to „автоматично по сумите“ infers the
                // покупки третиране FROM основа and ДДС, so those have to be
                // resolved by the time the ground block below runs. This used
                // to sit at the end of the loop, which made every „автоматично“
                // row infer from null/null and come out „без данъчен кредит“.
                //
                // Safe to hoist: ResolveAmounts reads only the raw strings and
                // the client's default rate — it has no dependency on the
                // ground, the credit right or the date.
                // ResolveAmounts seeds the rate itself when nothing has set it
                // — it consults VatRateIsSet rather than „is it still zero“,
                // because 0% is one of the three offered ставки and a row the
                // user has deliberately set to it must survive a recalculation.
                row.ResolveAmounts(prefs.DefaultVatRate);

                // Основание, in priority order:
                //   1. the МАРКЕР from the file, resolved through the client's
                //      marker presets — an explicit code the client maintains,
                //      mapped to a дневник-продажби column pair and a покупки
                //      третиране;
                //   2. whatever the file's „Основание“ column said;
                //   3. the client default.
                //
                // The marker outranks „Основание“ because it is a code with a
                // definition behind it, while „Основание“ is free text that has
                // to match a ground label verbatim.
                //
                // „Основание по доставчик“ is NO LONGER consulted here. Its
                // settings tab was removed on 2026-09-02 as not fitting the
                // purpose, and a classification source the user cannot see or
                // edit is worse than no source at all — it would silently
                // outrank the marker they just defined. The table and the model
                // survive unused so no migration is needed.
                // ONE table since 2026-09-04: matching the маркер attaches the
                // WHOLE rule-set in a single step. The resolution order lives on
                // ProtocolRow.ApplyClassification, so a Маркер typed into the
                // grid takes exactly the same path this import does.
                row.ApplyClassification(client);

                if (string.IsNullOrWhiteSpace(row.OperationCode))
                    row.OperationCode = prefs.OperationCode;
                if (string.IsNullOrWhiteSpace(row.OperationNameSales))
                    row.OperationNameSales = prefs.OperationName;
                if (string.IsNullOrWhiteSpace(row.OperationNamePurchases))
                    row.OperationNamePurchases = prefs.OperationNamePurchases;

                if (row.FolderId == 0m) row.FolderId = client.FolderId;

                // The protocol's own date is derived, never imported — the
                // file lists documents, not protocols. Seeded here rather than
                // in the importer, which has no client reference and so cannot
                // know which of the two modes the client uses.
                row.SeedProtocolDate(fixedDate, force: false);

                row.BuildComment(prefs.CommentPrefix, prefs.CommentIncludeDate);
            }
        }

        // ===== Номерация =====
        //
        // TWO passes, because two things are wanted that cannot both hold while
        // any row is excluded:
        //
        //   • every row in the grid carries a number (so nothing reads as
        //     „missing", and ticking „Във файла" does not make the numbers
        //     jump around under the user's cursor);
        //   • the FILE's numbers run consecutively, with no burnt numbers.
        //
        // So `Renumber` does the first and `RenumberForOutput` does the second.
        // Generate runs the second one and then rebinds the grid, so from that
        // moment on what is on screen is exactly what was written.
        //
        // Both start from the client's „последен използван №" + 1, in grid
        // order, and both return the last number handed out (null when none).

        // GRID pass: numbers every VALID row, excluded or not. The numbers on
        // excluded rows are provisional — they show what the row would get if it
        // were included, and Generate takes them back.
        public string Renumber(ProtocolClient client)
        {
            return Renumber(client, forOutput: false);
        }

        // OUTPUT pass: numbers only the rows that will actually be written, so
        // the file's sequence has no holes. An excluded row's number is cleared.
        public string RenumberForOutput(ProtocolClient client)
        {
            return Renumber(client, forOutput: true);
        }

        private string Renumber(ProtocolClient client, bool forOutput)
        {
            if (client == null) return null;

            bool skip = SkipBulgarian(client);

            int offset = 0;
            string last = null;

            foreach (var row in Items)
            {
                bool takesANumber = forOutput
                    ? row.IsIncludedInOutput(skip)
                    : row.IsEmittable;

                if (!takesANumber) { row.ProtocolNo = ""; continue; }

                offset++;
                last = client.NextDocumentId(offset);
                row.ProtocolNo = last;
            }

            return last;
        }

        // ===== Mass setters =====

        // Счетоводната дата за целия пакет.
        //
        // `date` null = each protocol takes its OWN document's date.
        //
        // Otherwise every row gets the batch date, EXCEPT one whose document is
        // dated later — that row keeps its document's date, because a document
        // cannot be booked before it exists. Returns how many rows were pushed
        // forward that way, so the caller can say so: a clamp silently splits
        // the batch across two ДДС periods.
        public int SetAllAccountingDates(DateTime? date)
        {
            int clamped = 0;
            foreach (var row in Items)
                if (row.SetAccountingDate(date)) clamped++;
            return clamped;
        }

        // Български контрагенти — loaded and visible either way; the toggle
        // only decides whether they reach the file.
        public int CountBulgarianCounterparties()
        {
            int n = 0;
            foreach (var row in Items)
                if (row.IsBulgarianVat) n++;
            return n;
        }

        // Rows that will actually be written, under the client's current rule
        // and any per-row overrides.
        public int CountIncludedInOutput(ProtocolClient client)
        {
            bool skip = SkipBulgarian(client);
            int n = 0;
            foreach (var row in Items)
                if (row.IsIncludedInOutput(skip)) n++;
            return n;
        }

        // Valid rows that the български rule is actually dropping — the number
        // worth reporting, since it already accounts for per-row overrides.
        public int CountDroppedAsBulgarian(ProtocolClient client)
        {
            bool skip = SkipBulgarian(client);
            int n = 0;
            foreach (var row in Items)
                if (row.IsEmittable && row.IsBulgarianVat && !row.IsIncludedInOutput(skip)) n++;
            return n;
        }

        internal static bool SkipBulgarian(ProtocolClient client)
        {
            return client == null
                || client.Preferences == null
                || client.Preferences.SkipBulgarianCounterparties;
        }

        // Rows whose счетоводна дата is earlier than their document's — only
        // reachable by a hand edit in the grid, since every setter clamps.
        public int CountAccountingBeforeDocument()
        {
            int n = 0;
            foreach (var row in Items)
                if (row.AccountingDateBeforeDocument) n++;
            return n;
        }

        // The latest document date in the batch. The earliest счетоводна дата
        // that can serve the WHOLE batch without clamping anything.
        public DateTime? LatestDocumentDate()
        {
            DateTime? max = null;
            foreach (var row in Items)
            {
                var d = row.DocumentDate;
                if (d != null && (max == null || d.Value > max.Value)) max = d.Value;
            }
            return max;
        }

        // Re-seeds every protocol date, OVERWRITING what is there. This is the
        // explicit „Приложи датите“ action, so it is meant to overwrite —
        // unlike the seeding inside RecalculateAll, which fills blanks only.
        //
        // fixedDate == null → each protocol takes its own document's date, which
        // is the default and what the reference sample carries.
        public void SetAllProtocolDates(DateTime? fixedDate)
        {
            foreach (var row in Items)
                row.SeedProtocolDate(fixedDate, force: true);
        }

        public void SetAllGrounds(ProtocolGroundDefinition ground, bool alsoCreditRight)
        {
            if (ground == null) return;

            foreach (var row in Items)
            {
                row.Ground = ground;
                if (alsoCreditRight) row.CreditRight = ground.DefaultCredit;
            }
        }

        public void SetAllCreditRights(ProtocolCreditRight credit)
        {
            foreach (var row in Items)
                row.CreditRight = credit;
        }

        public void SetAllFolders(decimal folder)
        {
            foreach (var row in Items)
                row.FolderId = folder;
        }

        // Blank arguments are skipped rather than written, so the caller can
        // push just the code, or just one of the two дневник captions, without
        // wiping the others.
        public void SetAllOperations(string code, string salesName, string purchasesName)
        {
            foreach (var row in Items)
            {
                if (!string.IsNullOrWhiteSpace(code)) row.OperationCode = code;
                if (!string.IsNullOrWhiteSpace(salesName)) row.OperationNameSales = salesName;
                if (!string.IsNullOrWhiteSpace(purchasesName)) row.OperationNamePurchases = purchasesName;
            }
        }

        // Ставката за целия пакет. Re-resolves the amounts on every row it
        // touches — the начисленият данък is основа × ставка, so a rate change
        // that did not recompute would leave the grid showing the old tax.
        public void SetAllVatRates(decimal rate)
        {
            foreach (var row in Items)
                row.ApplyVatRate(rate);
        }

        // Drops the sub-total / grand-total / blank artifact rows spreadsheets
        // drag in. Softer than the sales and purchases rule, and deliberately
        // so: a protocol's counterparty is a FOREIGN supplier that routinely has
        // no ЕИК, so requiring one would empty the grid. A row survives when it
        // has a parseable DOCUMENT date AND some way to identify the supplier
        // AND an amount — the three things a subtotal line never has together.
        //
        // Keyed on the document date rather than the protocol date because this
        // runs straight off the import, before the protocol dates are seeded.
        public int RemoveInvalidRows()
        {
            return Items.RemoveAll(r =>
                r.DocumentDate == null ||
                (string.IsNullOrWhiteSpace(r.SupplierName) &&
                 string.IsNullOrWhiteSpace(r.SupplierVat) &&
                 string.IsNullOrWhiteSpace(r.SupplierEik)) ||
                !HasAnyAmount(r));
        }

        private static bool HasAnyAmount(ProtocolRow r)
        {
            return r.RawNetParsed.HasValue || r.RawTaxParsed.HasValue || r.RawGrossParsed.HasValue;
        }
    }
}
