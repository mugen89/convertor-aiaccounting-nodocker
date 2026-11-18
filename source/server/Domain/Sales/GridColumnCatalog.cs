using System;
using System.Collections.Generic;
using System.Linq;

namespace SchetiSalesConvertor
{
    // Web port: the WinForms column factory is replaced by a description the
    // browser grid renders — kind (text / checkbox / dropdown), display format
    // and, for dropdowns, the option list computed at the moment the column set
    // is built (same moment the desktop factory ran).
    public enum ColumnKind { Text, Check, Combo }

    public class ColumnSpec
    {
        public string Key { get; set; }          // = DataPropertyName on SourceContainer
        public string HeaderText { get; set; }
        public ColumnKind Kind { get; set; } = ColumnKind.Text;
        public string Format { get; set; }       // e.g. "0.00" for the amount columns
        public int Width { get; set; }           // 0 = the grid default
        public string ToolTip { get; set; }
        public bool Calculated { get; set; }      // computed for display — never typed, never in the output
        public Func<List<string>> Options { get; set; }          // Combo only
        public Func<List<string>> OptionCaptions { get; set; }   // optional, index-aligned with Options
    }

    // Single source of truth for grid columns. Both Form1 and ColumnSettingsForm
    // pull from this list. Adding a new column here makes it available everywhere.
    public static class GridColumnCatalog
    {
        public static readonly List<ColumnSpec> All;

        static GridColumnCatalog()
        {
            const string amountStyle = "0.00";

            All = new List<ColumnSpec>
            {
                Text("DocTypeStr", "Тип документ (суров)"),
                Text("DocumentTypeCode", "Код тип документ"),
                Text("FolderId", "Счетоводна папка"),
                Text("DocID", "№ Документ"),
                Text("DocDate", "Дата документ"),
                Text("CounterpartyName", "Контрагент"),
                Text("CounterpartyEIK", "ЕИК"),
                Text("CounterpartyVAT", "ДДС №"),
                // NOTE: "Ключ плащане" (SourceContainer.PaymentKey) used to sit
                // here. It showed Payment?.Name — the name of the matched
                // definition — which was informative while the raw column was
                // free text. Now that the raw column IS a picker over those
                // same definition names, the two columns said the same thing
                // twice and users read the pair as a discrepancy. „Плащане OK"
                // still answers the question that matters (did it match?).
                // The property remains on SourceContainer; only the column is
                // gone, and Reconcile drops the stored preference by itself.
                PaymentCombo("RawPaymentType", "Плащане (суров)"),
                Text("DocumentCurrency", "Валута"),
                Text("AmountNet", "Без ДДС", amountStyle),
                Text("AmountTax", "ДДС", amountStyle),
                Text("AmountTotal", "Общо", amountStyle),
                VatRateColumn(),
                Combo("DDSKeyDisplay", "ДДС дневник"),
                CheckBox("Diff_Base_Bool", "Раз. основа"),
                Text("AccountingDate", "Счетоводна дата"),
                CheckBox("PaymentMatched", "Плащане OK"),
                CheckBox("DocumentTypeMatched", "Тип док. OK"),
                Text("DebitAccount", "Дебит"),
                Text("DebitSubAccount", "Дебит под."),
                Text("CreditAccount", "Кредит"),
                Text("CreditSubAccount", "Кредит под."),
                CheckBox("HasSecondStatement", "2-ра статия"),
                Text("CashAccount", "Каса"),
                Text("CashSubAccount", "Каса под."),
                Text("MainOperationCode", "Код на счет. операция"),
                Text("MainOperationName", "Име на счет. операция"),
                Text("CashOperationCode", "2-ра статия Код Операция"),
                Text("CashOperationStr", "2-ра статия Име Операция"),
                Text("MiscRelatedDocument", "Свързан документ"),
                Text("Country", "Държава"),
                Text("Product", "Стока/Услуга"),
                Text("IBAN", "IBAN"),
                Text("Comment", "Коментар"),
                Text("Subject_Location", "Обект"),
                Text("PaymentCurrency", "Валута плащане"),
                Text("IssuerMain", "Издател"),
                Text("IssuerSub", "Клон/Офис"),
                Marker8aColumn(),
            };
        }

        // Opt-in columns: present in the catalog (so there is one definition of
        // header + factory) but deliberately excluded from DefaultPreferences,
        // from Reconcile's "append what's missing" pass, and from every import
        // preset. A client that has never heard of чл.163а never sees them.
        // Form1 appends them itself when the owning client preference is on.
        public static readonly HashSet<string> OptInKeys =
            new HashSet<string>(StringComparer.Ordinal) { "Marker8a" };

        public static bool IsOptIn(string key) => OptInKeys.Contains(key);

        // Per-import preset visible-column lists. Keys are ColumnSpec.Key (=
        // DataPropertyName on SourceContainer); position in the array = display
        // order; "not in the list" = hidden. Presets are global (same for every
        // client). Static is intentionally absent — Static imports fall back to
        // the client's stored ColumnPreferences via Reconcile.
        private static readonly Dictionary<ExcelImportSource, string[]> _importVisibleKeys =
            new Dictionary<ExcelImportSource, string[]>
            {
                [ExcelImportSource.Microinvest] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "PaymentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.MicroinvestStoragePRO] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "Subject_Location", "MiscRelatedDocument",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.MicroInvestMain] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "MiscRelatedDocument",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "DocumentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.Facturirane2] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "Country", "CounterpartyEIK", "CounterpartyVAT",
                    "Product",
                    "RawPaymentType", "PaymentMatched", "IBAN",
                    "AmountNet", "AmountTax", "AmountTotal", "PaymentCurrency",
                    "MiscRelatedDocument", "Comment",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.BlackSeaSoftware] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "IssuerMain", "IssuerSub",
                    "Subject_Location", "MiscRelatedDocument",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.SkladInvoice] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.PlusMinus] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "Comment",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                // "Други формати" — the three exotic parsers share one shape:
                // no Comment, no Product, no Country, no IBAN, no
                // Subject_Location, and a single currency (EUR). DocTypeStr and
                // RawPaymentType are forced at import time, so they are shown
                // early — the user is most likely to want to correct exactly
                // those two after eyeballing the rows.
                [ExcelImportSource.Matra] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "PaymentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.Beikari] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "PaymentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                [ExcelImportSource.Elimar] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "PaymentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                // Нотариус — same shape as its Други-формати neighbours. It
                // has a real Тип column, so DocTypeStr is worth showing next to
                // the resolved DocumentTypeCode, and a real payment column, so
                // PaymentMatched / PaymentKey are the columns to watch after an
                // import (В БРОЙ (ПОС) may be missing from the dictionary).
                [ExcelImportSource.Notarius] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "PaymentCurrency", "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
                // Shterevi CSV/TXT — Comment carries the aggregated product
                // names; no DocumentCurrency / Subject_Location to show.
                [ExcelImportSource.Shterevi] = new[]
                {
                    "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                    "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                    "RawPaymentType", "PaymentMatched",
                    "AmountNet", "AmountTax", "AmountTotal",
                    "Comment",
                    "DDSKeyDisplay",
                    "Diff_Base_Bool", "FolderId",
                    "DebitAccount", "DebitSubAccount",
                    "CreditAccount", "CreditSubAccount",
                    "HasSecondStatement",
                    "CashAccount", "CashSubAccount",
                    "MainOperationCode", "MainOperationName",
                    "CashOperationCode", "CashOperationStr",
                },
            };

        // Build a ColumnPreference list for the given import source. Returns
        // catalog default (all visible) when the source has no registered preset.
        public static List<ColumnPreference> BuildImportPreset(ExcelImportSource source)
        {
            string[] keys;
            if (!_importVisibleKeys.TryGetValue(source, out keys))
                return EnsureCommentVisible(DefaultPreferences());

            var prefs = new List<ColumnPreference>(keys.Length);
            for (int i = 0; i < keys.Length; i++)
                prefs.Add(new ColumnPreference(keys[i], true, i));
            return EnsureCommentVisible(EnsureVatRateAfterTotal(prefs));
        }

        // Dynamic-import preset is template-driven: the standard column set,
        // plus any of the optional visibility columns that the template
        // actually mapped (Subject_Location, MiscRelatedDocument, IBAN).
        // Comment is appended unconditionally — even unmapped, it's editable
        // in the grid and forwarded to the STTV output row.
        // Insert position is just before DDSKeyDisplay so they sit with the
        // rest of the document-side columns (matches Facturirane2 /
        // BlackSeaSoftware presets).
        public static List<ColumnPreference> BuildDynamicPreset(ImportTemplate template)
        {
            var keys = new List<string>
            {
                "DocTypeStr", "DocumentTypeCode", "DocID", "DocDate", "AccountingDate",
                "CounterpartyName", "CounterpartyEIK", "CounterpartyVAT",
                "RawPaymentType", "PaymentMatched",
                "AmountNet", "AmountTax", "AmountTotal",
                "DDSKeyDisplay",
                "Diff_Base_Bool", "FolderId",
                "DebitAccount", "DebitSubAccount",
                "CreditAccount", "CreditSubAccount",
                "HasSecondStatement",
                "CashAccount", "CashSubAccount",
                "MainOperationCode", "MainOperationName",
                "CashOperationCode", "CashOperationStr",
            };

            var mapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (template?.Mappings != null)
                foreach (var m in template.Mappings)
                    mapped.Add(m.TargetField);

            int insertAt = keys.IndexOf("DDSKeyDisplay");
            foreach (var optKey in new[] { "Subject_Location", "MiscRelatedDocument", "IBAN" })
            {
                if (mapped.Contains(optKey))
                    keys.Insert(insertAt, optKey);
            }

            var prefs = new List<ColumnPreference>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
                prefs.Add(new ColumnPreference(keys[i], true, i));
            return EnsureCommentVisible(EnsureVatRateAfterTotal(prefs));
        }

        public static ColumnSpec Find(string key)
        {
            return All.FirstOrDefault(c => c.Key == key);
        }

        // Default profile: every catalog column visible, in catalog order.
        public static List<ColumnPreference> DefaultPreferences()
        {
            var prefs = new List<ColumnPreference>(All.Count);
            foreach (var spec in All)
            {
                if (IsOptIn(spec.Key)) continue;
                prefs.Add(new ColumnPreference(spec.Key, true, prefs.Count));
            }
            return prefs;
        }

        // Reconcile a stored profile with the current catalog: drop entries whose
        // key no longer exists, append catalog entries missing from the profile
        // (visible, at the end), and renumber OrderIndex contiguously.
        public static List<ColumnPreference> Reconcile(IEnumerable<ColumnPreference> stored)
        {
            var input = (stored ?? Enumerable.Empty<ColumnPreference>()).ToList();
            if (input.Count == 0) return EnsureCommentVisible(DefaultPreferences());

            var validKeys = new HashSet<string>(All.Select(c => c.Key));
            var ordered = input
                .Where(p => validKeys.Contains(p.ColumnName) && !IsOptIn(p.ColumnName))
                .OrderBy(p => p.OrderIndex)
                .ToList();

            // A profile saved before „ДДС %" existed gets it next to „Общо",
            // not at the far end; once stored, the user's placement wins.
            ordered = EnsureVatRateAfterTotal(ordered);

            var seen = new HashSet<string>(ordered.Select(p => p.ColumnName));
            foreach (var spec in All)
                if (!seen.Contains(spec.Key) && !IsOptIn(spec.Key))
                    ordered.Add(new ColumnPreference(spec.Key, true, ordered.Count));

            for (int i = 0; i < ordered.Count; i++)
                ordered[i].OrderIndex = i;

            return EnsureCommentVisible(ordered);
        }

        // Comment is a "permanently visible" column — per QA decision it must
        // appear on every Form1 grid regardless of import source or saved
        // client preferences. This helper is the **single source of truth**
        // for both visibility AND position: Comment is always placed
        // immediately after FolderId. Strip any existing Comment entry
        // first (defensive — there should be at most one), then insert it
        // at FolderId.Index + 1. When FolderId is missing from the profile
        // entirely, fall back to appending at the end.
        // Applied from BuildImportPreset, BuildDynamicPreset, and Reconcile
        // so all three preset paths produce the same layout.
        private static List<ColumnPreference> EnsureCommentVisible(List<ColumnPreference> prefs)
        {
            if (prefs == null) return prefs;

            prefs.RemoveAll(p => p.ColumnName == "Comment");

            var commentPref = new ColumnPreference("Comment", true, 0);

            int folderIdx = prefs.FindIndex(p => p.ColumnName == "FolderId");
            if (folderIdx >= 0)
                prefs.Insert(folderIdx + 1, commentPref);
            else
                prefs.Add(commentPref);

            // Renumber contiguously so OrderIndex matches list position.
            for (int i = 0; i < prefs.Count; i++)
                prefs[i].OrderIndex = i;

            return prefs;
        }

        // „ДДС %" goes right after „Общо" (so before „ДДС дневник") whenever
        // a column list does not place it itself — every import preset, and a
        // stored profile from before the column existed.
        private static List<ColumnPreference> EnsureVatRateAfterTotal(List<ColumnPreference> prefs)
        {
            if (prefs == null || prefs.Any(p => p.ColumnName == "VatRate")) return prefs;
            int total = prefs.FindIndex(p => p.ColumnName == "AmountTotal");
            if (total < 0) return prefs;
            prefs.Insert(total + 1, new ColumnPreference("VatRate", true, 0));
            for (int i = 0; i < prefs.Count; i++)
                prefs[i].OrderIndex = i;
            return prefs;
        }

        // „ДДС %" — ДДС / Без ДДС, computed (SourceContainer.VatRate). The grid
        // colours it by SourceContainer.VatRateStandard: 20 / 9 / 0 each its
        // own shade, anything else flagged — a mixed-rate document the output
        // cannot express.
        private static ColumnSpec VatRateColumn()
        {
            return new ColumnSpec
            {
                Key = "VatRate",
                HeaderText = "ДДС %",
                Kind = ColumnKind.Text,
                Format = "0.00'%'",
                Width = 90,
                Calculated = true,
                ToolTip = "Изчислява се автоматично: ДДС / Без ДДС × 100, закръглено до 2 знака. "
                        + "20% / 9% / 0% — стандартни ставки (с допуск 1 ст. за закръгляването на ДДС). "
                        + "Друга стойност — обикновено смесен документ с няколко ставки, който изходният файл засега не поддържа.",
            };
        }

        // "8a" — Row 3 field 8, the чл.163а marker. A 3-item dropdown rather
        // than free text: the field has exactly three legal states and the
        // captions spell out which appendix each code means, so the user picks
        // "01 — отпадъци / цветни метали" instead of remembering a number.
        // Bound to SourceContainer.Marker8a, whose setter normalises whatever
        // arrives back to "", "01" or "02".
        private static ColumnSpec Marker8aColumn()
        {
            return new ColumnSpec
            {
                Key = "Marker8a",
                HeaderText = "8a",
                Kind = ColumnKind.Combo,
                Options = () => new List<string>
                {
                    Marker8a.None, Marker8a.NonFerrous, Marker8a.Grain
                },
                ToolTip = "чл.163а ЗДДС — обратно начисляване.  "
                        + Marker8a.NonFerrousCaption + ".  "
                        + Marker8a.GrainCaption + ".",
                Width = 60
            };
        }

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

        // Combo column for DDSKeyDisplay. DataSource is the active client's
        // VISIBLE diary keys — recomputed each time the factory runs, so a
        // RebuildGridColumns after a Settings save (or a client switch)
        // refreshes the dropdown. Falls back to the static list when there's
        // no active client yet (startup ordering).
        //
        // Hidden diaries that are ACTUALLY IN USE by the loaded rows are added
        // back in: a value missing from the DataSource renders as an empty cell
        // (gridMain swallows the DataError) and can never be re-picked once the
        // user changes it. This matters for the Елимар import, which seeds
        // "17-18 кол" — hidden by default in DDSDiaryDefinitions.All.
        // Начин на плащане as a DROPDOWN over the active client's payment
        // definitions, not free text.
        //
        // As a text column this was the most destructive cell on the grid: a
        // typo means PaymentTranslator matches nothing, and the next
        // RecalculatePayment nulls Дебит, Кредит, Каса and all four operation
        // fields — the row is silently stripped of its accounting. A picker
        // cannot produce a value that fails to match.
        //
        // Values already IN USE but absent from the client's list are added
        // back, exactly like the diary combo: an imported raw string that no
        // longer corresponds to a definition would otherwise render as an
        // empty cell the user can never re-pick.
        private static ColumnSpec PaymentCombo(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Combo,
                Options = () =>
                {
                    var names = new List<string>();

                    var client = AppState.ActiveClient;
                    if (client != null && client.PaymentDefinitions != null)
                        foreach (var d in client.PaymentDefinitions)
                            if (d != null && !string.IsNullOrWhiteSpace(d.Name) && !names.Contains(d.Name))
                                names.Add(d.Name);

                    var data = AppState.CurrentData;
                    if (data != null)
                        foreach (var item in data.Items)
                        {
                            string inUse = item.RawPaymentType;
                            if (!string.IsNullOrWhiteSpace(inUse) && !names.Contains(inUse))
                                names.Add(inUse);
                        }

                    return names;
                }
            };
        }

        private static ColumnSpec Combo(string key, string header)
        {
            return new ColumnSpec
            {
                Key = key,
                HeaderText = header,
                Kind = ColumnKind.Combo,
                Options = () =>
                {
                    List<string> keys;
                    var client = AppState.ActiveClient;
                    if (client != null && client.DDSDiaryPreferences != null)
                    {
                        keys = new List<string>();
                        foreach (var d in client.DDSDiaryPreferences)
                            if (d.IsVisible) keys.Add(d.DiaryKey);

                        var data = AppState.CurrentData;
                        if (data != null)
                        {
                            foreach (var item in data.Items)
                            {
                                string inUse = item.DDSKeyDisplay;
                                if (!string.IsNullOrEmpty(inUse) && !keys.Contains(inUse))
                                    keys.Add(inUse);
                            }
                        }
                    }
                    else
                    {
                        keys = DDSDiaryDefinitions.All.ConvertAll(d => d.DiaryKey);
                    }

                    return keys;
                }
            };
        }
    }
}
