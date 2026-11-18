using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    // The sales grid as Form1 built it: which columns, in which order, which of
    // them are locked, how each cell is tinted and which cells fail strict
    // validation. Everything here is a port of Form1's RebuildGridColumns /
    // IsCellInvalid / gridMain_CellFormatting with the WinForms painting
    // replaced by flags the browser paints.
    public static class SalesGrid
    {
        // Hard limit on operation-name fields, matching Счетоводство+'s import
        // truncation rule (Form1.OperationNameMaxLength).
        public const int OperationNameMaxLength = 30;

        // Hard limit on the Comment field forwarded to the STTV output row
        // (Form1.CommentMaxLength).
        public const int CommentMaxLength = 255;

        // Id of the "17-18 кол" seed entry — Елимар's forced seed diary.
        public const int ElimarSeedDiaryId = 5;

        // ===== session bootstrap =====

        // Every request against a sales workspace starts here: a workspace with
        // no active client (first visit, or its client was deleted elsewhere)
        // gets the first client, and the global default diary is in place —
        // what Program.Main + the Form1 constructor did once per window.
        public static void Ensure()
        {
            AppState.EnsureLoaded();
            var active = AppState.ActiveClient;
            Client resolved = null;
            if (active != null)
                resolved = AppState.Clients.FirstOrDefault(c => ReferenceEquals(c, active))
                        ?? AppState.Clients.FirstOrDefault(c => c.Id == active.Id);
            if (resolved == null) resolved = AppState.Clients.FirstOrDefault();
            if (!ReferenceEquals(resolved, active)) AppState.ActiveClient = resolved;

            if (AppState.DefaultDDSDiary == null)
                AppState.DefaultDDSDiary = DDSDiaryDefinitions.All.Find(d => d.DiaryKey == "11-12 кол");
        }

        // ===== columns =====

        // Static or "no import yet" → the client's stored profile; any other
        // import → the global preset for that source (Form1.RebuildGridColumns).
        public static bool UsesClientProfile
        {
            get
            {
                return !AppState.CurrentImportSource.HasValue ||
                       AppState.CurrentImportSource.Value == ExcelImportSource.Static;
            }
        }

        public static List<ColumnSpec> VisibleSpecs()
        {
            List<ColumnPreference> prefs;
            if (UsesClientProfile)
                prefs = GridColumnCatalog.Reconcile(AppState.ActiveClient?.ColumnPreferences);
            else if (AppState.CurrentImportSource == ExcelImportSource.Dynamic)
                prefs = GridColumnCatalog.BuildDynamicPreset(AppState.CurrentDynamicTemplate);
            else
                prefs = GridColumnCatalog.BuildImportPreset(AppState.CurrentImportSource.Value);

            var specs = new List<ColumnSpec>();
            foreach (var p in prefs)
            {
                if (!p.IsVisible) continue;
                var spec = GridColumnCatalog.Find(p.ColumnName);
                if (spec != null) specs.Add(spec);
            }

            // "8a" is an OPT-IN column, appended last, only for a client whose
            // Has8aTreatment is on.
            if (AppState.ActiveClient?.Preferences?.Has8aTreatment ?? false)
            {
                var spec8a = GridColumnCatalog.Find("Marker8a");
                if (spec8a != null) specs.Add(spec8a);
            }
            return specs;
        }

        public static bool DiffBaseLocked
        {
            get { return AppState.ActiveClient?.Preferences?.DiffBaseLocked ?? true; }
        }

        // column.ReadOnly as Form1 set it: get-only properties (computed),
        // AccountingDate (locked to its setter dialog), Diff_Base_Bool while the
        // client's DiffBaseLocked is on. The padlocked ЕИК / ДДС № / плащане
        // columns are NOT here — they are the second gate (LockPredicate), with
        // their own "unlock with 🔒" answer.
        public static bool ColumnReadOnly(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (GridValues.IsComputed(typeof(SourceContainer), key)) return true;
            if (key == "AccountingDate") return true;
            if (key == "Diff_Base_Bool" && DiffBaseLocked) return true;
            return false;
        }

        public static string LockGroup(string key)
        {
            switch (key)
            {
                case "CounterpartyEIK":
                case "CounterpartyVAT":
                    return "eik";
                case "RawPaymentType":
                    return "payment";
            }
            return null;
        }

        public static List<GridColumnDto> ColumnDtos(List<ColumnSpec> specs)
        {
            var list = new List<GridColumnDto>();
            foreach (var spec in specs)
            {
                var dto = GridValues.Column(spec, null, typeof(SourceContainer));
                dto.ReadOnly = ColumnReadOnly(spec.Key);
                dto.Lock = LockGroup(spec.Key);
                if (spec.Key == "Comment") dto.MaxLength = CommentMaxLength;
                if (spec.Key == "Marker8a")
                {
                    // The 8a combo shows its three legal states with their
                    // appendix captions; the stored value stays "", "01", "02".
                    dto.OptionCaptions = new List<string> { Marker8a.NoneCaption, Marker8a.NonFerrousCaption, Marker8a.GrainCaption };
                }
                list.Add(dto);
            }

            // Facturirane2: column M is the legal reason a VAT line is being
            // skipped, not a related-document reference.
            if (AppState.CurrentImportSource == ExcelImportSource.Facturirane2)
            {
                var misc = list.FirstOrDefault(c => c.Key == "MiscRelatedDocument");
                if (misc != null) misc.Header = "Основание за неначисляване на ДДС";
            }
            return list;
        }

        // ===== validation (Form1.IsCellInvalid, verbatim rules) =====

        private static bool IsBlank(string s) { return string.IsNullOrWhiteSpace(s); }

        public static readonly string[] ValidatedProps =
        {
            "DebitAccount", "CreditAccount",
            "MainOperationCode", "MainOperationName",
            "CashAccount", "CashOperationCode", "CashOperationStr",
            "Comment",
        };

        public static bool IsCellInvalid(string prop, SourceContainer row)
        {
            switch (prop)
            {
                case "DebitAccount": return IsBlank(row.DebitAccount);
                case "CreditAccount": return IsBlank(row.CreditAccount);
                case "MainOperationCode": return IsBlank(row.MainOperationCode);

                case "MainOperationName":
                    if (IsBlank(row.MainOperationName)) return true;
                    return row.MainOperationName.Length > OperationNameMaxLength;

                case "CashAccount": return row.HasSecondStatement && IsBlank(row.CashAccount);
                case "CashOperationCode": return row.HasSecondStatement && IsBlank(row.CashOperationCode);

                case "CashOperationStr":
                    if (!row.HasSecondStatement) return false;
                    if (IsBlank(row.CashOperationStr)) return true;
                    return row.CashOperationStr.Length > OperationNameMaxLength;

                case "Comment":
                    if (IsBlank(row.Comment)) return false;
                    return row.Comment.Length > CommentMaxLength;

                default:
                    return false;
            }
        }

        public static int CountRowInvalidCells(SourceContainer r)
        {
            int n = 0;
            foreach (var prop in ValidatedProps)
                if (IsCellInvalid(prop, r)) n++;
            return n;
        }

        public static int CountAllInvalidCells()
        {
            var data = AppState.CurrentData;
            if (data == null) return 0;
            int total = 0;
            foreach (var r in data.Items) total += CountRowInvalidCells(r);
            return total;
        }

        // ===== tints =====

        public static DDSDiaryDefinition ActiveClientMainDiary()
        {
            var client = AppState.ActiveClient;
            if (client == null || client.DDSDiaryPreferences == null) return null;
            foreach (var d in client.DDSDiaryPreferences)
                if (d.IsMain) return d;
            return null;
        }

        // Elimar / Microinvest / PlusMinus always fall back to ЕИК for ДДС №;
        // Dynamic and Shterevi only when their file's VAT column was missing.
        public static bool VatTintEnabled
        {
            get
            {
                var src = AppState.CurrentImportSource;
                return src == ExcelImportSource.Microinvest ||
                       src == ExcelImportSource.PlusMinus ||
                       src == ExcelImportSource.Elimar ||
                       (src == ExcelImportSource.Dynamic && AppState.DynamicVatFromEikFallback) ||
                       (src == ExcelImportSource.Shterevi && AppState.ShtereviVatFromEikFallback);
            }
        }

        // ===== rows =====

        public static GridRowDto Row(Workspace ws, SourceContainer row, List<ColumnSpec> specs, int mainDiaryId)
        {
            var dto = new GridRowDto
            {
                Id = ws.Rows.IdOf(row),
                V = new Dictionary<string, object>(specs.Count),
                S = GridValues.SearchBlob(row),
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

            // Diary-RGB tint: the DDS column and everything to its left, on
            // rows whose diary is NOT the client's IsMain one.
            var diary = row.DDSDiary;
            if (diary != null && diary.Id != mainDiaryId)
                dto.Tint = Formats.Hex(diary.R, diary.G, diary.B);

            if (row.FolderId == 0)
            {
                dto.X = new Dictionary<string, object> { { "folderZero", true } };
            }

            // „ДДС %" shade: "20" / "9" / "0", or "odd" (a mixed-rate document).
            if (row.VatRate != null)
            {
                int? std = row.VatRateStandard;
                if (dto.X == null) dto.X = new Dictionary<string, object>();
                dto.X["vatRate"] = std.HasValue ? std.Value.ToString() : "odd";
            }
            return dto;
        }

        public static List<GridRowDto> Rows(Workspace ws, IEnumerable<SourceContainer> rows, List<ColumnSpec> specs)
        {
            var main = ActiveClientMainDiary();
            int mainId = main != null ? main.Id : -1;
            var list = new List<GridRowDto>();
            foreach (var r in rows) list.Add(Row(ws, r, specs, mainId));
            return list;
        }

        // ===== aggregates the toolbar and status bar need after any change =====

        public static object Summary(Workspace ws)
        {
            var data = AppState.CurrentData;
            int count = data?.Items.Count ?? 0;
            bool folderZero = data != null && data.Items.Any(r => r.FolderId == 0);
            int oddVatRate = data == null ? 0 : data.Items.Count(r => r.VatRate != null && r.VatRateStandard == null);
            return new
            {
                rowCount = count,
                invalidCount = CountAllInvalidCells(),
                folderZero,
                oddVatRate,
                missingEik = AppState.MissingEik.Count,
                undoCount = ws.Undo.Count,
                undoNext = ws.Undo.NextLabel,
            };
        }

        // ===== the full state =====

        public static object State(Workspace ws)
        {
            Ensure();
            var client = AppState.ActiveClient;
            var data = AppState.CurrentData;
            var specs = VisibleSpecs();

            // Keep the row-id map from pinning rows an import or delete dropped.
            var live = new List<object>();
            if (data != null) live.AddRange(data.Items);
            live.AddRange(AppState.MissingEik.Pending);
            ws.Rows.Retain(live);

            var visibleDiaries = new List<object>();
            DDSDiaryDefinition main = null;
            if (client?.DDSDiaryPreferences != null)
            {
                foreach (var d in client.DDSDiaryPreferences)
                {
                    if (d.IsMain && main == null) main = d;
                    if (!d.IsVisible) continue;
                    visibleDiaries.Add(new { id = d.Id, key = d.DiaryKey, isMain = d.IsMain, color = Formats.Hex(d.R, d.G, d.B) });
                }
            }

            decimal folder = client?.FolderId ?? 0m;
            if (folder < CoreParser.FolderMin) folder = CoreParser.FolderMin;
            else if (folder > CoreParser.FolderMax) folder = CoreParser.FolderMax;

            var paymentNames = new List<string>();
            if (client?.PaymentDefinitions != null)
                foreach (var p in client.PaymentDefinitions)
                    if (!string.IsNullOrWhiteSpace(p.Name)) paymentNames.Add(p.Name);

            return new
            {
                clients = AppState.Clients.Select(c => new { id = c.Id, name = c.Name }).ToList(),
                activeClientId = client?.Id,
                client = client == null ? null : new
                {
                    id = client.Id,
                    name = client.Name,
                    bulstat = client.Bulstat,
                    folderText = CoreParser.FormatFolder(folder, Formats.BG),
                    diffBaseLocked = DiffBaseLocked,
                    diffBaseDefault = client.Preferences?.DiffBaseDefaultValue ?? false,
                    has8a = client.Preferences?.Has8aTreatment ?? false,
                },
                diaries = visibleDiaries,
                mainDiaryId = main?.Id,
                paymentTypes = paymentNames,
                importSource = AppState.CurrentImportSource?.ToString(),
                importSourceLabel = SalesImport.SourceLabel(AppState.CurrentImportSource),
                dynamicTemplate = AppState.CurrentImportSource == ExcelImportSource.Dynamic ? AppState.CurrentDynamicTemplate?.Name : null,
                columnSettingsEnabled = UsesClientProfile,
                vatTint = VatTintEnabled,
                columns = ColumnDtos(specs),
                rows = data == null ? new List<GridRowDto>() : Rows(ws, data.Items, specs),
                hasData = data != null,
                strictLocked = !SalesWorkspace.StrictOff(ws),
                summary = Summary(ws),
            };
        }
    }

    // Per-workspace UI state the server must enforce rather than trust.
    public static class SalesWorkspace
    {
        private const string StrictKey = "sales.strictOff";

        public static bool StrictOff(Workspace ws)
        {
            return ws.Get<object>(StrictKey) != null;
        }

        public static void SetStrictOff(Workspace ws, bool off)
        {
            ws.Set(StrictKey, off ? (object)true : null);
        }
    }
}
