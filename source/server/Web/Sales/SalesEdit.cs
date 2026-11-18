using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    // ===== request shapes =====

    public sealed class LockState
    {
        public bool Eik { get; set; } = true;
        public bool Payment { get; set; } = true;
    }

    public sealed class CellWrite
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
    }

    public sealed class CellEditRequest
    {
        // edit = a value typed into one cell; paste / fill / clear / cut = the
        // bulk gestures, which take a checkpoint first and report a tally.
        public string Op { get; set; }
        public string Label { get; set; }
        public LockState Locks { get; set; }
        public List<CellWrite> Writes { get; set; }
    }

    public sealed class TargetRequest
    {
        // all = every row (no filter active); shown = the rows a filter / search
        // leaves visible; selected = rows touched by the cell selection.
        public string Scope { get; set; }
        public List<int> RowIds { get; set; }
        public int? DiaryId { get; set; }
        public bool? Value { get; set; }
        public string Text { get; set; }
        public string Name { get; set; }
        public int? Target { get; set; }
        public string Date { get; set; }
    }

    public static class SalesEdit
    {
        // ===== the edit policy (Form1.EditPolicy + IsPropertyLocked) =====

        private static GridClipboard.EditPolicy Policy(LockState locks)
        {
            locks = locks ?? new LockState();
            return new GridClipboard.EditPolicy
            {
                IsLocked = prop =>
                {
                    switch (prop)
                    {
                        case "CounterpartyEIK":
                        case "CounterpartyVAT":
                            return locks.Eik;
                        case "RawPaymentType":
                            return locks.Payment;
                    }
                    return false;
                },
                Writer = new SalesCellWriter(),
                MaxLengths = new Dictionary<string, int> { { "Comment", SalesGrid.CommentMaxLength } }
            };
        }

        private static void RequireData()
        {
            if (AppState.CurrentData == null)
                throw new ApiException("Няма заредени данни. Първо импортирайте файл.");
        }

        internal static Dictionary<string, object> RowsReply(Workspace ws, IEnumerable<SourceContainer> rows, string message = null, bool warn = false)
        {
            var specs = SalesGrid.VisibleSpecs();
            return new Dictionary<string, object>
            {
                { "rows", SalesGrid.Rows(ws, rows.Distinct().Where(r => r != null), specs) },
                { "message", message },
                { "warn", warn },
                { "summary", SalesGrid.Summary(ws) },
            };
        }

        // ===== in-grid editing =====

        public static object ApplyCells(Workspace ws, CellEditRequest req)
        {
            RequireData();
            if (req?.Writes == null || req.Writes.Count == 0)
                return RowsReply(ws, Enumerable.Empty<SourceContainer>());

            string op = (req.Op ?? "edit").ToLowerInvariant();
            bool bulk = op != "edit";
            string what = string.IsNullOrWhiteSpace(req.Label) ? "промяна" : req.Label.Trim();

            var visible = new HashSet<string>(SalesGrid.VisibleSpecs().Select(s => s.Key), StringComparer.Ordinal);

            // Snapshot BEFORE the edit: one Ctrl+V can rewrite thousands of
            // cells, which is exactly the accident checkpoints exist for.
            if (bulk)
                SalesImport.AutoCheckpoint(CheckpointStore.CheckpointKind.BeforeMassSet, "преди " + what);

            var policy = Policy(req.Locks);
            var result = new GridClipboard.EditResult();
            var touched = new List<SourceContainer>();

            foreach (var w in req.Writes)
            {
                var row = ws.Rows.Find<SourceContainer>(w.Id);
                if (row == null) continue;
                if (string.IsNullOrEmpty(w.Key) || !visible.Contains(w.Key)) { result.SkippedLocked++; continue; }

                GridClipboard.ApplyCell(row, w.Key, w.Value ?? string.Empty,
                                        SalesGrid.ColumnReadOnly(w.Key), result, policy);
                touched.Add(row);
            }

            if (!bulk)
            {
                // A value typed into one cell: one undo step, no tally in the
                // status bar unless the value was refused.
                if (result.Written > 0)
                {
                    var header = GridColumnCatalog.Find(req.Writes[0].Key)?.HeaderText ?? req.Writes[0].Key;
                    ws.Undo.Push("промяна в „" + header + "“", result.Undo);
                    return RowsReply(ws, touched);
                }
                string reason = result.SkippedToggle > 0 ? "Колоната е заключена — отключете с 🔒 в лентата."
                              : result.SkippedInvalid > 0 ? "Невалидна стойност — промяната е отхвърлена."
                              : result.SkippedLocked > 0 ? "Колоната е само за четене."
                              : null;
                return RowsReply(ws, touched, reason, reason != null);
            }

            if (!result.AnythingHappened && result.SkippedLocked == 0 &&
                result.SkippedToggle == 0 && result.SkippedInvalid == 0)
                return RowsReply(ws, touched);

            ws.Undo.Push(what, result.Undo);

            bool warn = result.SkippedLocked > 0 || result.SkippedToggle > 0 || result.SkippedInvalid > 0;
            return RowsReply(ws, touched, result.Describe(), warn);
        }

        public static object Undo(Workspace ws, LockState locks)
        {
            var step = ws.Undo.Pop();
            if (step == null)
                return RowsReply(ws, Enumerable.Empty<SourceContainer>(), "Няма какво да се върне.", true);

            var result = GridClipboard.ApplyUndo(step.Entries, Policy(locks));
            var rows = step.Entries.Select(e => e.Row as SourceContainer).Where(r => r != null).ToList();

            string left = ws.Undo.IsEmpty ? "няма още стъпки назад" : "остават " + ws.Undo.Count;
            return RowsReply(ws, rows,
                "Върнато: " + step.What + " — " + result.Describe() + "  (" + left + ")",
                result.SkippedInvalid > 0 || result.SkippedLocked > 0);
        }

        // ===== scope (Form1.GetTargetRows) =====

        private static List<SourceContainer> Targets(Workspace ws, TargetRequest req, bool selectionOnly = false)
        {
            RequireData();
            string scope = selectionOnly ? "selected" : (req?.Scope ?? "selected");

            if (scope == "all")
            {
                SalesImport.AutoCheckpoint(CheckpointStore.CheckpointKind.BeforeMassSet,
                    "преди масова промяна върху всички редове");
                return AppState.CurrentData.Items.ToList();
            }

            if (scope == "shown")
            {
                SalesImport.AutoCheckpoint(CheckpointStore.CheckpointKind.BeforeMassSet,
                    "преди масова промяна върху филтрираните редове");
                return ws.Rows.FindMany<SourceContainer>(req?.RowIds)
                    .Where(r => AppState.CurrentData.Items.Contains(r)).ToList();
            }

            var set = ws.Rows.FindMany<SourceContainer>(req?.RowIds)
                .Where(r => AppState.CurrentData.Items.Contains(r)).ToList();
            if (set.Count == 0)
            {
                if (selectionOnly)
                    throw new ApiException(
                        "Изберете редове в таблицата, преди да приложите.\n\n" +
                        "Този сетер работи само върху маркираните редове — " +
                        "превключвателят Всички / Избрани не важи за него.",
                        "Няма избрани редове");
                throw new ApiException("Изберете редове от таблицата, преди да приложите частично.", "Няма избрани редове");
            }
            return set;
        }

        // ===== the toolbar setters =====

        public static object SetDiary(Workspace ws, TargetRequest req)
        {
            var client = AppState.ActiveClient;
            var selected = client?.DDSDiaryPreferences?.FirstOrDefault(d => d.Id == req.DiaryId);
            if (selected == null) throw new ApiException("Изберете дневник.");

            AppState.DefaultDDSDiary = selected;
            if (AppState.CurrentData == null) return RowsReply(ws, Enumerable.Empty<SourceContainer>());

            var targets = Targets(ws, req);
            foreach (var r in targets) r.SetDDSDiary(selected);
            return RowsReply(ws, targets);
        }

        public static object SetDiffBase(Workspace ws, TargetRequest req)
        {
            if (SalesGrid.DiffBaseLocked)
                throw new ApiException("Колоната „Раз. основа“ е заключена в настройките на клиента.");
            var targets = Targets(ws, req);
            bool value = req.Value ?? false;
            foreach (var r in targets) r.Diff_Base_Bool = value;
            return RowsReply(ws, targets);
        }

        public static object SetFolder(Workspace ws, TargetRequest req)
        {
            RequireData();
            decimal folder;
            if (!CoreParser.TryParseFolder(req.Text, out folder))
                throw new ApiException(
                    "Счетоводната папка трябва да е число между " +
                    CoreParser.FormatFolder(CoreParser.FolderMin, Formats.BG) + " и " +
                    CoreParser.FormatFolder(CoreParser.FolderMax, Formats.BG) + ".\n\n" +
                    "Обикновено е цяло число. Ако папката Ви е с десетична част, " +
                    "въведете я с точка или запетая (напр. 2,5).",
                    "Невалидна счетоводна папка");

            var targets = Targets(ws, req);
            foreach (var r in targets) r.FolderId = folder;

            var reply = RowsReply(ws, targets);
            // Echo the normalised value back ("2." → "2", "02,50" → "2,5").
            reply["folderText"] = CoreParser.FormatFolder(folder, Formats.BG);
            return reply;
        }

        public const int EikTargetBoth = 0;
        public const int EikTargetEikOnly = 1;
        public const int EikTargetVatOnly = 2;

        // ALWAYS selection-scoped, deliberately ignoring the scope toggle, and
        // an unconditional write on the chosen column(s).
        public static object SetEik(Workspace ws, TargetRequest req, LockState locks)
        {
            RequireData();
            if (locks == null || locks.Eik)
                throw new ApiException("Блокът „ЕИК / ДДС №“ е заключен — отключете го с 🔒.");

            string eik = req.Text?.Trim();
            if (string.IsNullOrEmpty(eik))
                throw new ApiException("Въведете стойност, преди да приложите.", "Празно поле");

            var targets = Targets(ws, req, selectionOnly: true);
            int target = req.Target ?? EikTargetBoth;
            foreach (var r in targets)
            {
                if (target != EikTargetVatOnly) r.CounterpartyEIK = eik;
                if (target != EikTargetEikOnly) r.CounterpartyVAT = eik;
            }
            return RowsReply(ws, targets);
        }

        // Writes the definition's Name into RawPaymentType and re-runs the
        // matching, re-seeding every accounting field; FolderId is carried
        // across because RecalculatePayment resets it to the client default.
        public static object SetPayment(Workspace ws, TargetRequest req, LockState locks)
        {
            RequireData();
            if (locks == null || locks.Payment)
                throw new ApiException("Блокът „Плащане“ е заключен — отключете го с 🔒.");

            var client = AppState.ActiveClient;
            var selected = client?.PaymentDefinitions?.FirstOrDefault(p =>
                !string.IsNullOrWhiteSpace(p.Name) &&
                string.Equals(p.Name, req.Name, StringComparison.Ordinal));
            if (selected == null)
                throw new ApiException(
                    "Изберете вид плащане, преди да приложите.\n\n" +
                    "Видовете плащане се дефинират в настройките на текущия клиент.",
                    "Няма избрано плащане");

            var targets = Targets(ws, req);
            foreach (var r in targets)
            {
                decimal folder = r.FolderId;
                r.RawPaymentType = selected.Name;
                r.RecalculatePayment();
                r.FolderId = folder;
            }
            return RowsReply(ws, targets);
        }

        public static object SetMarker8a(Workspace ws, TargetRequest req)
        {
            if (!(AppState.ActiveClient?.Preferences?.Has8aTreatment ?? false))
                throw new ApiException("Третирането по чл.163а не е включено за този клиент.");
            string value = Marker8a.Normalize(req.Text);
            var targets = Targets(ws, req);
            foreach (var r in targets) r.Marker8a = value;
            return RowsReply(ws, targets);
        }

        // The never-before-the-document rule lives in SourceContainer's getter;
        // this only stores the chosen date.
        public static object SetAccountingDate(Workspace ws, TargetRequest req)
        {
            var date = Formats.ParseIsoDate(req.Date);
            if (date == null) throw new ApiException("Изберете дата.");
            var targets = Targets(ws, req);
            if (targets.Count == 0) return RowsReply(ws, targets);
            foreach (var r in targets) r.AccountingDateOverride = date;
            return RowsReply(ws, targets);
        }

        // The dialog shows a live "how many keep their own date" breakdown, so it
        // needs the scoped rows' document dates before anything is written.
        public static object AccountingDateInfo(Workspace ws, TargetRequest req)
        {
            RequireData();
            List<SourceContainer> rows;
            string scope = req?.Scope ?? "selected";
            if (scope == "all") rows = AppState.CurrentData.Items.ToList();
            else rows = ws.Rows.FindMany<SourceContainer>(req?.RowIds).Where(r => AppState.CurrentData.Items.Contains(r)).ToList();
            if (rows.Count == 0 && scope == "selected")
                throw new ApiException("Изберете редове от таблицата, преди да приложите частично.", "Няма избрани редове");
            return new { dates = rows.Select(r => Formats.IsoDate(r.DocDate)).ToList() };
        }

        // Deliberately NOT routed through the scope toggle — destructive, needs
        // an explicit selection. The browser confirms (default No) first.
        public static object DeleteRows(Workspace ws, List<int> ids)
        {
            RequireData();
            var set = ws.Rows.FindMany<SourceContainer>(ids);
            if (set.Count == 0)
                throw new ApiException("Изберете редове от таблицата, преди да изтриете.", "Няма избрани редове");

            foreach (var r in set) AppState.CurrentData.Items.Remove(r);
            return new
            {
                removed = set.Select(r => ws.Rows.IdOf(r)).ToList(),
                summary = SalesGrid.Summary(ws),
            };
        }

        // „Refresh" — recalculate (re-seeds every accounting field from the
        // payment definitions) and put the view back to neutral; the view part
        // is the browser's.
        public static object Refresh(Workspace ws)
        {
            if (AppState.CurrentData != null)
                AppState.CurrentData.RecalculateAll();
            return SalesGrid.State(ws);
        }

        // ===== strict validation lock =====

        private const string StrictUnlockPassword = "15963";

        public static object SetStrict(Workspace ws, bool locked, string password)
        {
            if (!locked)
            {
                if (password != StrictUnlockPassword)
                    throw new ApiException("Грешна парола. Строгата валидация остава включена.", "Заключване");
                SalesWorkspace.SetStrictOff(ws, true);
            }
            else
            {
                SalesWorkspace.SetStrictOff(ws, false);
            }
            return new { strictLocked = !SalesWorkspace.StrictOff(ws) };
        }

        // ===== generate =====

        public static object Generate(Workspace ws, bool noDiary, bool confirmInvalid, string fileName)
        {
            if (AppState.CurrentData == null)
                throw new ApiException("Няма заредени данни. Първо импортирайте файл.");

            int invalid = SalesGrid.CountAllInvalidCells();
            bool strict = !SalesWorkspace.StrictOff(ws);
            if (strict && invalid > 0)
                throw new ApiException(
                    "Има невалидни клетки (" + invalid + "). Строгата валидация не позволява генериране — " +
                    "коригирайте оцветените в червено клетки.", "Строга валидация");
            if (!strict && invalid > 0 && !confirmInvalid)
                return new { needsConfirm = true, invalid };

            string name = Formats.DownloadName(fileName, "export", ".txt");

            // The state the file was generated FROM is the one worth being
            // able to get back to.
            SalesImport.AutoCheckpoint(CheckpointStore.CheckpointKind.BeforeGenerate, "генериран файл: " + name);

            var content = OutputGenerator.Generate(AppState.CurrentData, AppState.ActiveClient, noDiary);
            var bytes = Formats.Cp1251.GetBytes(content);
            return new
            {
                fileName = name,
                mime = "text/plain; charset=windows-1251",
                base64 = Convert.ToBase64String(bytes),
                summary = SalesGrid.Summary(ws),
            };
        }
    }
}
