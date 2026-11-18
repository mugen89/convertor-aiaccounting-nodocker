using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Protocols
{
    // ===== request shapes =====

    public sealed class ProtocolCellWrite
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
    }

    public sealed class ProtocolCellEditRequest
    {
        // edit = a value typed into one cell; paste / fill / clear / cut = the
        // bulk gestures, which report a tally.
        public string Op { get; set; }
        public string Label { get; set; }
        public List<ProtocolCellWrite> Writes { get; set; }
    }

    public sealed class ProtocolTarget
    {
        // selected = rows touched by the cell selection („Само избраните“
        // ticked); all = every row; shown = the rows a filter / search leaves
        // visible when „Само избраните“ is unticked.
        public string Scope { get; set; }
        public List<int> RowIds { get; set; }
    }

    public sealed class ProtocolSetRequest
    {
        public ProtocolTarget Target { get; set; }
        public string Text { get; set; }
        public bool Confirm { get; set; }
    }

    public sealed class ProtocolUiRequest
    {
        public string AccountingDate { get; set; }
        public string ProtocolDate { get; set; }
        public bool? AccountingFromDoc { get; set; }
    }

    public sealed class ProtocolDateModeRequest
    {
        public bool ProtocolFromDoc { get; set; }
    }

    public sealed class ProtocolTextRequest { public string Text { get; set; } }
    public sealed class ProtocolFlagRequest { public bool Value { get; set; } }
    public sealed class ProtocolIdsRequest { public List<int> RowIds { get; set; } }

    public sealed class ProtocolGenerateRequest
    {
        public string FileName { get; set; }
        public bool ConfirmBulgarian { get; set; }
        public bool ConfirmAccounting { get; set; }
    }

    // ===== the grid's write rules =====

    // ProtocolForm committed a typed cell through DataGridView's own binding;
    // the web build routes every write — typed or pasted — through
    // GridClipboard with ProtocolCellWriter, the desktop's write rules for
    // this grid. A few columns that ProtocolCellWriter leaves to DataGridView
    // (because a click or a dropdown commits them on the desktop) are handled
    // here first, with the same validation the desktop control applied:
    //
    //   AmountGross        — the only editable amount; a decimal in either
    //                        separator, never blank (a blank total would emit
    //                        a protocol with no amounts).
    //   IsBulgarianVat /   — the two detected flags, as checkboxes.
    //   IsEuVat
    //   CreditRightDisplay — the credit combo: one of the three captions (or
    //                        what ProtocolCellWriter accepts for CreditRight);
    //                        anything else is refused, never coerced.
    //   VatRateDisplay     — the ставка combo: a rate ≥ 0 („20%“, „9“, „0,0“),
    //                        exactly what ProtocolRow.VatRateDisplay parses.
    public sealed class ProtocolWebCellWriter : GridClipboard.IGridCellWriter
    {
        private readonly ProtocolCellWriter _inner = new ProtocolCellWriter();

        public bool TryWrite(object rowObj, string prop, string value, GridClipboard.EditResult result)
        {
            var row = rowObj as ProtocolRow;
            if (row == null) return false;

            switch (prop)
            {
                case "AmountGross":
                {
                    decimal amount;
                    if (!TryParseAmount(value, out amount)) { result.SkippedInvalid++; return true; }
                    row.AmountGross = amount;   // the setter re-splits ДО and данък
                    result.Written++;
                    return true;
                }

                case "IsBulgarianVat":
                case "IsEuVat":
                {
                    bool b;
                    if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
                    if (prop == "IsBulgarianVat") row.IsBulgarianVat = b;
                    else row.IsEuVat = b;
                    result.Written++;
                    return true;
                }

                case "CreditRightDisplay":
                    return _inner.TryWrite(row, "CreditRight", value, result);

                case "VatRateDisplay":
                {
                    if (!IsRate(value)) { result.SkippedInvalid++; return true; }
                    row.VatRateDisplay = value;   // ApplyVatRate re-splits the stored total
                    result.Written++;
                    return true;
                }
            }

            return _inner.TryWrite(row, prop, value, result);
        }

        // Same acceptance as ProtocolRow.TryParseRate.
        private static bool IsRate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().TrimEnd('%').Trim().Replace(',', '.');
            decimal rate;
            return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out rate) && rate >= 0m;
        }

        // A number in either decimal convention, optionally signed or in
        // parentheses; CoreParser does the reading once the text is known to
        // be a number (its own fallback for garbage is 0, a real amount here).
        internal static bool TryParseAmount(string raw, out decimal value)
        {
            value = 0m;
            string s = (raw ?? "").Trim();
            if (s.Length == 0) return false;

            bool digit = false;
            foreach (char ch in s)
            {
                if (char.IsDigit(ch)) { digit = true; continue; }
                if (ch == '.' || ch == ',' || ch == ' ' || ch == ' ' || ch == '\'' ||
                    ch == '-' || ch == '+' || ch == '(' || ch == ')' || ch == '−') continue;
                return false;
            }
            if (!digit) return false;

            value = CoreParser.SecureDecimal(s);
            return true;
        }
    }

    public static class ProtocolsEdit
    {
        // GridExcelBehavior.Policy as ProtocolForm wired it: ProtocolCellWriter
        // and nothing else — this grid has no padlocks.
        private static GridClipboard.EditPolicy Policy()
        {
            return new GridClipboard.EditPolicy { Writer = new ProtocolWebCellWriter() };
        }

        private static HashSet<ProtocolRow> LiveRows()
        {
            var data = ProtocolAppState.CurrentData;
            return new HashSet<ProtocolRow>(data != null ? data.Items : new List<ProtocolRow>(),
                                             ReferenceEqualityComparer.Instance);
        }

        // ===== in-grid editing =====

        public static object ApplyCells(Workspace ws, ProtocolCellEditRequest req)
        {
            if (req?.Writes == null || req.Writes.Count == 0)
                return ProtocolsGrid.RowsReply(ws, Enumerable.Empty<ProtocolRow>());

            string op = (req.Op ?? "edit").ToLowerInvariant();
            bool bulk = op != "edit";
            string what = string.IsNullOrWhiteSpace(req.Label) ? "промяна" : req.Label.Trim();

            var visible = new HashSet<string>(ProtocolsGrid.VisibleSpecs().Select(s => s.Key), StringComparer.Ordinal);
            var live = LiveRows();
            var policy = Policy();
            var result = new GridClipboard.EditResult();
            var touched = new List<ProtocolRow>();
            var markerChanged = new List<ProtocolRow>();

            foreach (var w in req.Writes)
            {
                var row = ws.Rows.Find<ProtocolRow>(w.Id);
                if (row == null || !live.Contains(row)) continue;
                if (string.IsNullOrEmpty(w.Key) || !visible.Contains(w.Key)) { result.SkippedLocked++; continue; }

                string oldMarker = row.Marker;
                int before = result.Written;
                GridClipboard.ApplyCell(row, w.Key, w.Value ?? string.Empty,
                                        ProtocolsGrid.ColumnReadOnly(w.Key), result, policy);
                if (w.Key == "Marker" && result.Written > before &&
                    !string.Equals(oldMarker ?? "", row.Marker ?? "", StringComparison.Ordinal))
                    markerChanged.Add(row);
                touched.Add(row);
            }

            // gridMain_CellValueChanged: a Маркер typed into the grid attaches
            // the whole rule-set on the spot, through the same path the import
            // uses. (The desktop did this for a typed cell only; a pasted
            // column of markers attaching nothing would be the same trap the
            // desktop comment warns about, so it applies to every write.)
            foreach (var r in markerChanged.Distinct())
                r.ApplyClassification(ProtocolAppState.ActiveClient);

            if (!bulk)
            {
                if (result.Written > 0)
                {
                    var header = ProtocolGridColumnCatalog.Find(req.Writes[0].Key)?.HeaderText ?? req.Writes[0].Key;
                    ws.Undo.Push("промяна в „" + header + "“", result.Undo);
                    return ProtocolsGrid.RowsReply(ws, touched);
                }
                string reason = result.SkippedInvalid > 0 ? "Невалидна стойност — промяната е отхвърлена."
                              : result.SkippedLocked > 0 ? "Колоната е само за четене."
                              : null;
                return ProtocolsGrid.RowsReply(ws, touched, reason, reason != null);
            }

            if (!result.AnythingHappened && result.SkippedLocked == 0 &&
                result.SkippedToggle == 0 && result.SkippedInvalid == 0)
                return ProtocolsGrid.RowsReply(ws, touched);

            ws.Undo.Push(what, result.Undo);

            bool warn = result.SkippedLocked > 0 || result.SkippedToggle > 0 || result.SkippedInvalid > 0;
            return ProtocolsGrid.RowsReply(ws, touched, result.Describe(), warn);
        }

        // GridExcelBehavior.Undo — a replay of the old values through the same
        // write path. A replayed Маркер re-attaches its rule-set, as typing it
        // back would.
        public static object Undo(Workspace ws)
        {
            var step = ws.Undo.Pop();
            if (step == null)
                return ProtocolsGrid.RowsReply(ws, Enumerable.Empty<ProtocolRow>(), "Няма какво да се върне.", true);

            var markers = new Dictionary<ProtocolRow, string>(ReferenceEqualityComparer.Instance);
            foreach (var e in step.Entries)
            {
                var r = e.Row as ProtocolRow;
                if (r != null && e.Property == "Marker" && !markers.ContainsKey(r)) markers[r] = r.Marker;
            }

            var result = GridClipboard.ApplyUndo(step.Entries, Policy());

            foreach (var kv in markers)
                if (!string.Equals(kv.Value ?? "", kv.Key.Marker ?? "", StringComparison.Ordinal))
                    kv.Key.ApplyClassification(ProtocolAppState.ActiveClient);

            var rows = step.Entries.Select(e => e.Row as ProtocolRow).Where(r => r != null).ToList();
            string left = ws.Undo.IsEmpty ? "няма още стъпки назад" : "остават " + ws.Undo.Count;
            return ProtocolsGrid.RowsReply(ws, rows,
                "Върнато: " + step.What + " — " + result.Describe() + "  (" + left + ")",
                result.SkippedInvalid > 0 || result.SkippedLocked > 0);
        }

        // ===== scope (ProtocolForm.GetTargetRows) =====
        //
        // „Само избраните“ ticked → the selected rows, and an empty selection
        // says so out loud instead of returning nothing in silence. Unticked →
        // every row; with a filter or search active, every row SHOWN (the
        // filtered-scope rule the desktop sales grid adopted — a setter must
        // not rewrite rows the user has filtered out of sight).
        private static List<ProtocolRow> Targets(Workspace ws, ProtocolTarget target)
        {
            var data = ProtocolAppState.CurrentData;
            if (data == null) return new List<ProtocolRow>();

            string scope = target?.Scope ?? "selected";
            if (scope == "all") return new List<ProtocolRow>(data.Items);

            var live = LiveRows();
            var rows = ws.Rows.FindMany<ProtocolRow>(target?.RowIds).Where(live.Contains).ToList();
            if (scope == "shown") return rows;

            if (rows.Count == 0 && data.Count > 0)
                RequestNotices.Info("Масови настройки",
                    "Няма избрани редове." + Environment.NewLine + Environment.NewLine +
                    "Изберете редове в таблицата, или махнете отметката „Само избраните“, за да се приложи върху всички редове.");
            return rows;
        }

        // ===== масови настройки =====

        // btnSetCredit_Click.
        public static object SetCredit(Workspace ws, ProtocolSetRequest req)
        {
            string creditRightDisplay = req?.Text;
            if (!ProtocolRow.CreditCaptions.Contains(creditRightDisplay))
                throw new ApiException("Изберете право на данъчен кредит.", "Масови настройки");

            var targetRows = Targets(ws, req.Target);
            foreach (var item in targetRows)
                item.CreditRightDisplay = creditRightDisplay;
            return ProtocolsGrid.RowsReply(ws, targetRows);
        }

        // btnSetMarker_Click. The empty-marker Yes/No is a round trip
        // (needsConfirm → confirm: true). The two messages no longer promise a
        // „основание по подразбиране“ — there is none since 2026-09-04; an
        // unmatched row stays unclassified.
        public static object SetMarker(Workspace ws, ProtocolSetRequest req)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient == null) return ProtocolsGrid.RowsReply(ws, Enumerable.Empty<ProtocolRow>());

            var targetRows = Targets(ws, req?.Target);
            if (targetRows.Count == 0) return ProtocolsGrid.RowsReply(ws, targetRows);

            string text = (req.Text ?? "").Trim();
            if (text.Length == 0 && !req.Confirm)
            {
                return new
                {
                    needsConfirm = true,
                    title = "Задай маркер",
                    message = "Празен маркер ще ИЗЧИСТИ маркера на " + targetRows.Count +
                              " реда и те ще останат без основание." + Environment.NewLine + Environment.NewLine +
                              "Да се продължи ли?",
                };
            }

            int num = 0;
            foreach (var item in targetRows)
            {
                item.Marker = text;
                item.ApplyClassification(activeClient);
                if (text.Length > 0 && activeClient.FindMarkerPreset(text) != null)
                    num++;
            }

            if (text.Length > 0 && num == 0)
                RequestNotices.Warning("Задай маркер",
                    "Маркер „" + text + "“ не съвпада с нито едно основание." + Environment.NewLine + Environment.NewLine +
                    "Редовете са с маркера, но остават без основание и генерирането ще бъде отказано. " +
                    "Добавете го в „Настройки“ → „Основания и маркери“.");

            return ProtocolsGrid.RowsReply(ws, targetRows);
        }

        // btnSetVatRate_Click.
        public static object SetVatRate(Workspace ws, ProtocolSetRequest req)
        {
            string vatRateDisplay = req?.Text;
            if (!ProtocolRow.VatRateCaptions.Contains(vatRateDisplay))
                throw new ApiException("Изберете ставка.", "Масови настройки");

            var targetRows = Targets(ws, req.Target);
            if (targetRows.Count == 0) return ProtocolsGrid.RowsReply(ws, targetRows);

            foreach (var item in targetRows)
                item.VatRateDisplay = vatRateDisplay;
            return ProtocolsGrid.RowsReply(ws, targetRows);
        }

        // btnSetFolder_Click.
        public static object SetFolder(Workspace ws, ProtocolSetRequest req)
        {
            decimal value;
            if (!CoreParser.TryParseFolder(req?.Text, out value))
                throw new ApiException("Невалидна счетоводна папка.", "Папка");

            var targetRows = Targets(ws, req.Target);
            foreach (var targetRow in targetRows)
                targetRow.FolderId = value;
            return ProtocolsGrid.RowsReply(ws, targetRows);
        }

        // chkSkipBulgarian_CheckedChanged — the client's rule, in memory (it is
        // persisted with the client's next save, as on the desktop). Every row
        // may move in or out of the file, so every row comes back.
        public static object SetSkipBulgarian(Workspace ws, bool value)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient != null)
            {
                if (activeClient.Preferences == null) activeClient.Preferences = new ProtocolPreferences();
                activeClient.Preferences.SkipBulgarianCounterparties = value;
            }
            var data = ProtocolAppState.CurrentData;
            return ProtocolsGrid.RowsReply(ws, data != null ? data.Items : new List<ProtocolRow>());
        }

        // ===== изтриване (btnDeleteSelected_Click) =====
        //
        // Reads the selection directly — never „Само избраните“, whose unticked
        // state means „всички редове“. The browser has already asked (default
        // No). The №№ are left alone.
        public static object DeleteRows(Workspace ws, List<int> ids)
        {
            var currentData = ProtocolAppState.CurrentData;
            if (currentData == null || currentData.Count == 0)
                throw new ApiException("Няма заредени протоколи.", "Изтриване");

            var live = LiveRows();
            var doomed = ws.Rows.FindMany<ProtocolRow>(ids).Where(live.Contains).ToList();
            if (doomed.Count == 0)
                throw new ApiException("Няма избрани редове." + Environment.NewLine + Environment.NewLine +
                                       "Изберете редове в таблицата, преди да ги изтриете.", "Изтриване");

            foreach (var row in doomed)
                currentData.Items.Remove(row);

            return new
            {
                removed = doomed.Select(r => ws.Rows.IdOf(r)).ToList(),
                summary = ProtocolsGrid.Summary(ws),
            };
        }

        // ===== номерация и дати =====

        // The two pickers and „Счетоводна дата = документа“ — mirrored here on
        // every change (see ProtocolUiState). chkAccountingFromDoc_CheckedChanged
        // only enabled / disabled its picker, so nothing else happens.
        public static object SetUi(Workspace ws, ProtocolUiRequest req)
        {
            var ui = ProtocolsGrid.Ui(ws);
            var acc = Formats.ParseIsoDate(req?.AccountingDate);
            var proto = Formats.ParseIsoDate(req?.ProtocolDate);
            if (acc.HasValue) ui.AccountingDate = acc.Value;
            if (proto.HasValue) ui.ProtocolDate = proto.Value;
            if (req?.AccountingFromDoc != null) ui.AccountingFromDoc = req.AccountingFromDoc.Value;
            return new { ok = true };
        }

        // chkProtocolDateFromDoc_CheckedChanged — writes BOTH date-mode
        // preferences onto the client (in memory; persisted with the client's
        // next save), exactly as the desktop handler did.
        public static object SetProtocolDateMode(Workspace ws, bool protocolFromDoc)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient != null)
            {
                if (activeClient.Preferences == null) activeClient.Preferences = new ProtocolPreferences();
                activeClient.Preferences.ProtocolDateEqualsDocumentDate = protocolFromDoc;
                activeClient.Preferences.AccountingDateEqualsDocumentDate = ProtocolsGrid.Ui(ws).AccountingFromDoc;
            }
            return new { protocolDateFromDoc = protocolFromDoc };
        }

        // txtLastNo_TextChanged — the stored number follows the box (in memory)
        // and „следващ: N“ follows the stored number.
        public static object SetLastNo(Workspace ws, string text)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient != null)
            {
                if (activeClient.Preferences == null) activeClient.Preferences = new ProtocolPreferences();
                activeClient.Preferences.LastDocumentId = text ?? "";
            }
            return new { nextNo = ProtocolsGrid.NextNoLabel() };
        }

        // btnRenumber_Click.
        public static object Renumber(Workspace ws, string lastNo)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            var currentData = ProtocolAppState.CurrentData;
            if (activeClient != null && currentData != null)
            {
                if (activeClient.Preferences == null) activeClient.Preferences = new ProtocolPreferences();
                activeClient.Preferences.LastDocumentId = (lastNo ?? "").Trim();
                try
                {
                    ProtocolRepository.Save(activeClient);
                }
                catch (Exception ex)
                {
                    throw new ApiException("Грешка при запис на номерацията: " + ex.Message, "Грешка");
                }
                string text = currentData.Renumber(activeClient);
                RequestNotices.Info("Номерация", text == null
                    ? "Няма редове за номериране."
                    : "Номерирани " + currentData.Items.Count(r => r.IsEmittable) + " протокола.\nОт " +
                      activeClient.NextDocumentId(1) + " до " + text + ".");
            }
            return ProtocolsGrid.State(ws);
        }

        // btnApplyDates_Click — overwrites every protocol date, re-applies the
        // batch accounting date (clamped to each document), renumbers and saves
        // the client.
        public static object ApplyDates(Workspace ws, ProtocolUiRequest req)
        {
            SetUi(ws, req);
            var ui = ProtocolsGrid.Ui(ws);

            var currentData = ProtocolAppState.CurrentData;
            if (currentData != null && currentData.Count != 0)
            {
                bool protocolFromDoc = ProtocolAppState.ActiveClient?.Preferences == null
                                       || ProtocolAppState.ActiveClient.Preferences.ProtocolDateEqualsDocumentDate;
                DateTime? allProtocolDates = protocolFromDoc ? (DateTime?)null : ui.ProtocolDate.Date;
                currentData.SetAllProtocolDates(allProtocolDates);
                int clamped = currentData.SetAllAccountingDates(ProtocolsGrid.BatchAccountingDate(ws));
                ProtocolAppState.BatchProtocolDate = ui.ProtocolDate.Date;
                ProtocolAppState.BatchAccountingDate = ui.AccountingDate.Date;
                currentData.Renumber(ProtocolAppState.ActiveClient);
                ReportClamped(clamped);
                PersistClient();
            }
            return ProtocolsGrid.State(ws);
        }

        // ProtocolForm.ReportClamped.
        internal static void ReportClamped(int clamped)
        {
            if (clamped > 0)
                RequestNotices.Warning("Счетоводна дата",
                    clamped + " реда са с документ, издаден СЛЕД въведената счетоводна дата." +
                    Environment.NewLine + Environment.NewLine +
                    "Те поеха собствената си дата на документа — документ не може да се осчетоводи преди да е издаден." +
                    Environment.NewLine + Environment.NewLine +
                    "ВНИМАНИЕ: така пакетът попада в ДВА данъчни периода. Ако не е това, което искате, изберете по-късна счетоводна дата.");
        }

        // ProtocolForm.PersistClient.
        internal static void PersistClient()
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient == null) return;
            try
            {
                ProtocolRepository.Save(activeClient);
            }
            catch (Exception ex)
            {
                RequestNotices.Error("Грешка", "Грешка при запис на настройките: " + ex.Message);
            }
        }

        // ===== генериране (btnGenerate_Click) =====
        //
        // Every refusal and both Yes/No questions in the desktop's order. The
        // questions are round trips: a first call answers { needsConfirm, flag,
        // title, message } and the browser repeats the call with that flag set.
        // RenumberForOutput runs only after every question has been answered, so
        // backing out of one keeps the numbering the user was looking at.
        //
        // One refusal is the web build's own: a row that will be written but
        // whose маркер matched no rule-set. Its ДДС columns, ДДС вид and STTV
        // index would all be blank — Protocols_Module.md: „an unclassified row
        // blocks Generate“.
        public static object Generate(Workspace ws, ProtocolGenerateRequest req)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            var currentData = ProtocolAppState.CurrentData;
            if (activeClient == null || currentData == null || currentData.Count == 0)
                throw new ApiException("Няма заредени протоколи.", "Генериране");

            bool skipBg = ProtocolsGrid.SkipBulgarian();
            int num = currentData.Items.Count(r => r.IsIncludedInOutput(skipBg) && string.IsNullOrWhiteSpace(r.ProtocolNo));
            if (num > 0)
                throw new ApiException(num + " протокола са без номер. Въведете „последен използван №“ и натиснете „Преномерирай“.", "Генериране");

            int num2 = currentData.CountDroppedAsBulgarian(activeClient);
            int num3 = currentData.CountIncludedInOutput(activeClient);
            if (num3 == 0)
            {
                throw new ApiException("Няма нито един ред за извеждане." + Environment.NewLine + Environment.NewLine +
                    ((num2 > 0)
                        ? ("Всичките " + num2 + " реда са разпознати като БЪЛГАРСКИ контрагенти." + Environment.NewLine + Environment.NewLine +
                           "Ако това не е вярно, най-вероятно шаблонът няма маркирана колона „ДДС №“ и всеки ред е получил ЕИК-а си на негово място. Маркирайте колоната „ДДС №“ и импортирайте отново.")
                        : "Проверете датите на протоколите."),
                    "Генериране");
            }

            int unclassified = currentData.Items.Count(r => r.IsIncludedInOutput(skipBg) && r.Ground == null);
            if (unclassified > 0)
                throw new ApiException(unclassified + " протокола са без основание — маркерът им не съвпада с нито един ред от „Основания и маркери“." +
                    Environment.NewLine + Environment.NewLine +
                    "Без основание колоните в двата дневника, видът на ДДС и STTV остават празни, затова генерирането е спряно. " +
                    "Редовете са оцветени в колоните „Маркер“ и „Основание“ — задайте им маркер („Задай маркер“ или направо в таблицата) " +
                    "или добавете маркера в „Настройки“ → „Основания и маркери“.",
                    "Генериране");

            if (num2 > 0 && !req.ConfirmBulgarian)
            {
                return new
                {
                    needsConfirm = true,
                    flag = "confirmBulgarian",
                    title = "Български контрагенти",
                    message = num2 + " от " + currentData.Count + " реда са с БЪЛГАРСКИ контрагент и НЯМА да влязат във файла." +
                              Environment.NewLine + Environment.NewLine +
                              "За български доставчик няма какво да се самоначислява — той си начислява ДДС сам. Редовете са сиви в таблицата и не заемат номера." +
                              Environment.NewLine + Environment.NewLine +
                              "Ще се изведат " + num3 + " протокола. Да се продължи ли?",
                };
            }

            int num4 = currentData.CountAccountingBeforeDocument();
            if (num4 > 0 && !req.ConfirmAccounting)
            {
                return new
                {
                    needsConfirm = true,
                    flag = "confirmAccounting",
                    title = "Счетоводна дата",
                    message = num4 + " протокола са със счетоводна дата ПРЕДИ датата на документа." +
                              Environment.NewLine + Environment.NewLine +
                              "Документ не може да се осчетоводи преди да е издаден, и така протоколът попада в грешен данъчен период. Редовете са оцветени в таблицата." +
                              Environment.NewLine + Environment.NewLine +
                              "Да се продължи ли въпреки това?",
                };
            }

            currentData.RenumberForOutput(activeClient);

            ProtocolPreferences protocolPreferences = activeClient.Preferences ?? new ProtocolPreferences();
            if (protocolPreferences.OutputVersion != 3)
            {
                int num5 = currentData.Items.Count(r => r.IsIncludedInOutput(skipBg) && r.Ground != null && !string.IsNullOrEmpty(r.Ground.K8a));
                if (num5 > 0)
                {
                    protocolPreferences.OutputVersion = 3;
                    activeClient.Preferences = protocolPreferences;
                    try { ProtocolRepository.Save(activeClient); } catch { }
                    RequestNotices.Info("Версия на изхода",
                        num5 + " протокола са с основание по чл.163а (маркер „01“/„02“)." + Environment.NewLine + Environment.NewLine +
                        "V2.0 няма поле за този маркер, затова изходът е превключен на V3.0 автоматично и настройката е запазена." +
                        Environment.NewLine + Environment.NewLine +
                        "Обратно към V2.0 — от „Настройки“ → „Документ и номерация“.");
                }
            }

            string contents = ProtocolFileEmitter.Generate(activeClient, currentData);
            string name = Formats.DownloadName(req.FileName, ProtocolsGrid.SuggestFileName(activeClient), ".txt");
            var bytes = Formats.Cp1251.GetBytes(contents);

            int num6 = currentData.CountIncludedInOutput(activeClient);
            string text = currentData.Items.LastOrDefault(r => r.IsIncludedInOutput(skipBg))?.ProtocolNo;
            var sb = new StringBuilder();
            sb.AppendLine("Готово — " + num6 + " протокола.");
            if (!string.IsNullOrEmpty(text))
            {
                if (activeClient.Preferences != null && activeClient.Preferences.AutoAdvanceNumbering)
                {
                    activeClient.Preferences.LastDocumentId = text;
                    try { ProtocolRepository.Save(activeClient); } catch { }
                    sb.AppendLine("„Последен използван №“ е обновен на " + text + ".");
                }
                else
                {
                    sb.AppendLine();
                    sb.AppendLine("Последен използван номер: " + text);
                    sb.AppendLine("След успешен импорт в Счетоводство+ въведете го в полето „последен използван №“.");
                }
            }
            RequestNotices.Info("Генериране", sb.ToString().TrimEnd());

            return new
            {
                fileName = name,
                mime = "text/plain; charset=windows-1251",
                base64 = Convert.ToBase64String(bytes),
                state = ProtocolsGrid.State(ws),
            };
        }
    }
}
