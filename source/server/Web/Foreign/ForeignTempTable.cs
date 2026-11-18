using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Foreign
{
    public sealed class ForeignTempEditRequest
    {
        public string Op { get; set; }
        public List<ForeignCellWrite> Writes { get; set; }
    }

    public sealed class ForeignTempCheckRequest { public bool Value { get; set; } }

    // ===== Временна таблица — the ForeignMissingEikForm editor =====
    //
    // The dialog's grid-bound wrappers (MissingEikForm.MissingEikRow) live in the
    // workspace for as long as the dialog is open, exactly as the desktop kept
    // them on the form: the editable trio (Отметни / ЕИК / ДДС №) is separate
    // from the parked ForeignRow and nothing is written back until the user adds
    // the rows or closes the dialog (then as drafts).
    public static class ForeignTempTable
    {
        private const string BagKey = "foreign.tempTable";

        private sealed class Wrapper
        {
            public ForeignRow Source;
            public bool Include;
            public string Eik;
            public string Vat;

            public bool HasEik { get { return !string.IsNullOrWhiteSpace(Eik); } }
            public bool HasVat { get { return !string.IsNullOrWhiteSpace(Vat); } }
            public bool HasIdentifier { get { return HasEik || HasVat; } }

            // What the row WILL be once it lands — the question
            // PurchaseCounterpartyOrigin asks in the grid.
            public string OriginPreview
            {
                get
                {
                    if (!HasIdentifier) return "";
                    return PurchaseCounterpartyOrigin.IsBulgarian(HasVat ? Vat : Eik, Eik)
                        ? "БГ — без протокол"
                        : "чужд — с протокол";
                }
            }
        }

        private sealed class Session
        {
            public readonly List<Wrapper> Rows = new List<Wrapper>();
            public int Discarded;
        }

        private static ForeignClient Client { get { return ForeignAppState.ActiveClient; } }
        private static ForeignRowCollection Data { get { return ForeignAppState.CurrentData; } }

        // ===== columns (ForeignMissingEikForm.SetupColumns) =====

        private static readonly List<GridColumnDto> Columns = new List<GridColumnDto>
        {
            new GridColumnDto { Key = "Include", Header = "Отметни", Kind = "check", Align = "center", Width = 70 },
            new GridColumnDto { Key = "Eik", Header = "ЕИК", Kind = "text", Align = "left", Width = 140 },
            new GridColumnDto { Key = "Vat", Header = "ДДС №", Kind = "text", Align = "left", Width = 160 },
            Ro("OriginPreview", "Ще стане", 140),
            Ro("DocTypeStr", "Тип документ", 110),
            Ro("DocID", "№ документ", 130),
            Ro("DocDateText", "Дата документ", 100, "center"),
            Ro("SupplierName", "Доставчик", 220),
            Ro("Marker", "Маркер", 90),
            Ro("AmountNet", "Без ДДС", 100, "right"),
            Ro("AmountTax", "ДДС", 90, "right"),
            Ro("AmountTotal", "Общо", 100, "right"),
        };

        private static GridColumnDto Ro(string key, string header, int width, string align = "left")
        {
            return new GridColumnDto { Key = key, Header = header, Kind = "text", Align = align, Width = width, ReadOnly = true };
        }

        private static string Money(decimal? v)
        {
            return v.HasValue ? v.Value.ToString("0.00", Formats.BG) : "";
        }

        private static GridRowDto RowDto(Workspace ws, Wrapper w)
        {
            var s = w.Source;
            var dto = new GridRowDto
            {
                Id = ws.Rows.IdOf(s),
                V = new Dictionary<string, object>
                {
                    { "Include", w.Include },
                    { "Eik", w.Eik ?? "" },
                    { "Vat", w.Vat ?? "" },
                    { "OriginPreview", w.OriginPreview },
                    { "DocTypeStr", s.DocTypeStr ?? "" },
                    { "DocID", s.DocID ?? "" },
                    { "DocDateText", s.DocDate.HasValue ? s.DocDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "" },
                    { "SupplierName", s.SupplierName ?? "" },
                    { "Marker", s.Marker ?? "" },
                    { "AmountNet", Money(s.AmountNet) },
                    { "AmountTax", Money(s.AmountTax) },
                    { "AmountTotal", Money(s.AmountTotal) },
                },
                K = new Dictionary<string, double?>
                {
                    { "DocDateText", Formats.DateKey(s.DocDate) },
                    { "AmountNet", s.AmountNet.HasValue ? (double?)(double)s.AmountNet.Value : null },
                    { "AmountTax", s.AmountTax.HasValue ? (double?)(double)s.AmountTax.Value : null },
                    { "AmountTotal", s.AmountTotal.HasValue ? (double?)(double)s.AmountTotal.Value : null },
                },
                S = ((s.SupplierName ?? "") + "\u0001" + (s.DocID ?? "") + "\u0001" + (w.Eik ?? "") + "\u0001" + (w.Vat ?? "")).ToLowerInvariant(),
            };
            return dto;
        }

        private static object Reply(Workspace ws, Session session, bool closed = false, object state = null)
        {
            int total = session.Rows.Count;
            int ticked = session.Rows.Count(r => r.Include);
            int ready = session.Rows.Count(r => r.Include && r.HasIdentifier);

            return new
            {
                columns = Columns,
                rows = session.Rows.Select(r => RowDto(ws, r)).ToList(),
                count = "Редове без идентификатор: " + total
                      + "   •   отметнати: " + ticked
                      + "   •   готови за добавяне: " + ready,
                canAdd = ready > 0,
                canDelete = ticked > 0,
                closed,
                state,
            };
        }

        private static Session Require(Workspace ws)
        {
            var s = ws.Get<Session>(BagKey);
            if (s == null) throw new ApiException("Временната таблица не е отворена.", "Временна таблица");
            return s;
        }

        // ===== open (ForeignForm.OpenMissingEik + the dialog's constructor) =====

        public static object Open(Workspace ws)
        {
            var store = ForeignAppState.MissingEik;
            if (!store.HasRows)
            {
                ws.Set(BagKey, null);
                RequestNotices.Info("Временна таблица", "Няма редове без идентификатор.");
                return new { empty = true };
            }

            var session = new Session();
            foreach (var r in store.Pending)
            {
                var w = new Wrapper
                {
                    Source = r,
                    Eik = (r.SupplierEIK ?? "").Trim(),
                    Vat = (r.SupplierVAT ?? "").Trim(),
                };
                // Pre-ticked only when a previous visit left a draft.
                w.Include = w.HasIdentifier;
                session.Rows.Add(w);
            }
            ws.Set(BagKey, session);

            string callout = store.EikColumnMapped
                ? "Тези документи са без ЕИК и без ДДС № и НЕ са в таблицата. Въведете единия "
                  + "идентификатор, отметнете реда и натиснете „Добави отметнатите“. "
                  + "Останалите остават тук — нищо не се губи.\n"
                  + "⚠ Ред, спасен само с ЕИК, се разчита като БЪЛГАРСКИ и за него НЕ се издава "
                  + "протокол. Колоната „Ще стане“ показва какво ще се получи."
                : "Шаблонът за импорт няма маркирана колона „ЕИК“, затова документите без ДДС № "
                  + "останаха без идентификатор и НЕ са в таблицата. Въведете ЕИК или ДДС №, "
                  + "отметнете и добавете.\n"
                  + "⚠ Ред, спасен само с ЕИК, се разчита като БЪЛГАРСКИ и за него НЕ се издава "
                  + "протокол. Колоната „Ще стане“ показва какво ще се получи.";

            callout += "\nКато в Excel: Ctrl+C / Ctrl+V, Ctrl+D запълва надолу, Del изчиства, "
                     + "Ctrl+A избира всичко. Щракнете заглавието на колона, за да сортирате.";

            return new { empty = false, callout, table = Reply(ws, session) };
        }

        // ===== the spreadsheet gestures (gridRows_CellValueChanged, PasteBlock,
        //       FillDown, ClearSelection) =====
        //
        // The browser's grid works out which cell gets which text; the rules of
        // the three editable columns are the dialog's: an identifier typed or
        // pasted ticks its row, Delete never touches „Отметни".
        public static object Edit(Workspace ws, ForeignTempEditRequest req)
        {
            var session = Require(ws);
            string op = (req?.Op ?? "edit").ToLowerInvariant();
            bool clearing = op == "clear" || op == "cut";

            var byId = session.Rows.ToDictionary(r => ws.Rows.IdOf(r.Source));
            foreach (var w in req?.Writes ?? new List<ForeignCellWrite>())
            {
                Wrapper row;
                if (!byId.TryGetValue(w.Id, out row)) continue;
                string value = w.Value ?? "";

                switch (w.Key)
                {
                    case "Eik":
                        row.Eik = op == "edit" ? value : value.Trim();
                        if (row.HasIdentifier) row.Include = true;
                        break;
                    case "Vat":
                        row.Vat = op == "edit" ? value : value.Trim();
                        if (row.HasIdentifier) row.Include = true;
                        break;
                    case "Include":
                        if (clearing) break;   // a checkbox is not something Delete empties
                        row.Include = op == "edit" ? IsTrue(value) : ParseTick(value);
                        break;
                }
            }

            return Reply(ws, session);
        }

        private static bool IsTrue(string v)
        {
            bool b;
            return GridClipboard.TryParseBool(v, out b) && b;
        }

        // ForeignMissingEikForm.ParseTick
        private static bool ParseTick(string value)
        {
            string v = (value ?? "").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "да" || v == "x" || v == "✓";
        }

        // btnCheckAll_Click / btnUncheckAll_Click
        public static object CheckAll(Workspace ws, bool value)
        {
            var session = Require(ws);
            foreach (var r in session.Rows) r.Include = value;
            return Reply(ws, session);
        }

        // btnFillFromImport_Click — from the OTHER rows of this import, matched
        // on the supplier name; never overwrites, always reports the count.
        public static object FillFromImport(Workspace ws)
        {
            var session = Require(ws);
            var nl = Environment.NewLine;

            var known = new Dictionary<string, ForeignRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in (Data == null ? new List<ForeignRow>() : new List<ForeignRow>(Data.Items)))
            {
                string key = (r.SupplierName ?? "").Trim();
                if (key.Length == 0) continue;
                if (string.IsNullOrWhiteSpace(r.SupplierEIK) && string.IsNullOrWhiteSpace(r.SupplierVAT))
                    continue;
                if (!known.ContainsKey(key)) known[key] = r;
            }

            int filled = 0;
            foreach (var r in session.Rows)
            {
                if (r.HasIdentifier) continue;   // never overwrite what is there

                string key = (r.Source.SupplierName ?? "").Trim();
                ForeignRow src;
                if (key.Length == 0 || !known.TryGetValue(key, out src)) continue;

                if (!string.IsNullOrWhiteSpace(src.SupplierEIK)) r.Eik = src.SupplierEIK.Trim();
                if (!string.IsNullOrWhiteSpace(src.SupplierVAT)) r.Vat = src.SupplierVAT.Trim();
                if (!r.HasIdentifier) continue;

                r.Include = true;
                filled++;
            }

            if (filled == 0)
                RequestNotices.Info("Попълване от импорта",
                    "Няма какво да се попълни — никой от тези доставчици не се среща с "
                    + "идентификатор в останалите редове на импорта." + nl + nl
                    + "Въведете ЕИК или ДДС № ръчно.");
            else
                RequestNotices.Info("Попълване от импорта",
                    "Попълнени " + filled + " реда от останалите редове на импорта." + nl + nl
                    + "Прегледайте колоната „Ще стане“ и натиснете „Добави отметнатите“.");

            return Reply(ws, session);
        }

        // btnDelete_Click — the destructive one. The browser confirms first.
        // Does NOT close the dialog unless nothing is left.
        public static object Discard(Workspace ws)
        {
            var session = Require(ws);
            var store = ForeignAppState.MissingEik;

            var doomed = session.Rows.Where(r => r.Include).ToList();
            if (doomed.Count == 0) return Reply(ws, session);

            session.Discarded += store.Discard(doomed.Select(r => r.Source));

            // The rows still parked keep what was typed into them.
            var pending = new HashSet<ForeignRow>(store.Pending);
            session.Rows.RemoveAll(r => !pending.Contains(r.Source));

            if (!store.HasRows)
                return Close(ws, false);

            return Reply(ws, session);
        }

        // btnAdd_Click → ForeignForm.OpenMissingEik's tail: the ticked rows that
        // carry an identifier go back into the grid at their original position,
        // and the protocol numbers follow.
        public static object Add(Workspace ws)
        {
            var session = Require(ws);
            var store = ForeignAppState.MissingEik;

            var accepted = new List<ForeignRow>();
            foreach (var r in session.Rows)
            {
                if (!r.Include || !r.HasIdentifier) continue;

                string eik = r.HasEik ? r.Eik.Trim() : null;
                string vat = r.HasVat ? r.Vat.Trim() : null;

                // Whichever is missing takes the other. The ЕИК first: setting
                // the ДДС № is what re-derives the БГ flag.
                r.Source.SupplierEIK = eik ?? vat;
                r.Source.SupplierVAT = vat ?? eik;

                accepted.Add(r.Source);
            }

            if (accepted.Count == 0) return Reply(ws, session);

            // DialogResult.OK — drafts of the rows NOT added are not written
            // back (OnFormClosing only writes them on a cancel).
            int added = store.Accept(accepted).Count;
            if (added > 0)
            {
                if (Data != null) Data.Renumber(Client);
                ForeignAppState.RefreshProjections();
            }

            return Finish(ws, session, added);
        }

        // btnClose_Click / the window's X — typed-but-unadded identifiers are
        // written back as drafts, so reopening picks up where the user stopped.
        public static object Close(Workspace ws, bool writeDrafts = true)
        {
            var session = ws.Get<Session>(BagKey);
            if (session == null) return new { closed = true, state = ForeignGrid.State(ws) };

            if (writeDrafts)
            {
                foreach (var r in session.Rows)
                {
                    if (r.HasEik) r.Source.SupplierEIK = r.Eik.Trim();
                    if (r.HasVat) r.Source.SupplierVAT = r.Vat.Trim();
                }
            }

            return Finish(ws, session, 0);
        }

        private static object Finish(Workspace ws, Session session, int added)
        {
            ws.Set(BagKey, null);
            var store = ForeignAppState.MissingEik;
            int discarded = session.Discarded;

            if (added > 0 || discarded > 0)
            {
                var nl = Environment.NewLine;
                var sb = new StringBuilder();
                if (added > 0) sb.Append("Добавени " + added + " документа в таблицата.").Append(nl);
                if (discarded > 0) sb.Append("Изтрити " + discarded + " реда.").Append(nl);

                if (store.HasRows)
                {
                    sb.Append(nl);
                    sb.Append("Остават " + store.Count + " реда без идентификатор — "
                            + "бутонът „Редове без ЕИК“ ги отваря отново.").Append(nl);
                }

                RequestNotices.Info("Временна таблица", sb.ToString().TrimEnd());
            }

            return new { closed = true, state = ForeignGrid.State(ws) };
        }
    }
}
