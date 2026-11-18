using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Purchases
{
    // The purchases grid as PurchaseForm built it: which columns, in which
    // order, which are read-only, how each cell is tinted and which cells fail
    // strict validation. A port of PurchaseForm.RebuildGridColumns /
    // IsCellInvalid / gridMain_CellFormatting / MatchesSearch with the WinForms
    // painting replaced by flags the browser paints.
    public static class PurchasesGrid
    {
        // PurchaseForm.OperationNameMaxLength / CommentMaxLength.
        public const int OperationNameMaxLength = 30;
        public const int CommentMaxLength = 255;

        // ===== session bootstrap (PurchaseForm constructor) =====

        public static void Ensure()
        {
            // First touch of the purchases tables happens here, never at
            // startup — see PurchaseAppState.EnsureLoaded / PurchaseRepository.
            PurchaseAppState.EnsureLoaded();

            if (PurchaseAppState.CurrentData == null)
                PurchaseAppState.CurrentData = new PurchaseRowCollection();
        }

        public static PurchasePreferences Prefs(PurchaseClient client)
        {
            return client?.Preferences ?? new PurchasePreferences();
        }

        // ===== columns (PurchaseForm.RebuildGridColumns) =====

        // After a dynamic import the preset is driven by what the template
        // actually mapped; otherwise the client's stored preferences apply.
        public static bool UsesClientProfile
        {
            get { return PurchaseAppState.CurrentTemplate == null; }
        }

        public static List<ColumnSpec> VisibleSpecs()
        {
            List<ColumnPreference> prefs;
            if (UsesClientProfile)
            {
                var client = PurchaseAppState.ActiveClient;
                prefs = PurchaseGridColumnCatalog.Reconcile(client != null ? client.ColumnPreferences : null);
            }
            else
            {
                prefs = PurchaseGridColumnCatalog.BuildDynamicPreset(PurchaseAppState.CurrentTemplate);
            }

            var specs = new List<ColumnSpec>();
            foreach (var p in prefs)
            {
                if (!p.IsVisible) continue;
                var spec = PurchaseGridColumnCatalog.Find(p.ColumnName);
                if (spec != null) specs.Add(spec);
            }
            return specs;
        }

        // The treatment column honours the client's lock — a locked client
        // can't flip it by mistake (RebuildGridColumns).
        public static bool TreatmentColumnLocked
        {
            get
            {
                var client = PurchaseAppState.ActiveClient;
                return client != null && client.Preferences != null && client.Preferences.TreatmentLocked;
            }
        }

        // column.ReadOnly as RebuildGridColumns set it: get-only (computed)
        // properties — DataGridView marked those read-only when it bound them —
        // the five derived columns it listed by name, and the treatment column
        // while the client's TreatmentLocked preference is on.
        public static bool ColumnReadOnly(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (GridValues.IsComputed(typeof(PurchaseRow), key)) return true;
            switch (key)
            {
                case "AccountingDate":
                case "DocumentTypeCode":
                case "PaymentKey":
                case "PaymentMatched":
                case "DocumentTypeMatched":
                    return true;
                case "TreatmentDisplay":
                    return TreatmentColumnLocked;
            }
            return false;
        }

        // The padlocks of the toolbar, extended to the cells they guard (the
        // rule Session 09-17 §6 established: typing, paste and the setters answer
        // to one switch). The treatment padlock only guards the column while the
        // client preference leaves it editable — otherwise the column is simply
        // read-only and unlocking would promise something it cannot do.
        public static string LockGroup(string key)
        {
            switch (key)
            {
                case "CounterpartyEIK":
                case "CounterpartyVAT":
                    return "eik";
                case "RawPaymentType":
                    return "payment";
                case "TreatmentDisplay":
                    return TreatmentColumnLocked ? null : "treatment";
            }
            return null;
        }

        public static int MaxLengthOf(string key)
        {
            switch (key)
            {
                case "Comment": return CommentMaxLength;
                case "MainOperationName":
                case "CashOperationName":
                    return OperationNameMaxLength;
            }
            return 0;
        }

        public static List<GridColumnDto> ColumnDtos(List<ColumnSpec> specs)
        {
            var list = new List<GridColumnDto>();
            foreach (var spec in specs)
            {
                var dto = GridValues.Column(spec, null, typeof(PurchaseRow));
                dto.ReadOnly = ColumnReadOnly(spec.Key);
                dto.Lock = LockGroup(spec.Key);
                dto.MaxLength = MaxLengthOf(spec.Key);
                list.Add(dto);
            }
            return list;
        }

        // ===== validation (PurchaseForm.IsCellInvalid, verbatim rules) =====

        // "Blank" here means "norms away to nothing", not merely whitespace: the
        // "-" sentinel source spreadsheets use for „not applicable" must count as
        // missing — the same normalizer the document folder uses, so the grid
        // and the file agree on what counts as present.
        private static bool IsBlank(string s)
        {
            return AiAccounting.AiAccParse.Norm(s) == null;
        }

        private static string GetStringProp(PurchaseRow row, string prop)
        {
            switch (prop)
            {
                case "ExpenseAccount": return row.ExpenseAccount;
                case "PayableAccount": return row.PayableAccount;
                case "MainOperationCode": return row.MainOperationCode;
                case "MainOperationName": return row.MainOperationName;
                case "CashAccount": return row.CashAccount;
                case "CashOperationCode": return row.CashOperationCode;
                case "CashOperationName": return row.CashOperationName;
                default: return null;
            }
        }

        public static bool IsCellInvalid(string prop, PurchaseRow row)
        {
            switch (prop)
            {
                case "ExpenseAccount":
                case "PayableAccount":
                case "MainOperationCode":
                    return IsBlank(GetStringProp(row, prop));

                case "MainOperationName":
                    if (IsBlank(row.MainOperationName)) return true;
                    return row.MainOperationName.Length > OperationNameMaxLength;

                case "CashAccount":
                case "CashOperationCode":
                    return row.HasSecondStatement && IsBlank(GetStringProp(row, prop));

                case "CashOperationName":
                    if (!row.HasSecondStatement) return false;
                    if (IsBlank(row.CashOperationName)) return true;
                    return row.CashOperationName.Length > OperationNameMaxLength;

                case "Comment":
                    // Optional — only an overflow (from an import that ignored
                    // the cap) trips it.
                    if (IsBlank(row.Comment)) return false;
                    return row.Comment.Length > CommentMaxLength;

                case "CounterpartyVAT":
                    // Счетоводство+ keys partners on ДДС №; blank is
                    // unrecoverable downstream, so it is a hard error.
                    return IsBlank(row.CounterpartyVAT);

                case "AccountingDate":
                    // The tax period sits in an earlier month than the document
                    // date, so the accounting date can't be derived without
                    // leaving the period.
                    return row.IsAccountingDateInvalid;

                default:
                    return false;
            }
        }

        public static readonly string[] ValidatedProps =
        {
            "ExpenseAccount", "PayableAccount",
            "MainOperationCode", "MainOperationName",
            "CashAccount", "CashOperationCode", "CashOperationName",
            "CounterpartyVAT", "AccountingDate", "Comment",
        };

        public static int CountRowInvalidCells(PurchaseRow r)
        {
            int n = 0;
            foreach (var prop in ValidatedProps)
                if (IsCellInvalid(prop, r)) n++;
            return n;
        }

        public static int CountAllInvalidCells()
        {
            var data = PurchaseAppState.CurrentData;
            if (data == null) return 0;
            int total = 0;
            foreach (var r in data.Items) total += CountRowInvalidCells(r);
            return total;
        }

        // ===== search (PurchaseForm.MatchesSearch) =====
        //
        // The purchases search box looks in seven fields only — № документ ·
        // контрагент · ЕИК · ДДС № · Дт сметка · операция · коментар — so the
        // blob the browser searches holds exactly those.
        public static string SearchBlob(PurchaseRow row)
        {
            var sb = new StringBuilder();
            Append(sb, row.DocID);
            Append(sb, row.CounterpartyName);
            Append(sb, row.CounterpartyEIK);
            Append(sb, row.CounterpartyVAT);
            Append(sb, row.ExpenseAccount);
            Append(sb, row.MainOperationName);
            Append(sb, row.Comment);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            sb.Append(v.ToLowerInvariant()).Append('\u0001');
        }

        // ===== tints (gridMain_CellFormatting) =====

        // The treatment tint comes from the client's stored RGB. The seed gives
        // the two чл.163а treatments a pink-lilac (242,206,239); the web build
        // keeps every colour out of the violet / magenta band, so a hue in that
        // band is rendered at the same lightness and saturation on a yellow-green
        // hue instead. Display only — the stored colour is untouched.
        public static string SafeTint(int r, int g, int b)
        {
            r = Formats.Clamp(r); g = Formats.Clamp(g); b = Formats.Clamp(b);
            double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
            double max = Math.Max(rf, Math.Max(gf, bf)), min = Math.Min(rf, Math.Min(gf, bf));
            double l = (max + min) / 2, d = max - min;
            if (d < 0.02) return Formats.Hex(r, g, b);   // grey / white — no hue

            double s = d / (1 - Math.Abs(2 * l - 1));
            double h;
            if (max == rf) h = 60 * (((gf - bf) / d) % 6);
            else if (max == gf) h = 60 * (((bf - rf) / d) + 2);
            else h = 60 * (((rf - gf) / d) + 4);
            if (h < 0) h += 360;

            if (h < 250 || h > 345) return Formats.Hex(r, g, b);

            // hsl(75°, s, l) → rgb
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double hh = 75 / 60.0;
            double x = c * (1 - Math.Abs(hh % 2 - 1));
            double m = l - c / 2;
            return Formats.Hex((int)Math.Round((x + m) * 255), (int)Math.Round((c + m) * 255), (int)Math.Round(m * 255));
        }

        // ===== rows =====

        public static GridRowDto Row(Workspace ws, PurchaseRow row, List<ColumnSpec> specs,
                                     int defaultTreatmentId, bool foreignTint)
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

            foreach (var prop in ValidatedProps)
            {
                if (!IsCellInvalid(prop, row)) continue;
                if (dto.Inv == null) dto.Inv = new List<string>();
                dto.Inv.Add(prop);
            }

            // Treatment tint — on columns at or left of the treatment column,
            // ONLY for rows that are NOT on the client's default, so the ordinary
            // case stays quiet and the exceptions stand out.
            var t = row.Treatment;
            if (t != null && t.Id != defaultTreatmentId)
                dto.Tint = SafeTint(t.R, t.G, t.B);

            Dictionary<string, object> x = null;
            if (row.FolderId == 0) (x = x ?? new Dictionary<string, object>())["folderZero"] = true;
            // Чужд контрагент — the document will be truncated to Row 1 + Row 2.
            if (foreignTint && !row.CounterpartyIsBulgarian) (x = x ?? new Dictionary<string, object>())["foreign"] = true;
            // A manually set check wins the cell, whichever way it points.
            if (row.CounterpartyOriginIsOverridden) (x = x ?? new Dictionary<string, object>())["originSet"] = true;
            dto.X = x;
            return dto;
        }

        public static int DefaultTreatmentId()
        {
            var client = PurchaseAppState.ActiveClient;
            return client != null ? client.DefaultTreatment.Id : -1;
        }

        // Only tint when the switch is ON: with it off the user has decided the
        // distinction doesn't change their output (RecomputeFormattingCaches).
        public static bool ForeignTintEnabled
        {
            get
            {
                var c = PurchaseAppState.ActiveClient;
                return c != null && c.ForeignHeaderOnly;
            }
        }

        public static List<GridRowDto> Rows(Workspace ws, IEnumerable<PurchaseRow> rows, List<ColumnSpec> specs)
        {
            int def = DefaultTreatmentId();
            bool foreign = ForeignTintEnabled;
            var list = new List<GridRowDto>();
            foreach (var r in rows) list.Add(Row(ws, r, specs, def, foreign));
            return list;
        }

        // ===== aggregates the toolbar and status bar need after any change =====

        public static object Summary(Workspace ws)
        {
            var data = PurchaseAppState.CurrentData;
            int count = data?.Items.Count ?? 0;
            return new
            {
                rowCount = count,
                // „Редове: n → Документи: m" — a mistyped № документ merges two
                // invoices silently, and this is where that shows up.
                docCount = data?.DistinctDocumentCount ?? 0,
                invalidCount = CountAllInvalidCells(),
                folderZero = data != null && data.Items.Any(r => r.FolderId == 0),
                missingEik = PurchaseAppState.MissingEik.Count,
                undoCount = ws.Undo.Count,
                undoNext = ws.Undo.NextLabel,
            };
        }

        // „Покупки_<клиент>.txt" — SuggestFileName.
        public static string SuggestFileName(PurchaseClient client)
        {
            string name = client != null ? client.Name : "разходи";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return "Разходи_" + name + ".txt";
        }

        // ===== the full state =====

        public static object State(Workspace ws)
        {
            Ensure();
            var client = PurchaseAppState.ActiveClient;
            var data = PurchaseAppState.CurrentData;
            var specs = VisibleSpecs();

            // Keep the row-id map from pinning rows an import or delete dropped.
            var live = new List<object>();
            if (data != null) live.AddRange(data.Items);
            live.AddRange(PurchaseAppState.MissingEik.Pending);
            ws.Rows.Retain(live);

            decimal folder = client?.FolderId ?? 0m;

            var payments = new List<string>();
            if (client?.PaymentDefinitions != null)
                foreach (var d in client.PaymentDefinitions) payments.Add(d?.Name ?? "");

            // RefreshCmbTreatment — the client's VISIBLE treatments.
            var treatments = (client != null && client.Treatments != null
                    ? client.Treatments.Where(t => t.IsVisible)
                    : PurchaseTreatments.All.AsEnumerable())
                .Select(t => new { id = t.Id, label = t.Label })
                .ToList();

            var prefs = Prefs(client);

            return new
            {
                clients = PurchaseAppState.Clients.Select(c => new { id = c.Id, name = c.Name }).ToList(),
                activeClientId = client?.Id,
                client = client == null ? null : new
                {
                    id = client.Id,
                    name = client.Name,
                    bulstat = client.Bulstat,
                    folderText = CoreParser.FormatFolder(folder, Formats.BG),
                    // The treatment setter's padlock takes the client's own
                    // preference as its default state (RefreshCmbTreatment).
                    treatmentLocked = prefs.TreatmentLocked,
                    foreignHeaderOnly = client.ForeignHeaderOnly,
                    defaultTreatment = client.DefaultTreatment?.Label,
                },
                paymentTypes = payments,
                treatments,
                template = PurchaseAppState.CurrentTemplate?.Name,
                columnSettingsEnabled = UsesClientProfile,
                vatTint = PurchaseAppState.VatFromEikFallback,
                foreignTint = ForeignTintEnabled,
                columns = ColumnDtos(specs),
                rows = data == null ? new List<GridRowDto>() : Rows(ws, data.Items, specs),
                hasData = data != null && data.Items.Count > 0,
                imported = PurchaseAppState.CurrentTemplate != null,
                strict = PurchasesWorkspace.Strict(ws),
                suggestedFileName = SuggestFileName(client),
                summary = Summary(ws),
            };
        }
    }

    // Per-workspace UI state the server must enforce rather than trust.
    public static class PurchasesWorkspace
    {
        private const string StrictOffKey = "purchases.strictOff";

        // „Строга проверка" — on by default (chkStrict.Checked = true). The
        // purchases form toggles it freely; there is no password on this side.
        public static bool Strict(Workspace ws)
        {
            return ws.Get<object>(StrictOffKey) == null;
        }

        public static void SetStrict(Workspace ws, bool on)
        {
            ws.Set(StrictOffKey, on ? null : (object)true);
        }
    }
}
