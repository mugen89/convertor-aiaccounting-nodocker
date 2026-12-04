using System;
using System.Collections.Generic;
using System.Globalization;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    public sealed class ReviewWrite
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
    }

    public sealed class ReviewCellsRequest
    {
        public AiProtocolSettingsDto Settings { get; set; }
        public string Op { get; set; }
        public List<ReviewWrite> Writes { get; set; }
    }

    public sealed class ReviewRowsRequest
    {
        public AiProtocolSettingsDto Settings { get; set; }
        public List<int> RowIds { get; set; }
        public string Value { get; set; }
        public bool Included { get; set; }
    }

    // The review / fix editor (desktop AiProtocolReviewForm). One протокол is
    // one row; every field that reaches the file is editable in place and each
    // edit re-validates the whole batch. Cell colours as on the desktop:
    //   red   (inv)        — the cell behind an ISSUE (blocks Конвертирай)
    //   amber (tint warn)  — the cell behind a warning
    //   grey text          — an excluded row („Вкл." unticked)
    // The „→" columns are read-only: what the file will carry.
    internal static class AiProtocolsReview
    {
        public const string Caption = "Счетоводство Плюс — Протоколи: преглед и поправка";

        private const string ColInc = "_inc";
        private const string ColStatus = "_status";
        private const string ColRow = "_row";
        private const string ResPrefix = "→";

        public static AiProtocolBatch RequireBatch(Workspace ws)
        {
            var w = AiProtocolWork.Of(ws);
            if (w.Batch == null) throw new ApiException("Първо заредете и проверете файл.", AiProtocolsLauncher.Caption);
            return w.Batch;
        }

        // ===== the whole view (columns + rows + info) =====

        public static object View(Workspace ws, AiProtocolSettings s)
        {
            var batch = RequireBatch(ws);
            var w = AiProtocolWork.Of(ws);
            return new
            {
                columns = Columns(batch.Layout),
                rows = Rows(ws, batch, s),
                info = Info(batch, w),
            };
        }

        // RefreshAll — after an edit the whole batch was re-validated, so every
        // row (a duplicate № touches two) and the info line are sent again.
        private static object Refreshed(Workspace ws, AiProtocolBatch batch, AiProtocolSettings s)
        {
            return new { rows = Rows(ws, batch, s), info = Info(batch, AiProtocolWork.Of(ws)) };
        }

        // UpdateInfo
        private static object Info(AiProtocolBatch batch, AiProtocolWork w)
        {
            int issues = batch.IssueRowCount;
            int warns = batch.WarningRowCount;
            int excluded = batch.Rows.Count - batch.IncludedCount;
            string name = w?.File?.FileName ?? System.IO.Path.GetFileName(batch.SourcePath ?? "");
            return new
            {
                text = "Файл: " + name + "    Протоколи: " + batch.Rows.Count
                     + "    ⛔ с проблеми: " + issues + "    ⚠ с предупреждения: " + warns
                     + (excluded > 0 ? "    изключени: " + excluded : ""),
                bad = issues > 0,
            };
        }

        // ===== columns (BuildColumns) =====

        private static GridColumnDto Col(string key, string header, int width, bool readOnly = false,
                                         string kind = "text", string align = "left")
        {
            return new GridColumnDto
            {
                Key = key, Header = header, Width = Fit(header, width), ReadOnly = readOnly,
                Kind = kind, Align = align,
            };
        }

        // The desktop widths were set for a WinForms grid whose header row grew
        // to fit; the browser grid shows at most two header lines beside a
        // filter button, so a column is never narrower than half its caption.
        private static int Fit(string header, int desktopWidth)
        {
            string h = header ?? "";
            int longestWord = 0;
            foreach (var w in h.Split(' ')) longestWord = Math.Max(longestWord, w.Length);
            int twoLines = (int)Math.Ceiling((Math.Ceiling(h.Length / 2.0) + 2) * 6.6 + 36);
            int oneWord = (int)Math.Ceiling(longestWord * 7.2 + 36);
            int want = Math.Max((int)Math.Round(desktopWidth * 1.12), Math.Max(twoLines, oneWord));
            return Math.Min(want, 230);
        }

        private static List<GridColumnDto> Columns(AiProtocolLayout L)
        {
            var cols = new List<GridColumnDto>
            {
                // „Вкл." toggles on click (CellContentClick); not editable otherwise.
                Col(ColInc, "Вкл.", 38, false, "check", "center"),
                Col(ColStatus, "Статус", 60, true, "text", "center"),
                Col(ColRow, "Ред", 40, true, "text", "right"),
                Col(AiProtocolField.ProtocolNo, AiProtocolLayout.Tag(L.ColProtocolNo) + "№ протокол", 95),
                Col(AiProtocolField.ProtocolDate, AiProtocolLayout.Tag(L.ColProtocolDate) + "Дата протокол", 82),
                Col(AiProtocolField.InvoiceNo, AiProtocolLayout.Tag(L.ColInvoiceNo) + "№ фактура", 130),
                Col(AiProtocolField.InvoiceDate, AiProtocolLayout.Tag(L.ColInvoiceDate) + "Дата фактура", 82),
                Col(AiProtocolField.Name, AiProtocolLayout.Tag(L.ColName) + "Контрагент", 160),
                Col(AiProtocolField.Vat, AiProtocolLayout.Tag(L.ColVat) + "ДДС №", 150),
                Col(AiProtocolField.Eik, (L.ColEik >= 0 ? AiProtocolLayout.Tag(L.ColEik) : "") + "ЕИК", 100),
                Col(AiProtocolField.DocCode, AiProtocolLayout.Tag(L.ColDocCode) + "Код док.", 50),
            };
            if (L.ColAccDate >= 0)
                cols.Add(Col(AiProtocolField.AccDate, AiProtocolLayout.Tag(L.ColAccDate) + "Сч. дата (файл)", 82));
            if (L.ColNoDiary >= 0)
                cols.Add(Col(AiProtocolField.NoDiary, AiProtocolLayout.Tag(L.ColNoDiary) + "Без ДДС дн.", 60));

            cols.Add(Col(AiProtocolField.PokCells, AiProtocolLayout.Tag(L.ColPokCells) + "Клетки покупки", 64));
            for (int i = 0; i < L.PokAmounts.Count; i++)
                cols.Add(Amount(AiProtocolField.Pok(i), L.PokAmounts[i]));

            cols.Add(Col(AiProtocolField.ProdCells, AiProtocolLayout.Tag(L.ColProdCells) + "Клетки продажби", 64));
            for (int i = 0; i < L.ProdAmounts.Count; i++)
                cols.Add(Amount(AiProtocolField.Prod(i), L.ProdAmounts[i]));

            cols.Add(Col(ResPrefix + "No", "→ № протокол", 90, true));
            cols.Add(Col(ResPrefix + "PokCells", "→ Покупки клетки", 64, true));
            cols.Add(Col(ResPrefix + "PokBase", "→ Покупки ДО", 76, true, "text", "right"));
            cols.Add(Col(ResPrefix + "PokTax", "→ Покупки ДДС", 76, true, "text", "right"));
            cols.Add(Col(ResPrefix + "ProdCells", "→ Продажби клетки", 64, true));
            cols.Add(Col(ResPrefix + "ProdBase", "→ Продажби ДО", 76, true, "text", "right"));
            cols.Add(Col(ResPrefix + "ProdTax", "→ Продажби ДДС", 76, true, "text", "right"));
            cols.Add(Col(ResPrefix + "AccDate", "→ Сч. дата", 82, true, "text", "center"));
            cols.Add(Col(ResPrefix + "OpCode", "→ Код оп.", 60, true));
            cols.Add(Col(ResPrefix + "NameSales", "→ Име дн. продажби", 140, true));
            cols.Add(Col(ResPrefix + "NamePurch", "→ Име дн. покупки", 140, true));
            return cols;
        }

        // AmountHeader — „[M] Клетка 10 …", cut at 26 characters.
        private static GridColumnDto Amount(string key, AiProtocolAmountColumn c)
        {
            string h = c.Header ?? "";
            if (h.Length > 26) h = h.Substring(0, 26) + "…";
            var col = Col(key, "[" + c.Letter + "] " + h, 76, false, "text", "right");
            col.Width = 118;   // the full caption is in the tooltip
            col.ToolTip = "[" + c.Letter + "] " + (c.Header ?? "");
            return col;
        }

        // ===== rows (WriteRow / CellValue / grid_CellFormatting / ShowIssues) =====

        private static List<GridRowDto> Rows(Workspace ws, AiProtocolBatch batch, AiProtocolSettings s)
        {
            var keys = new List<string> { ColInc, ColStatus, ColRow };
            var L = batch.Layout;
            keys.AddRange(new[]
            {
                AiProtocolField.ProtocolNo, AiProtocolField.ProtocolDate, AiProtocolField.InvoiceNo,
                AiProtocolField.InvoiceDate, AiProtocolField.Name, AiProtocolField.Vat, AiProtocolField.Eik,
                AiProtocolField.DocCode,
            });
            if (L.ColAccDate >= 0) keys.Add(AiProtocolField.AccDate);
            if (L.ColNoDiary >= 0) keys.Add(AiProtocolField.NoDiary);
            keys.Add(AiProtocolField.PokCells);
            for (int i = 0; i < L.PokAmounts.Count; i++) keys.Add(AiProtocolField.Pok(i));
            keys.Add(AiProtocolField.ProdCells);
            for (int i = 0; i < L.ProdAmounts.Count; i++) keys.Add(AiProtocolField.Prod(i));
            foreach (var k in new[] { "No", "PokCells", "PokBase", "PokTax", "ProdCells", "ProdBase", "ProdTax", "AccDate", "OpCode", "NameSales", "NamePurch" })
                keys.Add(ResPrefix + k);

            var live = new List<object>();
            var list = new List<GridRowDto>();
            foreach (var r in batch.Rows)
            {
                live.Add(r);
                var dto = new GridRowDto
                {
                    Id = ws.Rows.IdOf(r),
                    V = new Dictionary<string, object>(),
                    K = new Dictionary<string, double?> { { ColRow, r.SourceRow } },
                    Inv = new List<string>(),
                    CellTint = new Dictionary<string, string>(),
                };
                foreach (var key in keys)
                {
                    dto.V[key] = CellValue(r, key);
                    string tint = Tint(r, key);
                    if (tint == "issue") dto.Inv.Add(key);
                    else if (tint != null) dto.CellTint[key] = tint;
                }
                if (dto.Inv.Count == 0) dto.Inv = null;
                dto.X = new Dictionary<string, object>
                {
                    { "excluded", !r.Included },
                    // FillRows' „само проблемни": an INCLUDED row with no issue and
                    // no warning is the one that hides; excluded rows stay.
                    { "clean", r.Included && !r.HasIssues && !r.HasWarnings },
                    { "details", Details(r, s) },
                };
                // Web, 2026-12-03: a number whose Greek letters were put in Latin
                // — blue unless the cell shows a problem (excluded rows: no colours).
                if (r.Included)
                {
                    AiGrid.MarkGreek(dto, AiProtocolField.ProtocolNo, r.ProtocolNoGreek);
                    AiGrid.MarkGreek(dto, AiProtocolField.InvoiceNo, r.InvoiceNoGreek);
                }
                list.Add(dto);
            }
            ws.Rows.Retain(live);
            return list;
        }

        private static object CellValue(AiProtocolRow r, string key)
        {
            switch (key)
            {
                case ColInc: return r.Included;
                case ColStatus:
                    if (!r.Included) return "изкл.";
                    if (r.Issues.Count > 0) return "⛔ " + r.Issues.Count;
                    if (r.Warnings.Count > 0) return "⚠ " + r.Warnings.Count;
                    return "OK";
                case ColRow: return r.SourceRow.ToString(CultureInfo.InvariantCulture);
                case ResPrefix + "No": return r.Included ? r.OutputNo ?? "" : "";
                case ResPrefix + "PokCells": return r.Included ? r.Pok.CellsText : "";
                case ResPrefix + "PokBase": return r.Included && r.Pok.Present ? Money(r.Pok.Base) : "";
                case ResPrefix + "PokTax": return r.Included && r.Pok.Present ? Money(r.Pok.Tax) : "";
                case ResPrefix + "ProdCells": return r.Included ? r.Prod.CellsText : "";
                case ResPrefix + "ProdBase": return r.Included && r.Prod.Present ? Money(r.Prod.Base) : "";
                case ResPrefix + "ProdTax": return r.Included && r.Prod.Present ? Money(r.Prod.Tax) : "";
                case ResPrefix + "OpCode": return r.Included ? r.OperationCode ?? "" : "";
                case ResPrefix + "NameSales": return r.Included ? r.NameSales ?? "" : "";
                case ResPrefix + "NamePurch": return r.Included && r.Pok.Present ? r.NamePurchases ?? "" : "";
                case ResPrefix + "AccDate":
                    return r.Included && r.AccountingDate.HasValue
                        ? r.AccountingDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";
                default: return GetRaw(r, key) ?? "";
            }
        }

        private static string Money(decimal? v) => v.HasValue ? AiProtocolValidator.Fmt(v.Value) : "";

        // grid_CellFormatting: "issue" / "warn" / "ok" / null.
        private static string Tint(AiProtocolRow r, string key)
        {
            if (!r.Included) return null;
            if (key == ColStatus)
                return r.Issues.Count > 0 ? "issue" : r.Warnings.Count > 0 ? "warn" : "ok";
            if (r.BadFields.Contains(key)) return "issue";
            if (r.WarnFields.Contains(key)) return "warn";
            if (key == ResPrefix + "PokBase" && r.Pok9Grossed) return "warn";
            if ((key.StartsWith(ResPrefix + "Op", StringComparison.Ordinal) || key.StartsWith(ResPrefix + "Name", StringComparison.Ordinal))
                && r.BadFields.Contains(AiProtocolField.Operation)) return "issue";
            return null;
        }

        // ShowIssues — the text box under the grid, for the current row.
        private static List<string> Details(AiProtocolRow r, AiProtocolSettings s)
        {
            var lines = new List<string>
            {
                "Ред " + r.SourceRow + "  —  протокол " + (AiAccParse.Norm(r.ProtocolNo) ?? "?")
                + "  —  " + (AiAccParse.Norm(r.Name) ?? "?")
                + "  —  коментар: „" + AiProtocolOutput.BuildComment(r, s) + "“",
            };
            if (!r.Included) lines.Add("Редът е изключен — няма да бъде записан.");
            foreach (var t in r.Issues) lines.Add("⛔ " + t);
            foreach (var t in r.Warnings) lines.Add("⚠ " + t);
            if (r.Included && r.Issues.Count == 0 && r.Warnings.Count == 0) lines.Add("✔ Няма открити проблеми.");
            if (r.Pok9Grossed) lines.Add("ℹ к.9 = основа + ДДС (правило за без право на ДК).");
            if (r.ProtocolNoGreek != null)
                lines.Add("ℹ № на протокола: гръцките букви са заменени с латински — "
                    + AiAccParse.Norm(r.ProtocolNoGreek) + " → " + AiAccParse.Norm(r.ProtocolNo) + ".");
            if (r.InvoiceNoGreek != null)
                lines.Add("ℹ № на фактурата: гръцките букви са заменени с латински — "
                    + AiAccParse.Norm(r.InvoiceNoGreek) + " → " + AiAccParse.Norm(r.InvoiceNo) + ".");
            return lines;
        }

        private static string GetRaw(AiProtocolRow r, string key)
        {
            switch (key)
            {
                case AiProtocolField.ProtocolNo: return r.ProtocolNo;
                case AiProtocolField.ProtocolDate: return r.RawProtocolDate;
                case AiProtocolField.InvoiceNo: return r.InvoiceNo;
                case AiProtocolField.InvoiceDate: return r.RawInvoiceDate;
                case AiProtocolField.Name: return r.Name;
                case AiProtocolField.Vat: return r.Vat;
                case AiProtocolField.Eik: return r.Eik;
                case AiProtocolField.DocCode: return r.DocCode;
                case AiProtocolField.AccDate: return r.RawAccDate;
                case AiProtocolField.NoDiary: return r.NoDiary;
                case AiProtocolField.PokCells: return r.PokCells;
                case AiProtocolField.ProdCells: return r.ProdCells;
            }
            int i;
            if (TryIndex(key, "Pok:", out i) && i < r.PokRaw.Length) return r.PokRaw[i];
            if (TryIndex(key, "Prod:", out i) && i < r.ProdRaw.Length) return r.ProdRaw[i];
            return null;
        }

        // SetRaw — false for a read-only / unknown key.
        private static bool SetRaw(AiProtocolRow r, string key, string v)
        {
            v = v == null ? null : v.Replace("|", "").Trim();
            switch (key)
            {
                case AiProtocolField.ProtocolNo: SetNumber(ref r.ProtocolNo, ref r.ProtocolNoGreek, v); return true;
                case AiProtocolField.ProtocolDate: r.RawProtocolDate = v; return true;
                case AiProtocolField.InvoiceNo: SetNumber(ref r.InvoiceNo, ref r.InvoiceNoGreek, v); return true;
                case AiProtocolField.InvoiceDate: r.RawInvoiceDate = v; return true;
                case AiProtocolField.Name: r.Name = v; return true;
                case AiProtocolField.Vat: r.Vat = v; return true;
                case AiProtocolField.Eik: r.Eik = v; return true;
                case AiProtocolField.DocCode: r.DocCode = v; return true;
                case AiProtocolField.AccDate: r.RawAccDate = v; return true;
                case AiProtocolField.NoDiary: r.NoDiary = v; return true;
                case AiProtocolField.PokCells: r.PokCells = v; return true;
                case AiProtocolField.ProdCells: r.ProdCells = v; return true;
            }
            int i;
            if (TryIndex(key, "Pok:", out i) && i < r.PokRaw.Length) { r.PokRaw[i] = v; return true; }
            if (TryIndex(key, "Prod:", out i) && i < r.ProdRaw.Length) { r.ProdRaw[i] = v; return true; }
            return false;
        }

        // A number typed or pasted in the review: Greek letters in Latin, the
        // value as given kept for the tint (web, 2026-12-03). The same number
        // written again keeps how it came.
        private static void SetNumber(ref string number, ref string greek, string v)
        {
            string original;
            string latin = GreekLetters.ToLatin(v, out original);
            if (original == null && string.Equals(latin, number, StringComparison.Ordinal)) return;
            number = latin;
            greek = original;
        }

        private static bool TryIndex(string key, string prefix, out int i)
        {
            i = -1;
            return key != null && key.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(key.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out i);
        }

        // ===== edits =====

        // grid_CellEndEdit / grid_CellContentClick / Paste / Delete. A typed or
        // pasted value goes through SetRaw (pipes dropped, trimmed); Delete and
        // cut clear to null as the desktop's Delete did. „Вкл." only toggles on
        // a click — paste and Delete skip it (IsEditable excluded it).
        public static object ApplyCells(Workspace ws, AiProtocolSettings s, string op, List<ReviewWrite> writes)
        {
            var batch = RequireBatch(ws);
            bool clear = op == "clear" || op == "cut";
            bool changed = false;
            foreach (var wr in writes ?? new List<ReviewWrite>())
            {
                var r = ws.Rows.Find<AiProtocolRow>(wr.Id);
                if (r == null || wr.Key == null) continue;
                if (wr.Key == ColInc)
                {
                    if (op != "edit") continue;
                    bool inc = string.Equals(wr.Value, "True", StringComparison.OrdinalIgnoreCase);
                    if (r.Included != inc) { r.Included = inc; changed = true; }
                    continue;
                }
                if (SetRaw(r, wr.Key, clear ? null : wr.Value)) changed = true;
            }
            if (changed) AiProtocolValidator.Validate(batch, s);
            return Refreshed(ws, batch, s);
        }

        // btnSetEik_Click
        public static object SetEik(Workspace ws, AiProtocolSettings s, List<int> rowIds, string value)
        {
            var batch = RequireBatch(ws);
            var rows = ws.Rows.FindMany<AiProtocolRow>(rowIds);
            if (rows.Count == 0)
            {
                RequestNotices.Info("ЕИК", "Изберете поне един ред.");
                return Refreshed(ws, batch, s);
            }
            string v = (value ?? "").Replace("|", "").Trim();
            if (v.Length == 0)
            {
                RequestNotices.Info("ЕИК", "Въведете ЕИК / ДДС №.");
                return Refreshed(ws, batch, s);
            }
            foreach (var r in rows) r.Eik = v;
            AiProtocolValidator.Validate(batch, s);
            return Refreshed(ws, batch, s);
        }

        // btnFillEik_Click — a missing identifier from another row of the SAME
        // import with the same контрагент; never overwrites.
        public static object FillEik(Workspace ws, AiProtocolSettings s)
        {
            var batch = RequireBatch(ws);
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in batch.Rows)
            {
                string name = AiAccParse.Norm(r.Name);
                string id = r.Identifier;
                if (name != null && id != null && !known.ContainsKey(name)) known[name] = id;
            }

            int filled = 0, left = 0;
            foreach (var r in batch.Rows)
            {
                if (r.Identifier != null) continue;
                string name = AiAccParse.Norm(r.Name);
                string id;
                if (name != null && known.TryGetValue(name, out id)) { r.Eik = id; filled++; }
                else left++;
            }

            AiProtocolValidator.Validate(batch, s);
            RequestNotices.Info("Попълни ЕИК", "Попълнени: " + filled
                + (left > 0 ? "\nОстават без ЕИК: " + left + " — въведете ги ръчно." : ""));
            return Refreshed(ws, batch, s);
        }

        // SetIncluded — Изключи / Включи избраните.
        public static object SetIncluded(Workspace ws, AiProtocolSettings s, List<int> rowIds, bool included)
        {
            var batch = RequireBatch(ws);
            var rows = ws.Rows.FindMany<AiProtocolRow>(rowIds);
            if (rows.Count == 0) return Refreshed(ws, batch, s);
            foreach (var r in rows) r.Included = included;
            AiProtocolValidator.Validate(batch, s);
            return Refreshed(ws, batch, s);
        }
    }
}
