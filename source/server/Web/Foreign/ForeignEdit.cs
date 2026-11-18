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
    // ===== request shapes =====

    public sealed class ForeignCellWrite
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
    }

    public sealed class ForeignCellEditRequest
    {
        // edit = a value typed into one cell; paste / fill / clear / cut = the
        // bulk gestures of the shared grid.
        public string Op { get; set; }
        public string Label { get; set; }
        public List<ForeignCellWrite> Writes { get; set; }
    }

    public sealed class ForeignTarget
    {
        // all = every row (no search / filter active); shown = the rows a search
        // or filter leaves visible; selected = the rows the selection touches.
        public string Scope { get; set; }
        public List<int> RowIds { get; set; }
    }

    public sealed class ForeignSetRequest
    {
        public ForeignTarget Target { get; set; }
        public string Text { get; set; }
        public bool? Value { get; set; }
        public string Date { get; set; }
    }

    public sealed class ForeignIdsRequest { public List<int> RowIds { get; set; } }
    public sealed class ForeignRenumberRequest { public string LastNo { get; set; } }
    public sealed class ForeignStrictRequest { public bool On { get; set; } }
    public sealed class ForeignGenerateRequest { public List<string> Confirmed { get; set; } }

    // ===== the grid's typed columns, for GridClipboard =====
    //
    // ForeignForm bound its DataGridView straight to ForeignRow; the binding did
    // the type conversion and DataError swallowed what did not convert. In the
    // web build every write goes through GridClipboard instead, so the columns
    // that are not plain strings are claimed here — the same rules the sibling
    // writers apply (SalesCellWriter / ProtocolCellWriter), against the setters
    // ForeignRow already has.
    public sealed class ForeignCellWriter : GridClipboard.IGridCellWriter
    {
        public bool TryWrite(object rowObj, string prop, string value, GridClipboard.EditResult result)
        {
            var row = rowObj as ForeignRow;
            if (row == null) return false;

            switch (prop)
            {
                // Same 0..99 decimal rule and the same parser as the „Папка"
                // setter (btnApplyFolder_Click), so the two cannot disagree.
                case "FolderId":
                {
                    if (value.Trim().Length == 0) { result.SkippedInvalid++; return true; }
                    decimal folder;
                    if (!CoreParser.TryParseFolder(value, out folder)) { result.SkippedInvalid++; return true; }
                    row.FolderId = folder;
                    result.Written++;
                    return true;
                }

                // THE gate. Ticking it records an override on both projections.
                case "IsBulgarian":        return Flag(value, result, v => row.IsBulgarian = v);
                case "HasSecondStatement": return Flag(value, result, v => row.HasSecondStatement = v);
                case "DifferentBase":      return Flag(value, result, v => row.DifferentBase = v);

                // The three combos validate rather than accept: their setters
                // silently ignore a value they do not know, which would report a
                // write that never happened.
                case "TreatmentDisplay":
                {
                    string want = value.Trim();
                    if (want.Length == 0 || !TreatmentKnown(want)) { result.SkippedInvalid++; return true; }
                    row.TreatmentDisplay = want;
                    result.Written++;
                    return true;
                }

                case "VatRateDisplay":
                {
                    decimal rate;
                    if (!TryParseRate(value, out rate)) { result.SkippedInvalid++; return true; }
                    row.VatRateDisplay = value;
                    result.Written++;
                    return true;
                }

                case "CreditRightDisplay":
                {
                    string want = value.Trim();
                    if (Array.IndexOf(ProtocolRow.CreditCaptions, want) < 0) { result.SkippedInvalid++; return true; }
                    row.CreditRightDisplay = want;
                    result.Written++;
                    return true;
                }
            }

            return false;   // not ours — plain string path
        }

        private static bool Flag(string value, GridClipboard.EditResult result, Action<bool> set)
        {
            bool b;
            if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
            set(b);
            result.Written++;
            return true;
        }

        // PurchaseRow.TreatmentDisplay's own resolution: the active client's
        // list (label or id), then the static seed by label.
        private static bool TreatmentKnown(string want)
        {
            var pc = ForeignAppState.ActiveClient?.Purchases;
            if (pc != null && pc.FindTreatment(want) != null) return true;
            return PurchaseTreatments.All.Exists(t =>
                string.Equals(t.Label, want, StringComparison.OrdinalIgnoreCase));
        }

        // ProtocolRow.TryParseRate (private there) — what VatRateDisplay accepts.
        private static bool TryParseRate(string raw, out decimal rate)
        {
            rate = 0m;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().TrimEnd('%').Trim().Replace(',', '.');
            return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out rate) && rate >= 0m;
        }
    }

    public static class ForeignEdit
    {
        private static ForeignClient Client { get { return ForeignAppState.ActiveClient; } }
        private static ForeignRowCollection Data { get { return ForeignAppState.CurrentData; } }

        // ForeignForm had no padlocks and no length caps — only the writer.
        private static GridClipboard.EditPolicy Policy()
        {
            return new GridClipboard.EditPolicy { Writer = new ForeignCellWriter() };
        }

        internal static Dictionary<string, object> RowsReply(Workspace ws, IEnumerable<ForeignRow> rows,
                                                            string message = null, bool warn = false)
        {
            var specs = ForeignGrid.VisibleSpecs();
            return new Dictionary<string, object>
            {
                { "rows", ForeignGrid.Rows(ws, rows.Distinct().Where(r => r != null), specs) },
                { "message", message },
                { "warn", warn },
                { "summary", ForeignGrid.Summary(ws, specs) },
                { "numbering", ForeignGrid.Numbering() },
            };
        }

        private static IEnumerable<ForeignRow> AllRows()
        {
            return Data == null ? Enumerable.Empty<ForeignRow>() : Data.Items;
        }

        // ===== in-grid editing =====
        //
        // gridMain_CellValueChanged, run after every cell that was actually
        // written: typing a маркер runs the classification lookup on the spot,
        // and changing the origin or the ДДС № moves whether the row produces a
        // протокол at all, so the numbers have to follow. Renumber depends only
        // on the final state, so a paste renumbers once at the end.
        private static void AfterCellWrite(ForeignRow row, string key, ref bool renumber)
        {
            if (key == "Marker" && Client != null)
                row.Protocol.ApplyClassification(Client.Protocols);

            if ((key == "IsBulgarian" || key == "SupplierVAT") && Data != null)
                renumber = true;
        }

        public static object ApplyCells(Workspace ws, ForeignCellEditRequest req)
        {
            var data = Data;
            if (data == null || req?.Writes == null || req.Writes.Count == 0)
                return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            string op = (req.Op ?? "edit").ToLowerInvariant();
            bool bulk = op != "edit";
            string what = string.IsNullOrWhiteSpace(req.Label) ? "промяна" : req.Label.Trim();

            var visible = new HashSet<string>(ForeignGrid.VisibleSpecs().Select(s => s.Key), StringComparer.Ordinal);
            var live = new HashSet<ForeignRow>(data.Items);

            var policy = Policy();
            var result = new GridClipboard.EditResult();
            var touched = new List<ForeignRow>();
            bool renumber = false;

            foreach (var w in req.Writes)
            {
                var row = ws.Rows.Find<ForeignRow>(w.Id);
                if (row == null || !live.Contains(row)) continue;
                if (string.IsNullOrEmpty(w.Key) || !visible.Contains(w.Key)) { result.SkippedLocked++; continue; }

                int before = result.Written;
                GridClipboard.ApplyCell(row, w.Key, w.Value ?? string.Empty,
                                        ForeignGrid.ColumnReadOnly(w.Key), result, policy);
                touched.Add(row);
                if (result.Written > before) AfterCellWrite(row, w.Key, ref renumber);
            }

            if (renumber) data.Renumber(Client);
            var reply = renumber ? AllRows() : touched;

            if (!bulk)
            {
                if (result.Written > 0)
                {
                    var header = ForeignGridColumnCatalog.Find(req.Writes[0].Key)?.HeaderText ?? req.Writes[0].Key;
                    ws.Undo.Push("промяна в „" + header + "“", result.Undo);
                    return RowsReply(ws, reply);
                }
                string reason = result.SkippedInvalid > 0 ? "Невалидна стойност — промяната е отхвърлена."
                              : result.SkippedLocked > 0 ? "Колоната е само за четене."
                              : null;
                return RowsReply(ws, reply, reason, reason != null);
            }

            if (!result.AnythingHappened && result.SkippedLocked == 0 && result.SkippedInvalid == 0)
                return RowsReply(ws, reply);

            ws.Undo.Push(what, result.Undo);
            bool warn = result.SkippedLocked > 0 || result.SkippedInvalid > 0;
            return RowsReply(ws, reply, result.Describe(), warn);
        }

        public static object Undo(Workspace ws)
        {
            var step = ws.Undo.Pop();
            if (step == null)
                return RowsReply(ws, Enumerable.Empty<ForeignRow>(), "Няма какво да се върне.", true);

            var result = GridClipboard.ApplyUndo(step.Entries, Policy());

            bool renumber = false;
            for (int i = step.Entries.Count - 1; i >= 0; i--)
            {
                var e = step.Entries[i];
                if (e?.Row is ForeignRow fr) AfterCellWrite(fr, e.Property, ref renumber);
            }
            if (renumber && Data != null) Data.Renumber(Client);

            var rows = renumber
                ? AllRows()
                : step.Entries.Select(e => e.Row as ForeignRow).Where(r => r != null).ToList();

            string left = ws.Undo.IsEmpty ? "няма още стъпки назад" : "остават " + ws.Undo.Count;
            return RowsReply(ws, rows,
                "Върнато: " + step.What + " — " + result.Describe() + "  (" + left + ")",
                result.SkippedInvalid > 0 || result.SkippedLocked > 0);
        }

        // ===== scope (ForeignForm.Scope) =====
        //
        // „Само маркираните редове" off → every row (or, when a search / filter
        // narrows the grid, every row SHOWN — the web grid's convention);
        // on → the selected rows, and every row when nothing is selected.
        private static List<ForeignRow> Scope(Workspace ws, ForeignTarget target)
        {
            var data = Data;
            if (data == null) return new List<ForeignRow>();

            string scope = target?.Scope ?? "all";
            if (scope == "all") return new List<ForeignRow>(data.Items);

            var live = new HashSet<ForeignRow>(data.Items);
            var picked = ws.Rows.FindMany<ForeignRow>(target?.RowIds).Where(live.Contains).ToList();

            if (scope == "selected" && picked.Count == 0) return new List<ForeignRow>(data.Items);
            return picked;
        }

        private static object InfoReply(Workspace ws, string title, string text)
        {
            RequestNotices.Info(title, text);
            return RowsReply(ws, Enumerable.Empty<ForeignRow>());
        }

        // ===== „Бързи настройки" — the handler bodies of ForeignForm =====

        // btnApplyFolder_Click
        public static object SetFolder(Workspace ws, ForeignSetRequest req)
        {
            decimal folder;
            if (!CoreParser.TryParseFolder(req?.Text, out folder))
                throw new ApiException("Невалидна папка.", "Папка");

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.FolderId = folder;
            return RowsReply(ws, scope);
        }

        // btnApplyPaymentType_Click — the setter that ATTACHES THE SETTINGS:
        // ApplyPaymentType re-seeds Дт/Кт, аналитичности, both операции, the
        // каса side and the 2-ра статия gate from the matched definition.
        public static object SetPayment(Workspace ws, ForeignSetRequest req)
        {
            var client = Client;
            PurchasePaymentDefinition def = null;
            if (client != null && client.Purchases != null)
                def = client.Purchases.PaymentDefinitions.FirstOrDefault(d =>
                    d != null && string.Equals(d.Name, req?.Text, StringComparison.Ordinal));

            if (def == null)
                return InfoReply(ws, "Начин на плащане",
                    "Клиентът няма зададени начини на плащане." + Environment.NewLine + Environment.NewLine
                    + "Добавете ги от „Настройки“ → „Разходи · Плащания“ — там се задават "
                    + "сметките и операциите, които този бутон прилага.");

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.ApplyPaymentType(def.Name);
            return RowsReply(ws, scope);
        }

        // btnApplyTreatment_Click
        public static object SetTreatment(Workspace ws, ForeignSetRequest req)
        {
            string label = req?.Text;
            if (string.IsNullOrWhiteSpace(label)) return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.TreatmentDisplay = label;
            return RowsReply(ws, scope);
        }

        // btnApplyOrigin_Click — the protocol count moves, so the numbers follow.
        public static object SetOrigin(Workspace ws, ForeignSetRequest req)
        {
            bool bulgarian = req?.Text == ForeignGrid.OriginBulgarian;

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.IsBulgarian = bulgarian;

            if (Data != null) Data.Renumber(Client);
            return RowsReply(ws, AllRows());
        }

        // btnApplyRate_Click
        public static object SetRate(Workspace ws, ForeignSetRequest req)
        {
            string caption = req?.Text;
            if (string.IsNullOrWhiteSpace(caption)) return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.VatRateDisplay = caption;
            return RowsReply(ws, scope);
        }

        // btnApplyMarker_Click — one code path with the grid cell, so a batch fix
        // and a single-row fix cannot disagree.
        public static object SetMarker(Workspace ws, ForeignSetRequest req)
        {
            string marker = (req?.Text ?? "").Trim();
            if (marker.Length == 0) return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            var client = Client;
            if (client == null) return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            int matched = 0;
            var scope = Scope(ws, req?.Target);
            foreach (var row in scope)
            {
                row.Marker = marker;
                if (row.Protocol.ApplyClassification(client.Protocols)) matched++;
            }

            if (matched == 0)
                RequestNotices.Warning("Маркер",
                    "Маркерът „" + marker + "“ не съвпадна с нито едно правило." + Environment.NewLine
                    + Environment.NewLine
                    + "Добавете го в „Настройки“ → „Настройки — ПРОТОКОЛИ“ → „Основания и маркери“.");

            return RowsReply(ws, scope);
        }

        // btnApplyCredit_Click
        public static object SetCredit(Workspace ws, ForeignSetRequest req)
        {
            string caption = req?.Text;
            if (string.IsNullOrWhiteSpace(caption)) return RowsReply(ws, Enumerable.Empty<ForeignRow>());

            var scope = Scope(ws, req?.Target);
            foreach (var row in scope) row.CreditRightDisplay = caption;
            return RowsReply(ws, scope);
        }

        // btnApplyPurchDate_Click — never earlier than the document's own date.
        public static object SetPurchaseDate(Workspace ws, ForeignSetRequest req)
        {
            var date = Formats.ParseIsoDate(req?.Date);
            if (date == null) throw new ApiException("Изберете дата.", "Счетоводна дата");

            var scope = Scope(ws, req?.Target);
            int clamped = 0;
            foreach (var row in scope)
                if (row.SetAccountingDate(date.Value.Date)) clamped++;

            ReportClamped(clamped, scope.Count, "разходите");
            return RowsReply(ws, scope);
        }

        // btnApplyProtoDate_Click — the протокол's own счетоводна дата, which is
        // also remembered as the batch date.
        public static object SetProtocolDate(Workspace ws, ForeignSetRequest req)
        {
            var date = Formats.ParseIsoDate(req?.Date);
            if (date == null) throw new ApiException("Изберете дата.", "Счетоводна дата");

            ForeignAppState.BatchAccountingDate = date.Value.Date;

            var scope = Scope(ws, req?.Target);
            int clamped = 0;
            foreach (var row in scope)
                if (row.SetProtocolAccountingDate(date.Value.Date)) clamped++;

            ReportClamped(clamped, scope.Count, "протоколите");
            var reply = RowsReply(ws, scope);
            reply["protoDate"] = Formats.IsoDate(ForeignAppState.BatchAccountingDate);
            return reply;
        }

        // ForeignForm.ReportClamped
        private static void ReportClamped(int clamped, int total, string what)
        {
            if (clamped == 0) return;

            RequestNotices.Info("Счетоводна дата",
                clamped + " от " + total + " реда получиха датата на СВОЯ документ, а не въведената — "
                + "тя е по-ранна от датата на документа." + Environment.NewLine + Environment.NewLine
                + "Документ не може да се осчетоводи преди да е издаден. Тези редове ще попаднат "
                + "в друг данъчен период за " + what + ".");
        }

        // btnRenumber_Click — the GRID pass, which on this module is the output
        // pass (see ForeignRowCollection.Renumber).
        public static object Renumber(Workspace ws, string lastNo)
        {
            var client = Client;
            if (client == null || Data == null) return ForeignGrid.State(ws);

            var prefs = client.Protocols.Preferences ?? (client.Protocols.Preferences = new ProtocolPreferences());
            prefs.LastDocumentId = (lastNo ?? "").Trim();
            ForeignGrid.PersistClient();

            Data.Renumber(client);
            return ForeignGrid.State(ws);
        }

        // ===== Данни =====

        // btnRefresh_Click — re-seed both halves from the client.
        public static object Refresh(Workspace ws)
        {
            if (Data != null) Data.RecalculateAll(Client);
            return ForeignGrid.State(ws);
        }

        // btnDeleteSelected_Click. The browser asks the Yes/No question first
        // (it knows the count); this removes and renumbers.
        public static object DeleteRows(Workspace ws, List<int> ids)
        {
            var data = Data;
            if (data == null || data.Count == 0) return ForeignGrid.State(ws);

            var live = new HashSet<ForeignRow>(data.Items);
            var doomed = ws.Rows.FindMany<ForeignRow>(ids).Where(live.Contains).ToList();
            if (doomed.Count == 0)
            {
                RequestNotices.Info("Изтриване", "Маркирайте редове за изтриване.");
                return ForeignGrid.State(ws);
            }

            data.Remove(doomed);
            data.Renumber(Client);
            return ForeignGrid.State(ws);
        }

        public static object SetStrict(Workspace ws, bool on)
        {
            ForeignWorkspace.SetStrict(ws, on);
            return ForeignGrid.State(ws);
        }

        // ===== GENERATE (ForeignForm.btnGenerate_Click) =====
        //
        // Every desktop Yes/No in the preflight becomes a round trip: the first
        // call answers { needsConfirm, key, … }, the browser asks, and the next
        // call carries the key in `confirmed`.
        public static object Generate(Workspace ws, List<string> confirmed)
        {
            var client = Client;
            var data = Data;
            var yes = new HashSet<string>(confirmed ?? new List<string>(), StringComparer.Ordinal);

            if (client == null || data == null || data.Count == 0)
            {
                RequestNotices.Info("Генериране", "Няма заредени документи.");
                return new { done = false };
            }

            var prefs = client.Preferences ?? new ForeignPreferences();
            if (!prefs.EmitPurchases && !prefs.EmitProtocols)
                throw new ApiException(
                    "И двата изхода са изключени от „Настройки на модула“ — няма какво да се генерира.",
                    "Генериране");

            var question = Preflight(ws, data, prefs, yes);
            if (question != null) return question;

            // OUTPUT numbering pass — only the rows that will actually be written
            // take a number, so the file's sequence has no holes.
            data.RenumberForOutput(client);

            ForeignGenerateResult result;
            try
            {
                result = ForeignOutputGenerator.Generate(client, data);
            }
            catch (Exception ex)
            {
                throw new ApiException("Грешка при генериране: " + ex.Message, "Грешка");
            }

            // The desktop wrote both files into one folder the user picked; the
            // browser downloads them instead, under the names the desktop gives
            // them. ANSI Windows-1251, NOT UTF-8.
            var files = new List<object>();
            var written = new List<string>();

            if (prefs.EmitPurchases && result.HasPurchases)
            {
                string name = WindowsFileName(ForeignOutputGenerator.SuggestPurchaseFileName(client, result.Batch));
                result.Batch.PurchaseFileName = name;
                result.Batch.PurchaseFilePath = name;
                result.Batch.PurchaseContent = result.PurchaseContent;
                files.Add(FilePayload(name, result.PurchaseContent, "purchases"));
                written.Add(name);
            }

            if (prefs.EmitProtocols && result.HasProtocols)
            {
                string name = WindowsFileName(ForeignOutputGenerator.SuggestProtocolFileName(client, result.Batch));
                result.Batch.ProtocolFileName = name;
                result.Batch.ProtocolFilePath = name;
                result.Batch.ProtocolContent = result.ProtocolContent;
                files.Add(FilePayload(name, result.ProtocolContent, "protocols"));
                written.Add(name);
            }

            // The archive is written only once both files exist, so an entry
            // never claims a file that failed to be produced.
            bool archived = false;
            if (prefs.ArchiveOnGenerate)
            {
                try
                {
                    ForeignRepository.SaveBatch(result.Batch);
                    archived = true;
                }
                catch (Exception ex)
                {
                    RequestNotices.Warning("Архив",
                        "Файловете са записани, но архивирането не успя: " + ex.Message
                        + Environment.NewLine + Environment.NewLine
                        + "Данните за печат на протоколите НЕ са запазени за това генериране.");
                }
            }

            client.Preferences = prefs;
            AdvanceNumberingIfAsked(client, data);
            ForeignGrid.PersistClient();

            return new
            {
                done = true,
                files,
                report = Report(result, written, archived),
                batchId = archived ? (long?)result.Batch.Id : null,
                state = ForeignGrid.State(ws),
            };
        }

        // ForeignForm.PreflightChecks — asked once, in the order the user can
        // act on. A hard stop is an ApiException; a Yes/No is a question object.
        private static object Preflight(Workspace ws, ForeignRowCollection data, ForeignPreferences prefs,
                                        HashSet<string> yes)
        {
            if (ForeignWorkspace.Strict(ws))
            {
                int invalid = ForeignGrid.CountInvalid(ForeignGrid.VisibleSpecs());
                if (invalid > 0)
                    throw new ApiException(
                        "Има " + invalid + " невалидни клетки (оцветени в червено). "
                        + "Коригирайте ги или изключете строгата проверка.",
                        "Генериране");
            }

            if (prefs.EmitProtocols && data.UnclassifiedCount > 0)
                throw new ApiException(
                    data.UnclassifiedCount + " чужди документа са без разпознато основание." + Environment.NewLine
                    + Environment.NewLine
                    + "За тях не може да се издаде протокол — не е ясно в кои колони на ДДС дневника "
                    + "попадат. Задайте маркер от лентата „Бързи настройки“ или в клетката „Маркер“.",
                    "Генериране");

            if (prefs.EmitProtocols && data.ProtocolCount == 0 && !yes.Contains("noProtocols"))
            {
                string extra = data.BulgarianCount == data.Count
                    ? Environment.NewLine + Environment.NewLine
                      + "ВСИЧКИТЕ " + data.Count + " документа са разпознати като БЪЛГАРСКИ контрагенти."
                      + Environment.NewLine
                      + "Ако това не е вярно, най-вероятно шаблонът няма маркирана колона „ДДС №“ и всеки "
                      + "ред е получил ЕИК-а си на негово място. Маркирайте колоната „ДДС №“ и "
                      + "импортирайте отново, или коригирайте „БГ контрагент“ от лентата."
                    : "";

                return Question("noProtocols", "Генериране",
                    "Няма нито един протокол за издаване." + extra + Environment.NewLine + Environment.NewLine
                    + "Да се генерира ли само файлът за разходи?");
            }

            if (data.DuplicateKeyCount > 0 && !yes.Contains("duplicates"))
                return Question("duplicates", "Повтарящи се номера",
                    data.DuplicateKeyCount + " документа повтарят вече срещнат (№ документ + ЕИК)."
                    + Environment.NewLine + Environment.NewLine
                    + "В разходите те ще се слеят в ЕДИН документ с няколко дебитни блока. "
                    + "Ако това не е желаното, коригирайте номерата." + Environment.NewLine
                    + Environment.NewLine + "Да се продължи ли?");

            if (data.ProtocolDateBeforeDocumentCount > 0 && !yes.Contains("dateBefore"))
                return Question("dateBefore", "Счетоводна дата",
                    data.ProtocolDateBeforeDocumentCount + " протокола са със счетоводна дата ПРЕДИ "
                    + "датата на документа." + Environment.NewLine + Environment.NewLine
                    + "Документ не може да се осчетоводи преди да е издаден, и така протоколът попада "
                    + "в грешен данъчен период." + Environment.NewLine + Environment.NewLine
                    + "Да се продължи ли въпреки това?");

            // Numbering last, because „Преномерирай" fixes it in one click and the
            // message says so.
            if (prefs.EmitProtocols && data.UnnumberedProtocolCount > 0)
                throw new ApiException(
                    data.UnnumberedProtocolCount + " протокола са без номер." + Environment.NewLine
                    + Environment.NewLine
                    + "Въведете „последен използван №“ в лентата и натиснете „Преномерирай“.",
                    "Генериране");

            return null;
        }

        private static object Question(string key, string title, string message)
        {
            return new { done = false, needsConfirm = true, key, title, message };
        }

        // ForeignForm.AdvanceNumberingIfAsked — off by default.
        private static void AdvanceNumberingIfAsked(ForeignClient client, ForeignRowCollection data)
        {
            var prefs = client.Protocols == null ? null : client.Protocols.Preferences;
            if (prefs == null || !prefs.AutoAdvanceNumbering) return;

            string last = null;
            foreach (var row in data.Items)
                if (row.MakesProtocol && !string.IsNullOrWhiteSpace(row.ProtocolNo))
                    last = row.ProtocolNo;

            if (!string.IsNullOrEmpty(last)) prefs.LastDocumentId = last;
        }

        // ForeignForm.ReportGenerated — the file list names the downloads.
        private static string Report(ForeignGenerateResult result, List<string> written, bool archived)
        {
            var nl = Environment.NewLine;
            var sb = new StringBuilder();
            sb.Append("Готово.").Append(nl).Append(nl);
            sb.Append("Разходи:   " + result.Batch.DocumentCount + " документа").Append(nl);
            sb.Append("Протоколи: " + result.Batch.ProtocolCount + " протокола").Append(nl);

            if (result.Batch.BulgarianCount > 0)
                sb.Append("Български (без протокол): " + result.Batch.BulgarianCount).Append(nl);

            if (result.Batch.ProtocolCount > 0)
            {
                sb.Append(nl);
                sb.Append("Данъчна основа: " + result.Batch.TotalBase.ToString("0.00", Formats.BG)).Append(nl);
                sb.Append("Начислен ДДС:   " + result.Batch.TotalTax.ToString("0.00", Formats.BG)).Append(nl);
            }

            sb.Append(nl);
            foreach (var name in written) sb.Append(name).Append(nl);

            if (archived)
            {
                sb.Append(nl);
                sb.Append("Записано в архива — виж „Предишни генерирания“ "
                        + "(оттам ще се печатат и PDF протоколите).").Append(nl);
            }
            return sb.ToString().TrimEnd();
        }

        internal static object FilePayload(string name, string content, string kind)
        {
            return new
            {
                kind,
                fileName = name,
                mime = "text/plain; charset=windows-1251",
                base64 = Convert.ToBase64String(Formats.Cp1251.GetBytes(content ?? "")),
            };
        }

        // The desktop ran on Windows, where Path.GetInvalidFileNameChars also
        // covers „ " < > | : * ? \ / " and the control characters. On the Linux
        // host the engine's own Safe() only strips '/', so the Windows set is
        // applied here to give the file the name the desktop gave it.
        private static readonly char[] WindowsInvalid = BuildWindowsInvalid();

        private static char[] BuildWindowsInvalid()
        {
            var list = new List<char> { '"', '<', '>', '|', ':', '*', '?', '\\', '/' };
            for (int i = 0; i < 32; i++) list.Add((char)i);
            return list.ToArray();
        }

        internal static string WindowsFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var sb = new StringBuilder(name.Length);
            foreach (char c in name) sb.Append(Array.IndexOf(WindowsInvalid, c) >= 0 ? '_' : c);
            return sb.ToString();
        }
    }
}
