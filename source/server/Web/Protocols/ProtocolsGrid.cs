using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Protocols
{
    // The date controls of ProtocolForm's „Номерация и дати“ band that are NOT
    // client settings: the two pickers and the „Счетоводна дата = документа“
    // checkbox. On the desktop they were plain controls read at the moment an
    // action ran (import, „Приложи датите“, a client switch); here the browser
    // owns them and mirrors every change into the workspace, so a server action
    // reads exactly what the user sees. „Дата на протокола = документа“ is a
    // client preference (ProtocolPreferences.ProtocolDateEqualsDocumentDate) and
    // lives on the client, as on the desktop.
    public sealed class ProtocolUiState
    {
        public DateTime AccountingDate;
        public DateTime ProtocolDate;
        public bool AccountingFromDoc;
    }

    // The протоколи grid as ProtocolForm built it: which columns
    // (RebuildGridColumns), which of them are locked, how each row is tinted
    // (gridMain_CellFormatting) and what the status strip says (RefreshStatus).
    public static class ProtocolsGrid
    {
        // ProtocolForm.OperationNameMaxLength / CommentMaxLength — the
        // MaxInputLength of the two caption columns and of the comment.
        public const int OperationNameMaxLength = 30;
        public const int CommentMaxLength = 255;

        private const string UiKey = "protocols.ui";

        // ===== session bootstrap (ProtocolForm constructor) =====

        public static void Ensure()
        {
            ProtocolAppState.EnsureLoaded();

            // EnsureLoaded keeps an active client the list still „contains“ —
            // but ProtocolClient.Equals keys on the ЕИК, so a deleted client
            // could survive through a namesake. Resolve by reference, then by
            // id, then fall back to the first client.
            var active = ProtocolAppState.ActiveClient;
            ProtocolClient resolved = null;
            if (active != null)
                resolved = ProtocolAppState.Clients.FirstOrDefault(c => ReferenceEquals(c, active))
                        ?? ProtocolAppState.Clients.FirstOrDefault(c => c.Id != 0 && c.Id == active.Id);
            if (resolved == null) resolved = ProtocolAppState.Clients.FirstOrDefault();
            if (!ReferenceEquals(resolved, active)) ProtocolAppState.ActiveClient = resolved;

            if (ProtocolAppState.CurrentData == null)
                ProtocolAppState.CurrentData = new ProtocolRowCollection();
        }

        // The form's date controls, initialised the way the constructor and
        // RefreshProtocolDateMode initialised them.
        public static ProtocolUiState Ui(Workspace ws)
        {
            return ws.GetOrAdd(UiKey, () => new ProtocolUiState
            {
                AccountingDate = ProtocolAppState.BatchAccountingDate.Date,
                ProtocolDate = ProtocolAppState.BatchProtocolDate.Date,
                AccountingFromDoc = ProtocolAppState.ActiveClient?.Preferences != null
                                    && ProtocolAppState.ActiveClient.Preferences.AccountingDateEqualsDocumentDate,
            });
        }

        // ProtocolForm.BatchAccountingDate — null means „each protocol takes
        // its own document's date“.
        public static DateTime? BatchAccountingDate(Workspace ws)
        {
            var ui = Ui(ws);
            return ui.AccountingFromDoc ? (DateTime?)null : ui.AccountingDate.Date;
        }

        // ProtocolForm.RefreshProtocolDateMode — the part that is UI state: the
        // „Счетоводна дата = документа“ box follows the client's preference
        // whenever the client (or its settings) change.
        public static void RefreshProtocolDateMode(Workspace ws)
        {
            var client = ProtocolAppState.ActiveClient;
            Ui(ws).AccountingFromDoc = client?.Preferences != null
                                       && client.Preferences.AccountingDateEqualsDocumentDate;
        }

        public static bool SkipBulgarian()
        {
            return ProtocolRowCollection.SkipBulgarian(ProtocolAppState.ActiveClient);
        }

        // ===== columns (ProtocolForm.RebuildGridColumns) =====

        // After a dynamic import the template's preset; otherwise (and after
        // „Колони“ resets the template) the client's stored profile.
        public static List<ColumnPreference> CurrentPrefs()
        {
            return ProtocolAppState.CurrentTemplate != null
                ? ProtocolGridColumnCatalog.BuildDynamicPreset(ProtocolAppState.CurrentTemplate)
                : ProtocolGridColumnCatalog.Reconcile(ProtocolAppState.ActiveClient?.ColumnPreferences);
        }

        public static List<ColumnSpec> VisibleSpecs()
        {
            var specs = new List<ColumnSpec>();
            foreach (var p in CurrentPrefs())
            {
                if (!p.IsVisible) continue;
                var spec = ProtocolGridColumnCatalog.Find(p.ColumnName);
                if (spec != null) specs.Add(spec);
            }
            return specs;
        }

        // column.ReadOnly as RebuildGridColumns set it: get-only / privately
        // set properties (DataGridView binds those read-only), the catalog's
        // ReadOnlyKeys, and „Основание“ — a readout of which маркер matched,
        // never an input.
        public static bool ColumnReadOnly(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (GridValues.IsComputed(typeof(ProtocolRow), key)) return true;
            if (ProtocolGridColumnCatalog.IsReadOnly(key)) return true;
            if (key == "GroundDisplay") return true;
            return false;
        }

        private static readonly Dictionary<string, string> ToolTips = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "IncludedInFile", "Отметнато = редът влиза във файла. Следва правилото за български контрагенти; отметка срещу правилото е ръчна корекция само за този ред." },
            { "ProtocolNo", "№ на протокола — винаги 10 цифри. Раздава се от „Последен използван №“ (Преномерирай); при генериране файлът получава поредица без празнини." },
            { "RawProtocolDate", "Дата на протокола (статия 1, поле 4) — датата на документа или една дата за пакета." },
            { "RawAccountingDate", "Счетоводна дата (статия 1, поле 6). Не може да е преди датата на документа." },
            { "IsBulgarianVat", "Разпознато по ДДС № при импорта и може да се поправи. Български контрагент не влиза във файла, ако правилото е включено." },
            { "IsEuVat", "Разпознато по ДДС № при импорта и може да се поправи. Само информативно." },
            { "AmountGross", "Сумата по документа = данъчната основа на протокола. Единствената редактируема сума — основата и данъкът се преизчисляват." },
            { "VatRateDisplay", "Ставката, по която се начислява данъкът върху сумата по документа." },
            { "Marker", "Ключът към „Основания и маркери“. Въведен маркер прикачва целия ред от таблицата (дневници, операция, кредит)." },
            { "GroundDisplay", "Кой маркер е съвпаднал. Празно = без основание — генерирането се отказва за такъв ред." },
            { "ProdColumnsDisplay", "Колоните в дневник продажби, в които влизат основата и данъкът." },
            { "CommentDisplay", "Коментарът (STTV) — единствената връзка към заместения документ. Ръчно въведен текст не се презаписва." },
        };

        public static List<GridColumnDto> ColumnDtos(List<ColumnSpec> specs)
        {
            var list = new List<GridColumnDto>();
            foreach (var spec in specs)
            {
                var dto = GridValues.Column(spec, null, typeof(ProtocolRow));
                dto.ReadOnly = ColumnReadOnly(spec.Key);
                if (spec.Key == "CommentDisplay") dto.MaxLength = CommentMaxLength;
                if (spec.Key == "OperationNameSales" || spec.Key == "OperationNamePurchases")
                    dto.MaxLength = OperationNameMaxLength;
                string tip;
                if (ToolTips.TryGetValue(spec.Key, out tip)) dto.ToolTip = tip;
                list.Add(dto);
            }
            return list;
        }

        // ===== rows (gridMain_CellFormatting, as flags the browser paints) =====

        // ProtocolForm.MatchesSearch: the search box sweeps these seven fields
        // and nothing else.
        public static string SearchBlob(ProtocolRow row)
        {
            var sb = new StringBuilder();
            foreach (var s in new[] { row.ProtocolNo, row.SupplierName, row.SupplierVat, row.SupplierEik,
                                      row.DocumentNo, row.GroundDisplay, row.Comment })
            {
                if (string.IsNullOrEmpty(s)) continue;
                sb.Append(s.ToLowerInvariant()).Append('\u0001');
            }
            return sb.ToString();
        }

        // Row states, in the desktop's order of precedence: a row that is valid
        // but filtered out of the file (struck through, grey), a row that cannot
        // be emitted at all (red), a row booked before its document (amber).
        public const string StateExcluded = "excluded";
        public const string StateInvalid = "invalid";
        public const string StateAccBefore = "accBefore";

        public static GridRowDto Row(Workspace ws, ProtocolRow row, List<ColumnSpec> specs, bool skipBg)
        {
            var dto = new GridRowDto
            {
                Id = ws.Rows.IdOf(row),
                V = new Dictionary<string, object>(specs.Count),
                S = SearchBlob(row),
            };

            foreach (var spec in specs)
            {
                object display;
                double? key;
                bool hasKey;
                GridValues.Cell(row, spec, out display, out key, out hasKey);
                dto.V[spec.Key] = display;
                if (hasKey)
                {
                    if (dto.K == null) dto.K = new Dictionary<string, double?>();
                    dto.K[spec.Key] = key;
                }
            }

            // The three date columns hold the raw text the user sees; they sort
            // by the date they parse to.
            DateKey(dto, specs, "RawProtocolDate", row.ProtocolDate);
            DateKey(dto, specs, "RawAccountingDate", row.AccountingDate);
            DateKey(dto, specs, "RawDocumentDate", row.DocumentDate);

            // Unclassified: the маркер matched no rule-set, so Ground is null.
            // The „Основание“ readout is blank and the row blocks Generate.
            if (row.Ground == null)
                dto.Inv = new List<string> { "Marker", "GroundDisplay" };

            // Ground tint — the classification's colour, white = none.
            var g = row.Ground;
            if (g != null && (g.R != 255 || g.G != 255 || g.B != 255))
                dto.Tint = SafeTint(g.R, g.G, g.B);

            // A Български/ЕС flag the user corrected by hand, tinted so it
            // cannot be read as something the import detected.
            if (row.VatFlagsOverridden)
                dto.CellTint = new Dictionary<string, string>
                {
                    { "IsBulgarianVat", Formats.Hex(255, 244, 204) },
                    { "IsEuVat", Formats.Hex(255, 244, 204) },
                };

            string state = null;
            if (row.IsEmittable && !row.IsIncludedInOutput(skipBg)) state = StateExcluded;
            else if (!row.IsEmittable) state = StateInvalid;
            else if (row.AccountingDateBeforeDocument) state = StateAccBefore;
            if (state != null)
                dto.X = new Dictionary<string, object> { { "state", state } };

            return dto;
        }

        private static void DateKey(GridRowDto dto, List<ColumnSpec> specs, string key, DateTime? value)
        {
            if (!specs.Any(s => s.Key == key)) return;
            if (dto.K == null) dto.K = new Dictionary<string, double?>();
            dto.K[key] = Formats.DateKey(value);
        }

        // The seed palette carries one light magenta (ВОП, 242/206/239). The web
        // build uses no purple / magenta / pink anywhere, so a tint in that hue
        // band is turned to the same lightness in teal; every other tint is
        // shown exactly as stored.
        public static string SafeTint(int r, int g, int b)
        {
            double rf = Formats.Clamp(r) / 255.0, gf = Formats.Clamp(g) / 255.0, bf = Formats.Clamp(b) / 255.0;
            double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
            double l = (max + min) / 2, d = max - min;
            if (d < 0.02) return Formats.Hex(r, g, b);

            double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            double h;
            if (max == rf) h = ((gf - bf) / d) % 6;
            else if (max == gf) h = (bf - rf) / d + 2;
            else h = (rf - gf) / d + 4;
            h *= 60;
            if (h < 0) h += 360;

            if (h < 255 || h > 345) return Formats.Hex(r, g, b);

            // HSL → RGB with the hue moved to teal.
            double nh = 172;
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs((nh / 60) % 2 - 1));
            double m = l - c / 2;
            double r1 = 0, g1 = 0, b1 = 0;
            if (nh < 60) { r1 = c; g1 = x; }
            else if (nh < 120) { r1 = x; g1 = c; }
            else if (nh < 180) { g1 = c; b1 = x; }
            else if (nh < 240) { g1 = x; b1 = c; }
            else if (nh < 300) { r1 = x; b1 = c; }
            else { r1 = c; b1 = x; }
            return Formats.Hex((int)Math.Round((r1 + m) * 255), (int)Math.Round((g1 + m) * 255), (int)Math.Round((b1 + m) * 255));
        }

        public static List<GridRowDto> Rows(Workspace ws, IEnumerable<ProtocolRow> rows, List<ColumnSpec> specs)
        {
            bool skip = SkipBulgarian();
            var list = new List<GridRowDto>();
            foreach (var r in rows) list.Add(Row(ws, r, specs, skip));
            return list;
        }

        // ===== the status strip (ProtocolForm.RefreshStatus, verbatim) =====

        public static object Summary(Workspace ws)
        {
            var data = ProtocolAppState.CurrentData;
            var client = ProtocolAppState.ActiveClient;

            int num = 0;      // emittable
            int num2 = 0;     // no protocol date — will not be written
            int num3 = 0;     // дневник продажби only (EmitPok = false)
            int num4 = 0;     // unverified rule-set
            decimal num5 = 0m, num6 = 0m, v = 0m;

            if (data != null)
            {
                foreach (var item in data.Items)
                {
                    if (!item.IsEmittable)
                    {
                        num2++;
                        continue;
                    }
                    num++;
                    decimal valueOrDefault = item.AmountTax.GetValueOrDefault();
                    v += item.AmountNet.GetValueOrDefault();
                    num5 += valueOrDefault;
                    if (item.Ground != null && !item.Ground.EmitPok)
                    {
                        num3++;
                        continue;
                    }
                    if (item.CreditRight != ProtocolCreditRight.NoCredit)
                        num6 += valueOrDefault;
                    if (item.Ground != null && !item.Ground.Verified)
                        num4++;
                }
            }

            decimal v2 = num5 - num6;
            var sb = new StringBuilder();
            sb.Append("Протоколи: ").Append(num);
            if (num2 > 0)
                sb.Append("   ·   без дата на протокол (няма да излязат): ").Append(num2);
            sb.Append("   ·   ДО: ").Append(Formats.Money(v));
            sb.Append("   ·   начислен ДДС: ").Append(Formats.Money(num5));
            sb.Append("   ·   приспаднат: ").Append(Formats.Money(num6));
            sb.Append("   ·   ефект в СД: ").Append(Formats.Money(v2));
            if (num3 > 0)
                sb.Append("   ·   само в продажби: ").Append(num3);
            if (num4 > 0)
                sb.Append("   ·   ⚠ непотвърдено основание: ").Append(num4);

            bool skip = SkipBulgarian();
            int unclassified = 0, unclassifiedAll = 0, noNumber = 0;
            if (data != null)
            {
                foreach (var r in data.Items)
                {
                    if (r.Ground == null) unclassifiedAll++;
                    if (!r.IsIncludedInOutput(skip)) continue;
                    if (r.Ground == null) unclassified++;
                    if (string.IsNullOrWhiteSpace(r.ProtocolNo)) noNumber++;
                }
            }

            return new
            {
                rowCount = data?.Count ?? 0,
                statusText = sb.ToString(),
                statusBad = num2 > 0 || num4 > 0,
                emittable = num,
                canGenerate = num > 0,
                included = data == null ? 0 : data.CountIncludedInOutput(client),
                droppedBg = data == null ? 0 : data.CountDroppedAsBulgarian(client),
                accBefore = data == null ? 0 : data.CountAccountingBeforeDocument(),
                unclassified,
                unclassifiedAll,
                noNumber,
                missingEik = ProtocolAppState.MissingEik.Count,
                undoCount = ws.Undo.Count,
                undoNext = ws.Undo.NextLabel,
                nextNo = NextNoLabel(),
            };
        }

        // ProtocolForm.RefreshNextNoLabel.
        public static string NextNoLabel()
        {
            var client = ProtocolAppState.ActiveClient;
            return client == null ? "" : "следващ: " + client.NextDocumentId(1);
        }

        // ProtocolForm.SuggestFileName.
        public static string SuggestFileName(ProtocolClient client)
        {
            string text = client != null ? client.Name : "протоколи";
            foreach (char oldChar in Path.GetInvalidFileNameChars())
                text = (text ?? "").Replace(oldChar, '_');
            return "Протоколи_" + text + ".txt";
        }

        // ===== the full state =====

        public static object State(Workspace ws)
        {
            Ensure();
            var client = ProtocolAppState.ActiveClient;
            var data = ProtocolAppState.CurrentData;
            var specs = VisibleSpecs();
            var ui = Ui(ws);

            var live = new List<object>();
            live.AddRange(data.Items);
            live.AddRange(ProtocolAppState.MissingEik.Pending);
            ws.Rows.Retain(live);

            var prefs = client?.Preferences ?? new ProtocolPreferences();

            // ProtocolForm.RefreshCmbMarker — the client's non-blank markers.
            var markers = new List<string>();
            if (client?.MarkerPresets != null)
                foreach (var p in client.MarkerPresets)
                    if (!string.IsNullOrWhiteSpace(p.Marker)) markers.Add(p.Marker.Trim());

            decimal folder = client?.FolderId ?? 0m;

            return new
            {
                clients = ProtocolAppState.Clients.Select(c => new { id = c.Id, name = c.Name }).ToList(),
                activeClientId = client?.Id,
                client = client == null ? null : new
                {
                    id = client.Id,
                    name = client.Name,
                    bulstat = client.Bulstat,
                    folderText = CoreParser.FormatFolder(folder, Formats.BG),
                    lastNo = prefs.LastDocumentId ?? "",
                    protocolDateFromDoc = prefs.ProtocolDateEqualsDocumentDate,
                    skipBulgarian = prefs.SkipBulgarianCounterparties,
                    outputVersion = prefs.OutputVersion == ProtocolPreferences.OutputVersionV3 ? 3 : 2,
                    autoAdvance = prefs.AutoAdvanceNumbering,
                    suggestedFileName = SuggestFileName(client),
                },
                ui = new
                {
                    accountingDate = Formats.IsoDate(ui.AccountingDate),
                    protocolDate = Formats.IsoDate(ui.ProtocolDate),
                    accountingFromDoc = ui.AccountingFromDoc,
                },
                markers,
                creditCaptions = ProtocolRow.CreditCaptions,
                vatRateCaptions = ProtocolRow.VatRateCaptions,
                templateName = ProtocolAppState.CurrentTemplate?.Name,
                columns = ColumnDtos(specs),
                rows = Rows(ws, data.Items, specs),
                hasData = data.Count > 0,
                summary = Summary(ws),
            };
        }

        internal static Dictionary<string, object> RowsReply(Workspace ws, IEnumerable<ProtocolRow> rows,
                                                             string message = null, bool warn = false)
        {
            var specs = VisibleSpecs();
            return new Dictionary<string, object>
            {
                { "rows", Rows(ws, rows.Where(r => r != null).Distinct(), specs) },
                { "message", message },
                { "warn", warn },
                { "summary", Summary(ws) },
            };
        }
    }
}
