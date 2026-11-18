using System.Collections.Generic;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Foreign
{
    // Single source of truth for the „Чуждестранни документи" grid columns.
    // Same role and same shape as the three sibling catalogs (and it reuses the
    // sales file's ColumnSpec type), but a disjoint list: keys here are
    // ForeignRow property names.
    //
    // ===== Ordering is the whole readability argument =====
    // This grid shows two documents at once, so the columns are grouped in the
    // order a user reasons about them and the groups never interleave:
    //
    //   1. ДОКУМЕНТЪТ        — what the file said (№, дата, доставчик, суми)
    //   2. БГ / ЧУЖД         — the ONE flag that decides both outputs
    //   3. ПОКУПКИ           — третиране, Дт/Кт сметки, операции, каса
    //   4. ПРОТОКОЛ          — №, дати, маркер, основание, ставка, основа/данък
    //
    // The default preset (BuildDynamicPreset) shows group 1, the flag, the
    // essential half of 3 and the essential half of 4 — about 20 columns.
    // Everything else exists but starts hidden, which is what keeps a grid with
    // this many fields from being unusable on first open. „Колони" reveals them.
    //
    // Column preferences are stored per client in ForeignColumnPreferences, so
    // this layout is independent of the other three modules'.
    public static class ForeignGridColumnCatalog
    {
        public static readonly List<ColumnSpec> All;

        // Columns a fresh client does NOT get by default. Reconcile hides
        // anything the user has no preference for only if it is in this set;
        // everything else defaults to visible.
        private static readonly HashSet<string> OptionalKeys = new HashSet<string>
        {
            "DocumentTypeCode", "DocumentTypeMatched", "DocumentTypeName",
            "TaxPeriod", "Quantity", "Comment",
            "ExpenseSubAccount", "PayableSubAccount", "CashSubAccount",
            "CashOperationCode", "CashOperationName",
            "PaymentMatched", "PaymentKey",
            "GroundVerified", "DifferentBase",
            "OperationCode", "OperationNameSales", "OperationNamePurchases",
            "RawProtocolAccountingDate",
        };

        static ForeignGridColumnCatalog()
        {
            const string amountStyle = "0.00";
            const string qtyStyle = "0.###";

            All = new List<ColumnSpec>
            {
                // ===== 1. ДОКУМЕНТЪТ =====
                Text("DocTypeStr",          "Тип документ (суров)"),
                Text("DocumentTypeName",    "Разпознат тип"),
                Text("DocumentTypeCode",    "Код тип документ"),
                CheckBox("DocumentTypeMatched", "Тип док. OK"),
                Text("DocID",               "№ документ"),
                Text("DocDate",             "Дата документ"),
                Text("TaxPeriod",           "Данъчен период"),
                Text("SupplierName",        "Доставчик"),
                Text("SupplierEIK",         "ЕИК"),
                Text("SupplierVAT",         "ДДС №"),

                // ===== 2. БГ / ЧУЖД — THE gate =====
                //
                // Editable, and it is the single most consequential cell in the
                // grid: ticked → пълен покупки документ и БЕЗ протокол;
                // unticked → съкратен покупки документ (Ред 1 + Ред 2, без 4531)
                // ПЛЮС протокол. Derived from the ДДС № and correctable, because
                // the derivation is a rule over a free-text identifier.
                CheckBox("IsBulgarian",     "БГ контрагент"),

                // Read-only readouts of what the flag decided, side by side, so
                // the consequence is visible without opening a preview.
                CheckBox("MakesPurchase",   "→ Разходи"),
                CheckBox("MakesProtocol",   "→ Протокол"),

                Text("RawAmountNet",        "Без ДДС"),
                Text("RawAmountTax",        "ДДС"),
                Text("RawAmountTotal",      "Общо"),
                Text("Quantity",            "Количество", qtyStyle),

                // ===== 3. ПОКУПКИ =====
                Text("RawPaymentType",      "Плащане (суров)"),
                CheckBox("PaymentMatched",  "Плащане OK"),
                Text("PaymentKey",          "Ключ плащане"),
                Treatment("TreatmentDisplay", "ДДС третиране"),
                Text("AccountingDate",      "Сч. дата (разход)"),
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
                Text("Comment",             "Коментар (разходи)"),

                // ===== 4. ПРОТОКОЛ =====
                Text("ProtocolNo",          "№ на протокола"),
                Text("RawProtocolDate",     "Дата на протокола"),
                Text("RawProtocolAccountingDate", "Сч. дата (протокол)"),

                // Маркерът е ЕДИНСТВЕНИЯТ вход тук — типването в него пуска
                // търсенето в „Основания и маркери". „Основание" до него е
                // резултатът, само за четене: празна клетка означава, че нищо не
                // е съвпаднало, редът е червен и Generate отказва.
                Text("Marker",              "Маркер"),
                Text("GroundDisplay",       "Основание"),
                Text("GroundBasis",         "Правно основание"),
                Text("ProdColumnsDisplay",  "Дневник продажби"),
                CheckBox("GroundVerified",  "Потвърдено"),

                Rate("VatRateDisplay",      "Ставка"),
                Text("ProtocolBase",        "Данъчна основа", amountStyle),
                Text("ProtocolTax",         "Начислен ДДС", amountStyle),
                Credit("CreditRightDisplay", "Данъчен кредит"),
                CheckBox("DifferentBase",   "Раз. основа"),

                Text("FolderId",            "Счетоводна папка"),
                Text("OperationCode",       "Код на счет. операция (протокол)"),
                Text("OperationNameSales",  "Основание дневник продажби"),
                Text("OperationNamePurchases", "Основание дневник покупки"),
                Text("ProtocolComment",     "Коментар (протокол)"),
            };
        }

        public static ColumnSpec Find(string key)
        {
            return All.Find(c => c.Key == key);
        }

        // Columns the user must never type into — they are computed, or they are
        // the result of a check rather than a field.
        //
        // „БГ контрагент" is deliberately NOT here: it is derived, but the
        // derivation is a rule over a free-text identifier and it decides the
        // shape of both outputs, so it has to be correctable.
        private static readonly HashSet<string> ReadOnlyKeys = new HashSet<string>
        {
            "DocDate", "DocumentTypeCode", "DocumentTypeName", "DocumentTypeMatched",
            "Quantity", "AccountingDate",
            "PaymentMatched", "PaymentKey",
            "MakesPurchase", "MakesProtocol",
            // Резултати от разделянето на сумата по ставката — а typed-over
            // value would be discarded by the next recalculation, so it is
            // better to make them visibly not-editable than to accept an edit
            // that does not stick. „Общо" is the editable input.
            "ProtocolBase", "ProtocolTax",
            "GroundDisplay", "GroundBasis", "ProdColumnsDisplay", "GroundVerified",
        };

        public static bool IsReadOnly(string key)
        {
            return ReadOnlyKeys.Contains(key);
        }

        // Merge the client's stored preferences against the catalog:
        //   * a stored column that no longer exists is dropped;
        //   * a catalog column with no stored preference is appended, visible
        //     unless it is in OptionalKeys.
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

        // Column layout applied straight after a dynamic import: the working set
        // plus exactly those optional columns the template actually mapped. An
        // unmapped optional column would only ever show blanks, so hiding it
        // keeps a grid this wide readable.
        public static List<ColumnPreference> BuildDynamicPreset(ImportTemplate template)
        {
            var visible = new List<string>
            {
                // документът
                "DocTypeStr", "DocID", "DocDate",
                "SupplierName", "SupplierEIK", "SupplierVAT",

                // решението
                "IsBulgarian", "MakesProtocol",

                // сумите
                "RawAmountNet", "RawAmountTax", "RawAmountTotal",

                // покупки
                "TreatmentDisplay", "AccountingDate",
                "ExpenseAccount", "PayableAccount",
                "MainOperationCode", "MainOperationName",

                // протокол
                "ProtocolNo", "RawProtocolDate",
                "Marker", "GroundDisplay",
                "VatRateDisplay", "ProtocolBase", "ProtocolTax",
                "CreditRightDisplay",
                "FolderId",
                "ProtocolComment",
            };

            // Columns that only earn their place when the template maps them.
            if (ForeignDynamicTargetFields.Maps(template, ForeignDynamicTargetFields.RawPaymentType))
                visible.Insert(11, "RawPaymentType");
            if (ForeignDynamicTargetFields.Maps(template, ForeignDynamicTargetFields.TaxPeriod))
                visible.Insert(3, "TaxPeriod");
            if (ForeignDynamicTargetFields.Maps(template, ForeignDynamicTargetFields.RawQuantity))
                visible.Add("Quantity");
            if (ForeignDynamicTargetFields.Maps(template, ForeignDynamicTargetFields.Comment))
                visible.Add("Comment");

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>();
            foreach (var key in visible)
            {
                if (Find(key) == null) continue;
                if (!seen.Add(key)) continue;
                prefs.Add(new ColumnPreference(key, true, prefs.Count));
            }

            // Everything else stays in the list but hidden, so the column
            // settings dialog can still offer it.
            foreach (var spec in All)
            {
                if (seen.Contains(spec.Key)) continue;
                prefs.Add(new ColumnPreference(spec.Key, false, prefs.Count));
            }

            return prefs;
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

        // Combo bound to the active client's VISIBLE ДДС третирания, rebuilt
        // every time the factory runs so a Settings save or client switch
        // refreshes the dropdown.
        //
        // A label that is hidden but ACTUALLY IN USE by a loaded row is added
        // back: a value absent from the DataSource renders as an empty cell (the
        // grid swallows the DataError) and could never be re-picked afterwards.
        // Same defence the three sibling catalogs apply.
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
                    var client = ForeignAppState.ActiveClient;
                    var pc = client == null ? null : client.Purchases;

                    if (pc != null && pc.Treatments != null)
                    {
                        foreach (var t in pc.Treatments)
                            if (t.IsVisible) labels.Add(t.Label);

                        var data = ForeignAppState.CurrentData;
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

        // Ставка — the fixed three-item list (20% / 9% / 0%). The values are the
        // law's, not the client's, so there is no per-client rebuild; a client
        // whose default is something else has that caption added back so the
        // cell never blanks out.
        private static ColumnSpec Rate(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Combo,
                Width = 70,
                Options = () =>
                {
                    var rates = new List<string>(ProtocolRow.VatRateCaptions);

                    var data = ForeignAppState.CurrentData;
                    if (data != null)
                    {
                        foreach (var row in data.Items)
                        {
                            string inUse = row.VatRateDisplay;
                            if (!string.IsNullOrEmpty(inUse) && !rates.Contains(inUse))
                                rates.Add(inUse);
                        }
                    }

                    return rates;
                }
            };
        }

        // Право на данъчен кредит — a fixed three-item list, so no per-client
        // rebuild is needed.
        private static ColumnSpec Credit(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Combo,
                Options = () => new List<string>(ProtocolRow.CreditCaptions)
            };
        }
    }
}
