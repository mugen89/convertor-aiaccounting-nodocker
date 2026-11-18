using System.Collections.Generic;

namespace SchetiSalesConvertor.Protocols
{
    // Single source of truth for the ПРОТОКОЛИ grid columns. Same role and same
    // shape as GridColumnCatalog / PurchaseGridColumnCatalog (and it reuses the
    // sales file's ColumnSpec type), but a disjoint column list: keys here are
    // ProtocolRow property names.
    //
    // Column preferences are stored per client in ProtocolColumnPreferences, so
    // a user's sales, purchases and protocols layouts are independent.
    public static class ProtocolGridColumnCatalog
    {
        public static readonly List<ColumnSpec> All;

        // Columns a fresh client does NOT get by default — Reconcile hides
        // anything the user has no preference for only if it is in this set;
        // everything else defaults to visible.
        // „VatRateDisplay“ is deliberately NOT here: the ставка now decides the
        // начисленият данък outright, so a user must be able to see and change
        // it without opening the column settings first.
        private static readonly HashSet<string> OptionalKeys = new HashSet<string>
        {
            "SupplierEik", "RawDocumentDate", "GroundVerified",
            "DocTypeStr", "DocumentTypeName", "OperationCode",
            "OperationNameSales", "OperationNamePurchases",
        };

        static ProtocolGridColumnCatalog()
        {
            const string amountStyle = "0.00";

            All = new List<ColumnSpec>
            {
                // ===== Протоколът (генерира се тук) =====
                // Ticked = this row reaches the FILE. Follows the client's
                // български rule until the user ticks against it, which records a
                // per-row override — the escape hatch for a misdetected ДДС №.
                CheckBox("IncludedInFile", "Във файла"),
                Text("ProtocolNo",         "№ на протокола"),
                Text("RawProtocolDate",    "Дата на протокола"),
                Text("RawAccountingDate",  "Счетоводна дата"),
                Text("FolderId",           "Счетоводна папка"),

                // ===== Доставчикът (контрагентът по протокола) =====
                Text("SupplierName",       "Доставчик"),
                Text("SupplierVat",        "ДДС № доставчик"),
                Text("SupplierEik",        "ЕИК доставчик"),

                // Detected from the ДДС № on import, then EDITABLE — the
                // detection is a heuristic and „Български“ feeds the skip
                // rule, so a wrong one has to be correctable. See ProtocolRow.
                CheckBox("IsBulgarianVat", "Български"),
                CheckBox("IsEuVat",        "ЕС"),

                // ===== Документът, който протоколът самоначислява =====
                // What the import actually reads. The protocol's own № and date
                // above are produced from the client's settings.
                Text("DocumentNo",         "№ документ"),
                Text("DocTypeStr",         "Тип документ"),
                Text("DocumentTypeName",   "Разпознат тип"),
                Text("RawDocumentDate",    "Дата документ (суров)"),
                Text("DocumentDate",       "Дата документ"),

                // ===== Суми =====
                // The DOCUMENT TOTAL comes from the file and is the only
                // editable one. It IS the данъчна основа, and the начисленият
                // данък is ставка% ON TOP of it — so the other two are results
                // and read-only. Order: сума → ставка → ДО + данък.
                Text("AmountGross",        "Сума по документа", amountStyle),
                Rate("VatRateDisplay",     "Ставка"),
                Text("AmountNet",          "Данъчна основа", amountStyle),
                Text("AmountTax",          "Начислен ДДС", amountStyle),

                // ===== ДДС изход =====
                // The two choices that decide where the protocol lands in each
                // дневник. Ground first — it is the one the user actually thinks
                // about; the credit right follows from it by default.
                Text("Marker",             "Маркер"),
                Ground("GroundDisplay",    "Основание"),
                Text("ProdColumnsDisplay", "Дневник продажби"),
                CheckBox("GroundVerified", "Потвърдено"),
                Credit("CreditRightDisplay", "Данъчен кредит"),
                CheckBox("DifferentBase",  "Раз. основа"),

                // ===== Операция / коментар =====
                Text("OperationCode",           "Код на счет. операция"),
                Text("OperationNameSales",      "Основание дневник продажби"),
                Text("OperationNamePurchases",  "Основание дневник покупки"),
                Text("CommentDisplay",          "Коментар"),
            };
        }

        public static ColumnSpec Find(string key)
        {
            return All.Find(c => c.Key == key);
        }

        // Columns the user must never type into — they are computed, or they are
        // the result of a check rather than a field. Applied by the form when it
        // builds the grid.
        // „AmountNet“ and „AmountTax“ are RESULTS of splitting the бруто at the
        // ставка, so a typed-over value would be silently discarded by the next
        // recalculation. Better to make them visibly not-editable than to accept
        // an edit that does not stick. „Общо (с ДДС)“ is the editable input.
        private static readonly HashSet<string> ReadOnlyKeys = new HashSet<string>
        {
            "DocumentDate", "AmountNet", "AmountTax", "DocumentTypeName",
            // „Български“ and „ЕС“ are NOT here: the import detects them, but
            // the detection is a heuristic over a free-text field and Български
            // decides whether the row reaches the file, so the user has to be
            // able to correct one. See ProtocolRow.IsBulgarianVat.
            "GroundDisplay", "ProdColumnsDisplay", "GroundVerified",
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
        // Verbatim from PurchaseGridColumnCatalog.Reconcile.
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
        // keeps the grid readable — same rule as the other two catalogs.
        public static List<ColumnPreference> BuildDynamicPreset(ImportTemplate template)
        {
            var visible = new List<string>
            {
                "IncludedInFile",
                "ProtocolNo", "RawProtocolDate", "RawAccountingDate",
                "SupplierName", "SupplierVat", "IsBulgarianVat", "IsEuVat",
                "DocumentNo", "DocumentDate",
                // бруто → ставка → извлечените ДО и данък, in that reading order.
                "AmountGross", "VatRateDisplay", "AmountNet", "AmountTax",
                // Маркер is ALWAYS shown, mapped or not. It is the primary
                // way to classify a row, so a user who deliberately left the
                // column out of the template can still type their codes here and
                // have the whole rule-set attach. Hiding it when unmapped left
                // exactly that user with no way to reach the table at all.
                "Marker",
                "GroundDisplay", "ProdColumnsDisplay", "CreditRightDisplay",
                "DifferentBase",
                "FolderId",
                "CommentDisplay",
            };

            if (Maps(template, ProtocolDynamicTargetFields.SupplierEik))
                visible.Insert(5, "SupplierEik");

            // The вид на документа decides the SIGN of the whole row, so when
            // the template maps it, both the raw text and what it resolved to
            // have to be visible — a row that silently failed to match would
            // otherwise be indistinguishable from a positive one.
            if (Maps(template, ProtocolDynamicTargetFields.DocTypeStr))
            {
                int at = visible.IndexOf("DocumentDate") + 1;
                visible.Insert(at, "DocTypeStr");
                visible.Insert(at + 1, "DocumentTypeName");
            }

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>();
            foreach (var key in visible)
            {
                if (Find(key) == null) continue;
                if (!seen.Add(key)) continue;
                prefs.Add(new ColumnPreference(key, true, prefs.Count));
            }

            // Everything else stays in the list but hidden, so the column
            // settings form can still offer it.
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

        // „Основание" is now a READ-ONLY readout of which маркер matched.
        //
        // It used to be a combo over the client's rule-set NAMES, and picking
        // one applied it. Both halves of that are gone: there are no names any
        // more (the маркер IS the name), and the Маркер column beside it is
        // the single editable input — typing there runs the lookup. Two controls
        // doing one job is what made this grid confusing.
        //
        // A BLANK cell here means the lookup found nothing. That row is tinted
        // red and blocks Generate; it is not a cosmetic gap.
        private static ColumnSpec Ground(string key, string header)
        {
            return Text(key, header);
        }

        // Ставка — a fixed three-item list (20% / 9% / 0%), like the credit
        // right below and for the same reason: the values are the law's, not
        // the client's.
        //
        // A client whose DefaultVatRate is something else would render a
        // caption absent from the DataSource, which the grid draws as an empty
        // cell and swallows the DataError for. That value is added back, the
        // same defence GridColumnCatalog.Combo and Ground() above apply.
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

                    var data = ProtocolAppState.CurrentData;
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
