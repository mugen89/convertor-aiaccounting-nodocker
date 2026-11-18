using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Foreign
{
    // The „Чуждестранни документи" grid as ForeignForm built it: which columns,
    // which of them are locked, how each row is tinted and which cells fail the
    // strict check. A port of ForeignForm.RebuildGridColumns / IsCellInvalid /
    // gridMain_CellFormatting / RefreshStatus with the WinForms painting replaced
    // by flags the browser paints.
    public static class ForeignGrid
    {
        // ForeignForm.OperationNameMaxLength — the etalon 30-char cap.
        public const int OperationNameMaxLength = 30;

        // ForeignForm.OriginBulgarian / OriginForeign — the „Произход" setter.
        public const string OriginBulgarian = "Български (без протокол)";
        public const string OriginForeign = "Чужд (издай протокол)";

        public static ForeignClient Client { get { return ForeignAppState.ActiveClient; } }
        public static ForeignRowCollection Data { get { return ForeignAppState.CurrentData; } }

        // ===== session bootstrap (the ForeignForm constructor) =====
        //
        // Every request against a „Чуждестранни документи" workspace starts
        // here: the lazy schema + client list (EnsureLoaded), a data set to bind
        // to, and the Attach that points the purchase / protocol statics of THIS
        // workspace at the active client's nested settings. Attach is
        // idempotent, so re-running it per request keeps the projections current
        // after anything that replaced the row list.
        public static void Ensure()
        {
            var before = ForeignAppState.ActiveClient;
            ForeignAppState.EnsureLoaded();

            // The workspace's client is gone (deleted from another tab):
            // ForeignForm.DropDeletedClient — the loaded batch belonged to it, so
            // it must not be shown under another client's settings.
            if (before != null && !ReferenceEquals(before, ForeignAppState.ActiveClient))
            {
                ForeignAppState.CurrentData = new ForeignRowCollection();
                ForeignAppState.CurrentTemplate = null;
                ForeignAppState.MissingEik.Reset();
            }

            if (ForeignAppState.CurrentData == null)
                ForeignAppState.CurrentData = new ForeignRowCollection();

            ForeignAppState.Attach(ForeignAppState.ActiveClient);
        }

        // ForeignForm.PersistClient — a failed save is reported, never fatal.
        public static void PersistClient()
        {
            var client = Client;
            if (client == null) return;

            try { ForeignRepository.Save(client); }
            catch (Exception ex)
            {
                RequestNotices.Error("Грешка", "Грешка при запис на настройките: " + ex.Message);
            }
        }

        // ===== columns (ForeignForm.RebuildGridColumns) =====

        public static List<ColumnSpec> VisibleSpecs()
        {
            var specs = new List<ColumnSpec>();
            var client = Client;
            if (client == null) return specs;

            var prefs = ForeignGridColumnCatalog.Reconcile(client.ColumnPreferences);
            client.ColumnPreferences = prefs;

            foreach (var pref in prefs)
            {
                if (!pref.IsVisible) continue;
                var spec = ForeignGridColumnCatalog.Find(pref.ColumnName);
                if (spec != null) specs.Add(spec);
            }
            return specs;
        }

        // column.ReadOnly as the form set it, plus what DataGridView made
        // read-only on its own when it bound a get-only property.
        public static bool ColumnReadOnly(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (ForeignGridColumnCatalog.IsReadOnly(key)) return true;
            return GridValues.IsComputed(typeof(ForeignRow), key);
        }

        // The three raw amount columns are text in the catalog (they are the
        // editable inputs), but they read as numbers — right-aligned and sorted
        // by their parsed value.
        private static readonly Dictionary<string, Func<ForeignRow, decimal?>> AmountKeys =
            new Dictionary<string, Func<ForeignRow, decimal?>>(StringComparer.Ordinal)
            {
                { "RawAmountNet", r => r.AmountNet },
                { "RawAmountTax", r => r.AmountTax },
                { "RawAmountTotal", r => r.AmountTotal },
            };

        private static readonly Dictionary<string, Func<ForeignRow, DateTime?>> DateKeys =
            new Dictionary<string, Func<ForeignRow, DateTime?>>(StringComparer.Ordinal)
            {
                { "RawProtocolDate", r => r.ProtocolDate },
                { "RawProtocolAccountingDate", r => r.ProtocolAccountingDate },
            };

        public static List<GridColumnDto> ColumnDtos(List<ColumnSpec> specs)
        {
            var list = new List<GridColumnDto>();
            foreach (var spec in specs)
            {
                var dto = GridValues.Column(spec, null, typeof(ForeignRow));
                dto.ReadOnly = ColumnReadOnly(spec.Key);
                if (AmountKeys.ContainsKey(spec.Key)) dto.Align = "right";
                if (DateKeys.ContainsKey(spec.Key)) dto.Align = "center";
                if (spec.Key == "IsBulgarian")
                    dto.ToolTip = "✓ български → пълен документ в разходите, БЕЗ протокол · "
                                + "✗ чужд → съкратен документ (Ред 1 + Ред 2) ПЛЮС протокол";
                list.Add(dto);
            }
            return list;
        }

        // ===== strict validation (ForeignForm.IsCellInvalid, verbatim) =====
        //
        // Only fields that genuinely stop the output are checked.
        public static bool IsCellInvalid(ForeignRow row, string key)
        {
            switch (key)
            {
                // Покупките — сметките и операцията на Ред 2.
                case "ExpenseAccount":     return string.IsNullOrWhiteSpace(row.ExpenseAccount);
                case "PayableAccount":     return string.IsNullOrWhiteSpace(row.PayableAccount);
                case "MainOperationCode":  return string.IsNullOrWhiteSpace(row.MainOperationCode);
                case "MainOperationName":  return string.IsNullOrWhiteSpace(row.MainOperationName)
                                               || (row.MainOperationName ?? "").Length > OperationNameMaxLength;

                // Касовата статия — само когато е поискана.
                case "CashAccount":        return row.HasSecondStatement && string.IsNullOrWhiteSpace(row.CashAccount);
                case "CashOperationCode":  return row.HasSecondStatement && string.IsNullOrWhiteSpace(row.CashOperationCode);
                case "CashOperationName":  return row.HasSecondStatement && string.IsNullOrWhiteSpace(row.CashOperationName);

                // Документът.
                case "DocID":              return string.IsNullOrWhiteSpace(row.DocID);
                case "DocDate":            return row.DocDate == null;
                case "SupplierName":       return string.IsNullOrWhiteSpace(row.SupplierName);
                case "SupplierVAT":        return string.IsNullOrWhiteSpace(row.SupplierVAT);

                // Протоколът — само за редовете, които правят протокол.
                case "Marker":             return row.ProtocolUnclassified;
                case "GroundDisplay":      return row.ProtocolUnclassified;
                case "ProtocolNo":         return row.MakesProtocol && string.IsNullOrWhiteSpace(row.ProtocolNo);
                case "RawProtocolDate":    return row.MakesProtocol && row.ProtocolDate == null;

                default: return false;
            }
        }

        // ForeignForm.CountInvalid — over the columns ON the grid, exactly as the
        // form counted them (a hidden column cannot be fixed, so it cannot block).
        public static int CountInvalid(List<ColumnSpec> specs)
        {
            var data = Data;
            if (data == null) return 0;

            int n = 0;
            foreach (var row in data.Items)
                foreach (var spec in specs)
                    if (IsCellInvalid(row, spec.Key)) n++;
            return n;
        }

        // ===== search (ForeignForm.Matches) =====
        //
        // Deliberately NOT every column: a search that matches an account number
        // returns half the file. The blob holds exactly the fields the desktop
        // search looked at.
        public static string SearchBlob(ForeignRow row)
        {
            var sb = new StringBuilder();
            Append(sb, row.DocID);
            Append(sb, row.SupplierName);
            Append(sb, row.SupplierEIK);
            Append(sb, row.SupplierVAT);
            Append(sb, row.ProtocolNo);
            Append(sb, row.Marker);
            Append(sb, row.GroundDisplay);
            Append(sb, row.Comment);
            Append(sb, row.ProtocolComment);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            sb.Append(s.ToLowerInvariant()).Append('\u0001');
        }

        // ===== rows =====

        public static GridRowDto Row(Workspace ws, ForeignRow row, List<ColumnSpec> specs, bool strict)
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

                Func<ForeignRow, decimal?> amount;
                Func<ForeignRow, DateTime?> date;
                if (AmountKeys.TryGetValue(spec.Key, out amount))
                {
                    var v = amount(row);
                    key = v.HasValue ? (double?)(double)v.Value : null;
                    hasKey = true;
                }
                else if (DateKeys.TryGetValue(spec.Key, out date))
                {
                    key = Formats.DateKey(date(row));
                    hasKey = true;
                }

                dto.V[spec.Key] = display;
                if (hasKey)
                {
                    if (dto.K == null) dto.K = new Dictionary<string, double?>();
                    dto.K[spec.Key] = key;
                }

                if (strict && IsCellInvalid(row, spec.Key))
                {
                    if (dto.Inv == null) dto.Inv = new List<string>();
                    dto.Inv.Add(spec.Key);
                }
            }

            // gridMain_CellFormatting: three states, each one something the user
            // has to act on — сиво (български, no протокол), червено (чужд без
            // основание) and the amber „someone looked at this" on a hand-set
            // БГ cell. The browser maps them to theme tokens.
            var x = new Dictionary<string, object>();
            if (row.ProtocolUnclassified) x["u"] = true;
            else if (row.IsBulgarian) x["bg"] = true;
            if (row.OriginIsOverridden) x["ov"] = true;
            if (x.Count > 0) dto.X = x;

            return dto;
        }

        public static List<GridRowDto> Rows(Workspace ws, IEnumerable<ForeignRow> rows, List<ColumnSpec> specs)
        {
            bool strict = ForeignWorkspace.Strict(ws);
            var list = new List<GridRowDto>();
            foreach (var r in rows)
                if (r != null) list.Add(Row(ws, r, specs, strict));
            return list;
        }

        // ===== the status strip (ForeignForm.RefreshStatus) =====

        public static object Summary(Workspace ws, List<ColumnSpec> specs = null)
        {
            var data = Data;
            specs = specs ?? VisibleSpecs();
            bool strict = ForeignWorkspace.Strict(ws);

            string status, warning = "", invalidText = "";
            int invalid = 0;

            if (data == null || data.Count == 0)
            {
                status = "Няма заредени документи.";
            }
            else
            {
                status = data.Count + " документа   •   → разходи: " + data.PurchaseDocumentCount
                       + "   •   → протоколи: " + data.ProtocolCount
                       + "   •   български: " + data.BulgarianCount;

                var warnings = new List<string>();
                if (data.UnclassifiedCount > 0)
                    warnings.Add(data.UnclassifiedCount + " без основание");
                if (data.DuplicateKeyCount > 0)
                    warnings.Add(data.DuplicateKeyCount + " повтарящи се № документ");
                if (data.ProtocolDateBeforeDocumentCount > 0)
                    warnings.Add(data.ProtocolDateBeforeDocumentCount + " със сч. дата преди документа");
                if (data.ProtocolCount == 0 && data.Count > 0)
                    warnings.Add("нито един протокол");

                warning = warnings.Count == 0 ? "" : "⚠ " + string.Join("   •   ", warnings);

                invalid = strict ? CountInvalid(specs) : 0;
                invalidText = invalid == 0 ? "" : invalid + " невалидни клетки";
            }

            return new
            {
                rowCount = data?.Count ?? 0,
                purchaseCount = data?.PurchaseDocumentCount ?? 0,
                protocolCount = data?.ProtocolCount ?? 0,
                bulgarianCount = data?.BulgarianCount ?? 0,
                unclassifiedCount = data?.UnclassifiedCount ?? 0,
                invalidCount = invalid,
                status,
                warning,
                invalidText,
                missingEik = ForeignAppState.MissingEik.Count,
                undoCount = ws.Undo.Count,
                undoNext = ws.Undo.NextLabel,
            };
        }

        // ForeignForm.RefreshNumbering.
        public static object Numbering()
        {
            var client = Client;
            if (client == null || client.Protocols == null)
                return new { lastNo = "", nextNo = "" };

            var prefs = client.Protocols.Preferences ?? new ProtocolPreferences();
            string next;
            try
            {
                string n = client.Protocols.NextDocumentId(1);
                next = string.IsNullOrEmpty(n) ? "" : "Следващ №: " + n;
            }
            catch { next = ""; }

            return new { lastNo = prefs.LastDocumentId ?? "", nextNo = next };
        }

        // ===== the full state =====

        public static object State(Workspace ws)
        {
            Ensure();
            var client = Client;
            var data = Data;
            var specs = VisibleSpecs();

            // Keep the row-id map from pinning rows an import or delete dropped —
            // the parked rows of the временна таблица are live too.
            var live = new List<object>();
            if (data != null) live.AddRange(data.Items);
            live.AddRange(ForeignAppState.MissingEik.Pending);
            ws.Rows.Retain(live);

            var payments = new List<string>();
            var treatments = new List<string>();
            var markers = new List<string>();
            if (client != null && client.Purchases != null)
            {
                foreach (var d in client.Purchases.PaymentDefinitions)
                    if (d != null && !string.IsNullOrWhiteSpace(d.Name)) payments.Add(d.Name);
                foreach (var t in client.Purchases.Treatments)
                    if (t.IsVisible) treatments.Add(t.Label);
            }
            if (client != null && client.Protocols != null)
                foreach (var p in client.Protocols.MarkerPresets)
                    if (p != null && !string.IsNullOrWhiteSpace(p.Marker)) markers.Add(p.Marker);

            var mp = client?.Preferences ?? new ForeignPreferences();

            return new
            {
                clients = ForeignAppState.Clients.Select(c => new { id = c.Id, name = c.Name }).ToList(),
                activeClientId = client?.Id,
                client = client == null ? null : new
                {
                    id = client.Id,
                    name = client.Name,
                    bulstat = client.Bulstat,
                    vat = client.VatNumber,
                    folderText = CoreParser.FormatFolder(client.FolderId, Formats.BG),
                    emitPurchases = mp.EmitPurchases,
                    emitProtocols = mp.EmitProtocols,
                    archiveOnGenerate = mp.ArchiveOnGenerate,
                },
                // ForeignForm.RefreshSetters — what the „Бързи настройки" combos offer.
                setters = new
                {
                    payments,
                    treatments,
                    origins = new[] { OriginBulgarian, OriginForeign },
                    rates = ProtocolRow.VatRateCaptions,
                    credits = ProtocolRow.CreditCaptions,
                    markers,
                    purchDate = Formats.IsoDate(DateTime.Today),
                    protoDate = Formats.IsoDate(ForeignAppState.BatchAccountingDate),
                },
                numbering = Numbering(),
                template = ForeignAppState.CurrentTemplate?.Name,
                vatFromEikFallback = ForeignAppState.VatFromEikFallback,
                columns = ColumnDtos(specs),
                rows = data == null ? new List<GridRowDto>() : Rows(ws, data.Items, specs),
                hasData = data != null && data.Count > 0,
                strict = ForeignWorkspace.Strict(ws),
                summary = Summary(ws, specs),
            };
        }
    }

    // Per-workspace UI state the server must know rather than trust: the
    // „Строга проверка" checkbox decides the tints, the invalid count and
    // whether Generate may run. On by default, as on the desktop.
    public static class ForeignWorkspace
    {
        private const string StrictOffKey = "foreign.strictOff";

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
