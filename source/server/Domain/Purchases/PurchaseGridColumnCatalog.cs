using System.Collections.Generic;

namespace SchetiSalesConvertor.Purchases
{
    // Single source of truth for the PURCHASES grid columns. Same role and same
    // shape as GridColumnCatalog on the sales side (and it reuses that file's
    // ColumnSpec type), but a disjoint column list: keys here are PurchaseRow
    // property names.
    //
    // Column preferences are stored per client in PurchaseColumnPreferences, so
    // a user's sales column layout and purchases column layout are independent.
    public static class PurchaseGridColumnCatalog
    {
        public static readonly List<ColumnSpec> All;

        // Shown right after an import when the template didn't map the column —
        // Reconcile hides anything the user has no preference for only if it is
        // in this "optional" set; everything else defaults to visible.
        private static readonly HashSet<string> OptionalKeys = new HashSet<string>
        {
            "ExpenseSubAccount", "TaxPeriod", "Quantity", "Comment",
            "PayableSubAccount", "CashSubAccount",
        };

        static PurchaseGridColumnCatalog()
        {
            const string amountStyle = "0.00";
            const string qtyStyle = "0.###";

            All = new List<ColumnSpec>
            {
                Text("DocTypeStr",          "Тип документ (суров)"),
                Text("DocumentTypeCode",    "Код тип документ"),
                Text("FolderId",            "Счетоводна папка"),
                Text("DocID",               "№ Документ"),
                Text("DocDate",             "Дата документ"),
                Text("TaxPeriod",           "Данъчен период"),
                Text("AccountingDate",      "Счетоводна дата"),
                Text("CounterpartyName",    "Доставчик"),
                Text("CounterpartyEIK",     "ЕИК"),
                Text("CounterpartyVAT",     "ДДС №"),

                // Right after the ДДС № it is judged from. Read-only: it is the
                // result of a check, not a field. Unticked = чужд контрагент →
                // only Row 1 + Row 2 reach the file.
                CheckBox("CounterpartyIsBulgarian", "БГ контрагент"),
                Text("RawPaymentType",      "Плащане (суров)"),
                CheckBox("PaymentMatched",  "Плащане OK"),
                CheckBox("DocumentTypeMatched", "Тип док. OK"),
                Text("PaymentKey",          "Ключ плащане"),
                Text("AmountNet",           "Без ДДС", amountStyle),
                Text("AmountTax",           "ДДС", amountStyle),
                Text("AmountTotal",         "Общо", amountStyle),
                Text("Quantity",            "Количество", qtyStyle),

                // The purchases analogue of the sales ДДС-дневник picker. Unlike
                // sales this is normally left alone — it is derived, and only the
                // rare 163а / без-дневник cases need a change.
                Treatment("TreatmentDisplay", "ДДС третиране"),

                Text("ExpenseAccount",      "Дт сметка (разход)"),
                Text("ExpenseSubAccount",   "Дт аналитичност"),
                Text("PayableAccount",      "Кт сметка (доставчик)"),
                Text("PayableSubAccount",   "Кт аналитичност"),
                CheckBox("HasSecondStatement", "2-ра статия (брой)"),
                Text("CashAccount",         "Каса"),
                Text("CashSubAccount",      "Каса аналитичност"),
                Text("MainOperationCode",   "Код на счет. операция"),
                Text("MainOperationName",   "Име на счет. операция"),
                Text("CashOperationCode",   "2-ра статия Код Операция"),
                Text("CashOperationName",   "2-ра статия Име Операция"),
                Text("Comment",             "Коментар"),
            };
        }

        public static ColumnSpec Find(string key)
        {
            return All.Find(c => c.Key == key);
        }

        // Merge the client's stored preferences against the catalog:
        //   * a stored column that no longer exists is dropped;
        //   * a catalog column with no stored preference is appended, visible
        //     unless it is in OptionalKeys (those stay hidden until the user
        //     turns them on, so a fresh client isn't handed 30 columns).
        // Order indices are renumbered contiguously so OrderIndex == position.
        public static List<ColumnPreference> Reconcile(List<ColumnPreference> stored)
        {
            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>();

            if (stored != null)
            {
                var sorted = new List<ColumnPreference>(stored);
                sorted.Sort((a, b) => a.OrderIndex.CompareTo(b.OrderIndex));

                foreach (var p in sorted)
                {
                    if (p == null || string.IsNullOrEmpty(p.ColumnName)) continue;
                    if (Find(p.ColumnName) == null) continue;   // stale column
                    if (!seen.Add(p.ColumnName)) continue;      // duplicate
                    prefs.Add(new ColumnPreference(p.ColumnName, p.IsVisible, prefs.Count));
                }
            }

            foreach (var spec in All)
            {
                if (seen.Contains(spec.Key)) continue;
                prefs.Add(new ColumnPreference(spec.Key, !OptionalKeys.Contains(spec.Key), prefs.Count));
            }

            for (int i = 0; i < prefs.Count; i++)
                prefs[i].OrderIndex = i;

            return prefs;
        }

        // Column layout applied straight after a dynamic import: the standard
        // set, plus exactly those optional columns the template actually mapped.
        // An unmapped optional column would only ever show blanks, so hiding it
        // keeps the grid readable — same rule as GridColumnCatalog.BuildDynamicPreset.
        public static List<ColumnPreference> BuildDynamicPreset(ImportTemplate template)
        {
            var visible = new List<string>
            {
                "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate",
                "TaxPeriod", "AccountingDate",
                "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                "CounterpartyIsBulgarian",
                "RawPaymentType", "PaymentMatched", "PaymentKey",
                "AmountNet", "AmountTax", "AmountTotal",
                "TreatmentDisplay",
                "FolderId",
                "ExpenseAccount", "ExpenseSubAccount",
                "PayableAccount",
                "HasSecondStatement",
                "CashAccount",
                "MainOperationCode", "MainOperationName",
                "CashOperationCode", "CashOperationName",
            };

            // Quantity and Comment only earn their column when mapped.
            if (Maps(template, PurchaseDynamicTargetFields.RawQuantity)) visible.Insert(15, "Quantity");
            if (Maps(template, PurchaseDynamicTargetFields.Comment)) visible.Add("Comment");

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>();
            foreach (var key in visible)
            {
                if (Find(key) == null) continue;
                if (!seen.Add(key)) continue;
                prefs.Add(new ColumnPreference(key, true, prefs.Count));
            }

            // Everything else stays in the list but hidden, so ColumnSettingsForm
            // can still offer it.
            foreach (var spec in All)
            {
                if (seen.Contains(spec.Key)) continue;
                prefs.Add(new ColumnPreference(spec.Key, false, prefs.Count));
            }

            return prefs;
        }

        private static bool Maps(ImportTemplate template, string targetField)
        {
            if (template == null || template.Mappings == null) return false;
            foreach (var m in template.Mappings)
                if (m != null && m.TargetField == targetField) return true;
            return false;
        }

        // ===== factories =====

        private static ColumnSpec Text(string key, string header, string format = null)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Text,
                Format = format
            };
        }

        private static ColumnSpec CheckBox(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Check
            };
        }

        // Combo bound to the active client's VISIBLE treatment labels, rebuilt
        // every time the factory runs so a Settings save or client switch
        // refreshes the dropdown.
        //
        // A label that is hidden but ACTUALLY IN USE by a loaded row is added
        // back: a value absent from the DataSource renders as an empty cell (the
        // grid swallows the DataError) and could never be re-picked afterwards.
        // Same defence as GridColumnCatalog.Combo.
        private static ColumnSpec Treatment(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Combo,
                Options = () =>
                {
                    var labels = new List<string>();
                    var client = PurchaseAppState.ActiveClient;

                    if (client != null && client.Treatments != null)
                    {
                        foreach (var t in client.Treatments)
                            if (t.IsVisible) labels.Add(t.Label);

                        var data = PurchaseAppState.CurrentData;
                        if (data != null)
                        {
                            foreach (var row in data.Items)
                            {
                                string inUse = row.TreatmentDisplay;
                                if (!string.IsNullOrEmpty(inUse) && !labels.Contains(inUse))
                                    labels.Add(inUse);
                            }
                        }
                    }
                    else
                    {
                        foreach (var t in PurchaseTreatments.All) labels.Add(t.Label);
                    }

                    return labels;
                }
            };
        }
    }
}
