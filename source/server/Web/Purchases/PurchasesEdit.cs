using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Purchases
{
    // ===== request shapes =====

    // The three padlocks of the purchases toolbar (chkLockEik,
    // chkLockPaymentType, chkLockTreatment). Locked by default.
    public sealed class PurchaseLocks
    {
        public bool Eik { get; set; } = true;
        public bool Payment { get; set; } = true;
        public bool Treatment { get; set; } = true;
    }

    public sealed class PurchaseCellWrite
    {
        public int Id { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
    }

    public sealed class PurchaseCellEditRequest
    {
        // edit = a value typed into one cell; paste / fill / clear / cut = the
        // bulk gestures, which report a tally.
        public string Op { get; set; }
        public string Label { get; set; }
        public PurchaseLocks Locks { get; set; }
        public List<PurchaseCellWrite> Writes { get; set; }
    }

    public sealed class PurchaseTarget
    {
        // all = every row (no filter active); shown = the rows a filter /
        // search leaves visible; selected = rows touched by the cell selection.
        public string Scope { get; set; }
        public List<int> RowIds { get; set; }

        public string Text { get; set; }       // папка / ЕИК / Дт сметка
        public string Sub { get; set; }        // Дт аналитичност
        public int? Index { get; set; }        // начин на плащане (position in the client's list)
        public int? TreatmentId { get; set; }  // ДДС третиране
        public string Choice { get; set; }     // БГ проверка: auto | bg | foreign
        public string Mode { get; set; }       // сч. дата: fixed | doc | auto
        public string Date { get; set; }       // сч. дата (yyyy-MM-dd)
        public bool Confirm { get; set; }      // the second call of a Yes/No question
    }

    public sealed class PurchaseSetRequest
    {
        public PurchaseLocks Locks { get; set; }
        public PurchaseTarget Target { get; set; }
    }

    // ===== the grid's typed / validated columns =====
    //
    // The desktop purchases grid wrote cells through DataGridView data binding
    // (it never got the Excel feel — Session 09-17 §9.1 lists the missing
    // PurchaseCellWriter). The web grid has the full clipboard, so this is that
    // writer: what a PurchaseRow column MEANS when a value is typed or pasted.
    // Anything not claimed here is a plain settable string.
    public sealed class PurchaseGridCellWriter : GridClipboard.IGridCellWriter
    {
        // Undo of a БГ-проверка edit on a row that had NO override must hand
        // the row back to the rule, not freeze the derived value as an override.
        public const string OriginAuto = "";

        public bool TryWrite(object rowObj, string prop, string value, GridClipboard.EditResult result)
        {
            var row = rowObj as PurchaseRow;
            if (row == null) return false;

            switch (prop)
            {
                // Same 0..99 decimal rule and the same parser as the „Задай
                // папка" setter, so the two entry points cannot disagree.
                case "FolderId":
                {
                    if (value.Trim().Length == 0) { result.SkippedInvalid++; return true; }
                    decimal folder;
                    if (!CoreParser.TryParseFolder(value, out folder)) { result.SkippedInvalid++; return true; }
                    row.FolderId = folder;
                    result.Written++;
                    return true;
                }

                // The combo validates rather than accepts: PurchaseRow's setter
                // silently ignores an unknown label, which would leave the cell
                // looking written. Resolution is the setter's own — the active
                // client's list (label, then id), then the static seed by label.
                case "TreatmentDisplay":
                {
                    string want = value.Trim();
                    if (want.Length == 0 || ResolveTreatment(want) == null) { result.SkippedInvalid++; return true; }
                    row.TreatmentDisplay = want;
                    result.Written++;
                    return true;
                }

                // A начин на плащане means its accounts: the row is re-seeded
                // from the matched definition, exactly as „Задай плащане" does
                // (btnApplyPaymentType_Click — RawPaymentType, then
                // RecalculatePayment).
                case "RawPaymentType":
                {
                    row.RawPaymentType = value;
                    row.RecalculatePayment();
                    result.Written++;
                    result.TouchedPayment = true;
                    return true;
                }

                // Through the PROPERTY: ticking 2-ра статия pulls the cash side
                // in from the client's cash-capable definition.
                case "HasSecondStatement":
                {
                    bool b;
                    if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
                    row.HasSecondStatement = b;
                    result.Written++;
                    return true;
                }

                // БГ контрагент is derived-but-overridable: True / False record
                // an override (even one agreeing with the rule — "the user
                // confirmed this"), a cleared cell hands the row back to the rule.
                case "CounterpartyIsBulgarian":
                {
                    if (value.Trim().Length == 0)
                    {
                        row.IsBulgarianOverride = null;
                        result.Written++;
                        return true;
                    }
                    bool b;
                    if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
                    row.IsBulgarianOverride = b;
                    result.Written++;
                    return true;
                }
            }

            return false;   // plain string path
        }

        public static PurchaseTreatmentDefinition ResolveTreatment(string value)
        {
            var client = PurchaseAppState.ActiveClient;
            PurchaseTreatmentDefinition def = null;
            if (client != null) def = client.FindTreatment(value);
            if (def == null && !string.IsNullOrWhiteSpace(value))
                def = PurchaseTreatments.All.Find(t => string.Equals(t.Label, value, StringComparison.OrdinalIgnoreCase));
            return def;
        }
    }

    public static class PurchasesEdit
    {
        // ===== the edit policy =====

        public static GridClipboard.EditPolicy Policy(PurchaseLocks locks)
        {
            locks = locks ?? new PurchaseLocks();
            bool treatmentByPadlock = !PurchasesGrid.TreatmentColumnLocked;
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
                        case "TreatmentDisplay":
                            return treatmentByPadlock && locks.Treatment;
                    }
                    return false;
                },
                Writer = new PurchaseGridCellWriter(),
                MaxLengths = new Dictionary<string, int>
                {
                    { "Comment", PurchasesGrid.CommentMaxLength },
                    { "MainOperationName", PurchasesGrid.OperationNameMaxLength },
                    { "CashOperationName", PurchasesGrid.OperationNameMaxLength },
                },
            };
        }

        internal static Dictionary<string, object> RowsReply(Workspace ws, IEnumerable<PurchaseRow> rows,
                                                             string message = null, bool warn = false)
        {
            var specs = PurchasesGrid.VisibleSpecs();
            return new Dictionary<string, object>
            {
                { "rows", PurchasesGrid.Rows(ws, rows.Where(r => r != null).Distinct(), specs) },
                { "message", message },
                { "warn", warn },
                { "summary", PurchasesGrid.Summary(ws) },
            };
        }

        // ===== in-grid editing =====

        public static object ApplyCells(Workspace ws, PurchaseCellEditRequest req)
        {
            if (req?.Writes == null || req.Writes.Count == 0)
                return RowsReply(ws, Enumerable.Empty<PurchaseRow>());

            string op = (req.Op ?? "edit").ToLowerInvariant();
            bool bulk = op != "edit";
            string what = string.IsNullOrWhiteSpace(req.Label) ? "промяна" : req.Label.Trim();

            var visible = new HashSet<string>(PurchasesGrid.VisibleSpecs().Select(s => s.Key), StringComparer.Ordinal);
            var policy = Policy(req.Locks);
            var result = new GridClipboard.EditResult();
            var touched = new List<PurchaseRow>();

            foreach (var w in req.Writes)
            {
                var row = ws.Rows.Find<PurchaseRow>(w.Id);
                if (row == null) continue;
                if (string.IsNullOrEmpty(w.Key) || !visible.Contains(w.Key)) { result.SkippedLocked++; continue; }

                bool hadOverride = row.CounterpartyOriginIsOverridden;
                int undoBefore = result.Undo.Count;

                GridClipboard.ApplyCell(row, w.Key, w.Value ?? string.Empty,
                                        PurchasesGrid.ColumnReadOnly(w.Key), result, policy);

                // GridClipboard journals the DERIVED bool for a row that had no
                // override; replaying that would freeze it as one.
                if (w.Key == "CounterpartyIsBulgarian" && !hadOverride && result.Undo.Count > undoBefore)
                    result.Undo[result.Undo.Count - 1].OldValue = PurchaseGridCellWriter.OriginAuto;

                touched.Add(row);
            }

            if (!bulk)
            {
                if (result.Written > 0)
                {
                    var header = PurchaseGridColumnCatalog.Find(req.Writes[0].Key)?.HeaderText ?? req.Writes[0].Key;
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

        // Undo replays the old values through the same writer; the padlocks are
        // deliberately not consulted (GridClipboard.ApplyUndo).
        public static object Undo(Workspace ws, PurchaseLocks locks)
        {
            var step = ws.Undo.Pop();
            if (step == null)
                return RowsReply(ws, Enumerable.Empty<PurchaseRow>(), "Няма какво да се върне.", true);

            var result = GridClipboard.ApplyUndo(step.Entries, Policy(locks));
            var rows = step.Entries.Select(e => e.Row as PurchaseRow).Where(r => r != null).ToList();

            string left = ws.Undo.IsEmpty ? "няма още стъпки назад" : "остават " + ws.Undo.Count;
            return RowsReply(ws, rows,
                "Върнато: " + step.What + " — " + result.Describe() + "  (" + left + ")",
                result.SkippedInvalid > 0 || result.SkippedLocked > 0);
        }

        // ===== scope (PurchaseForm.GetTargetRows + RequireTargets) =====
        //
        // „Обхват: всички" is every row — or, with a filter / search active in
        // the browser, every row currently SHOWN (the Session 09-17 §5 rule the
        // web grid follows everywhere). „Обхват: избраните" is the selection.
        private static List<PurchaseRow> Targets(Workspace ws, PurchaseTarget t)
        {
            var data = PurchaseAppState.CurrentData;
            var rows = new List<PurchaseRow>();
            if (data != null)
            {
                string scope = t?.Scope ?? "selected";
                if (scope == "all")
                {
                    rows = new List<PurchaseRow>(data.Items);
                }
                else
                {
                    var live = new HashSet<PurchaseRow>(data.Items);
                    rows = ws.Rows.FindMany<PurchaseRow>(t?.RowIds).Where(live.Contains).ToList();
                }
            }

            if (rows.Count == 0)
                throw new ApiException(
                    "Няма избрани редове. Маркирайте редове или включете „Всички редове“.",
                    "Масова промяна");
            return rows;
        }

        // ===== the toolbar setters (verbatim handler bodies) =====

        public static object SetFolder(Workspace ws, PurchaseTarget t)
        {
            decimal folder;
            if (!CoreParser.TryParseFolder(t?.Text, out folder))
                throw new ApiException("Невалидна стойност за папка.", "Масова промяна");

            var rows = Targets(ws, t);
            foreach (var r in rows) r.FolderId = folder;

            var reply = RowsReply(ws, rows);
            reply["folderText"] = CoreParser.FormatFolder(folder, Formats.BG);
            return reply;
        }

        public static object SetEik(Workspace ws, PurchaseTarget t, PurchaseLocks locks)
        {
            if (locks == null || locks.Eik)
                throw new ApiException("Блокът „ЕИК“ е заключен — отключете го с 🔒.", "Масова промяна");

            string eik = (t?.Text ?? "").Trim();
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК.", "Масова промяна");

            var rows = Targets(ws, t);
            foreach (var r in rows)
            {
                r.CounterpartyEIK = eik;
                // Keep ДДС № in step when it is blank — a blank ДДС № must never
                // survive to the file.
                if (string.IsNullOrWhiteSpace(r.CounterpartyVAT))
                    r.CounterpartyVAT = eik;
            }
            return RowsReply(ws, rows);
        }

        public static object SetPayment(Workspace ws, PurchaseTarget t, PurchaseLocks locks)
        {
            if (locks == null || locks.Payment)
                throw new ApiException("Блокът „Плащане“ е заключен — отключете го с 🔒.", "Масова промяна");

            var client = PurchaseAppState.ActiveClient;
            PurchasePaymentDefinition def = null;
            if (client != null && t?.Index != null && t.Index.Value >= 0 && t.Index.Value < client.PaymentDefinitions.Count)
                def = client.PaymentDefinitions[t.Index.Value];
            if (def == null)
                throw new ApiException(
                    "Изберете начин на плащане, преди да приложите.\n\n" +
                    "Начините на плащане се дефинират в „Настройки клиент“ → „Начини на плащане“.",
                    "Масова промяна");

            var rows = Targets(ws, t);
            foreach (var r in rows)
            {
                r.RawPaymentType = def.Name;
                r.RecalculatePayment();
            }
            return RowsReply(ws, rows);
        }

        public static object SetExpense(Workspace ws, PurchaseTarget t)
        {
            string acct = (t?.Text ?? "").Trim();
            if (acct.Length == 0)
                throw new ApiException("Въведете сметка.", "Масова промяна");

            var rows = Targets(ws, t);

            string sub = (t?.Sub ?? "").Trim();
            foreach (var r in rows)
            {
                r.ExpenseAccount = acct;
                if (sub.Length > 0) r.ExpenseSubAccount = sub;
            }
            return RowsReply(ws, rows);
        }

        // ===== БГ проверка (btnApplyOrigin_Click) =====
        public const string OriginAutoLabel = "Автоматично (по ДДС №)";
        public const string OriginBgLabel = "БГ контрагент";
        public const string OriginForeignLabel = "Чужд контрагент";

        public static object SetOrigin(Workspace ws, PurchaseTarget t)
        {
            string choice = (t?.Choice ?? "").Trim().ToLowerInvariant();
            if (choice != "auto" && choice != "bg" && choice != "foreign")
                throw new ApiException("Изберете стойност за БГ проверка.", "Задай БГ проверка");

            var rows = Targets(ws, t);

            bool? value = choice == "bg" ? true
                        : choice == "foreign" ? (bool?)false
                        : null;

            // Count the rows that actually change SIDE — not the ones that merely
            // gain an override agreeing with the rule. That is the number with a
            // consequence in the file.
            int flipped = 0;
            foreach (var r in rows)
            {
                bool before = r.CounterpartyIsBulgarian;
                bool after = value ?? PurchaseCounterpartyOrigin.IsBulgarian(r.CounterpartyVAT);
                if (before != after) flipped++;
            }

            if (value.HasValue && flipped > 0 && !(t?.Confirm ?? false))
            {
                string effect = value.Value
                    ? "ще влязат в дневника като български контрагенти"
                    : "ще излязат от дневника — за тях ще се запишат само статия 1 и 2";

                return new
                {
                    needsConfirm = true,
                    title = "Задай БГ проверка",
                    message = "Ще промените проверката за " + rows.Count + " реда, от които "
                              + flipped + " сменят страната и " + effect + ".\n\nДа продължим ли?",
                };
            }

            foreach (var r in rows) r.IsBulgarianOverride = value;
            return RowsReply(ws, rows);
        }

        // ===== Счетоводна дата (btnApplyAccDate_Click) =====
        public static object SetAccountingDate(Workspace ws, PurchaseTarget t)
        {
            string mode = (t?.Mode ?? "").Trim().ToLowerInvariant();
            if (mode != "fixed" && mode != "doc" && mode != "auto")
                throw new ApiException("Изберете режим.", "Счетоводна дата");

            DateTime? wanted = null;
            if (mode == "fixed")
            {
                wanted = Formats.ParseIsoDate(t?.Date);
                if (wanted == null) throw new ApiException("Изберете дата.", "Счетоводна дата");
            }

            var rows = Targets(ws, t);

            if (mode == "auto")
            {
                foreach (var r in rows) r.SetAccountingDate(null);
                return RowsReply(ws, rows);
            }

            if (mode == "doc")
            {
                // Every row gets its OWN document's date — the derivation
                // frozen, not one date pushed over the batch.
                int undated = 0;
                foreach (var r in rows)
                {
                    if (r.DocDate == null) { undated++; continue; }
                    r.SetAccountingDate(r.DocDate);
                }

                if (undated > 0)
                    RequestNotices.Info("Счетоводна дата",
                        undated + " ред(а) нямат четима дата на документа и остават без счетоводна дата.");
                return RowsReply(ws, rows);
            }

            // ONE date over the whole selection; rows whose document is LATER
            // are pushed forward to their own document date, and the count is
            // reported because a clamped row lands in a different ДДС period.
            DateTime date = wanted.Value.Date;
            int clamped = 0;
            foreach (var r in rows)
                if (r.SetAccountingDate(date)) clamped++;

            if (clamped > 0)
                RequestNotices.Info("Счетоводна дата",
                    clamped + " от " + rows.Count + " реда са с дата на документа СЛЕД "
                    + date.ToString("dd.MM.yyyy") + ".\n\n"
                    + "За тях счетоводната дата е тяхната собствена дата на документа — счетоводна дата "
                    + "преди документа не е валидна.");
            return RowsReply(ws, rows);
        }

        // ===== ДДС третиране (btnApplyTreatment_Click) =====
        public static object SetTreatment(Workspace ws, PurchaseTarget t, PurchaseLocks locks)
        {
            if (locks == null || locks.Treatment)
                throw new ApiException("Блокът „ДДС третиране“ е заключен — отключете го с 🔒.", "Масова промяна");

            var client = PurchaseAppState.ActiveClient;
            var source = client != null && client.Treatments != null
                ? client.Treatments.Where(x => x.IsVisible)
                : PurchaseTreatments.All.AsEnumerable();
            var def = t?.TreatmentId == null ? null : source.FirstOrDefault(x => x.Id == t.TreatmentId.Value);
            if (def == null)
                throw new ApiException("Изберете ДДС третиране.", "Масова промяна");

            var rows = Targets(ws, t);
            foreach (var r in rows) r.SetTreatment(def);
            return RowsReply(ws, rows);
        }

        // ===== „Запомни" (btnRememberSupplier_Click) =====
        //
        // Pushes the target rows' suppliers into the client's „Третиране по
        // доставчик" dictionary, keyed on ЕИК (or ДДС № when there is no ЕИК),
        // with whatever treatment each row shows right now. A supplier appearing
        // twice with two different treatments is a conflict, reported rather than
        // resolved last-one-wins. Persists straight away — hence the question.
        public static object RememberSuppliers(Workspace ws, PurchaseTarget t, PurchaseLocks locks)
        {
            if (locks == null || locks.Treatment)
                throw new ApiException("Блокът „ДДС третиране“ е заключен — отключете го с 🔒.", "Масова промяна");

            var client = PurchaseAppState.ActiveClient;
            if (client == null) throw new ApiException("Няма избран клиент.");

            var rows = Targets(ws, t);

            var chosen = new Dictionary<string, PurchaseRow>(StringComparer.Ordinal);
            var order = new List<string>();
            var conflicts = new List<string>();
            int unkeyed = 0;

            foreach (var r in rows)
            {
                if (r.Treatment == null) continue;

                string raw = !string.IsNullOrWhiteSpace(r.CounterpartyEIK)
                    ? r.CounterpartyEIK : r.CounterpartyVAT;
                string key = PurchaseSupplierTreatment.Normalize(raw);
                if (key == null) { unkeyed++; continue; }

                PurchaseRow first;
                if (!chosen.TryGetValue(key, out first)) { chosen[key] = r; order.Add(key); continue; }

                if (first.Treatment != null && first.Treatment.Id != r.Treatment.Id
                    && !conflicts.Contains(raw))
                {
                    conflicts.Add(raw);
                }
            }

            if (conflicts.Count > 0)
                throw new ApiException(
                    "Един и същ доставчик е с различно ДДС третиране в избраните редове:\n    "
                    + string.Join("\n    ", conflicts)
                    + "\n\nРечникът пази по едно третиране на доставчик. Изравнете редовете "
                    + "или ги запомнете поотделно.",
                    "Запомни доставчиците");

            if (chosen.Count == 0)
            {
                RequestNotices.Info("Запомни доставчиците",
                    "Няма редове с ЕИК или ДДС №, по които доставчикът да се запомни.");
                return RowsReply(ws, Enumerable.Empty<PurchaseRow>());
            }

            if (!(t?.Confirm ?? false))
                return new
                {
                    needsConfirm = true,
                    title = "Запомни доставчиците",
                    message = "Да се запомни ли ДДС третирането на " + chosen.Count
                              + " доставчика за клиент „" + client.Name + "“?\n"
                              + "При следващ импорт техните редове ще получат това третиране автоматично.",
                };

            int written = 0;
            foreach (var key in order)
            {
                var r = chosen[key];
                if (client.RememberSupplierTreatment(r.CounterpartyEIK, r.CounterpartyVAT, r.CounterpartyName, r.Treatment))
                    written++;
            }

            try { PurchaseRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            string note = "Запомнени " + written + " доставчика.";
            if (unkeyed > 0)
                note += "\nПропуснати " + unkeyed + " реда без ЕИК и без ДДС №.";
            RequestNotices.Info("Запомни доставчиците", note);
            return RowsReply(ws, Enumerable.Empty<PurchaseRow>());
        }

        // ===== Изтрий избраните (btnDeleteSelected_Click) =====
        // Selection only — never the scope toggle. The browser confirms
        // (default No) before calling.
        public static object DeleteRows(Workspace ws, List<int> ids)
        {
            var data = PurchaseAppState.CurrentData;
            var live = data == null ? new HashSet<PurchaseRow>() : new HashSet<PurchaseRow>(data.Items);
            var rows = ws.Rows.FindMany<PurchaseRow>(ids).Where(live.Contains).ToList();
            if (rows.Count == 0)
                throw new ApiException("Няма избрани редове.", "Изтриване");

            foreach (var r in rows) data.Items.Remove(r);
            return new
            {
                removed = rows.Select(r => ws.Rows.IdOf(r)).ToList(),
                summary = PurchasesGrid.Summary(ws),
            };
        }

        // Refresh — recalculate (re-seeds every accounting field from the
        // client's dictionary) and rebind (btnRefresh_Click).
        public static object Refresh(Workspace ws)
        {
            if (PurchaseAppState.CurrentData != null)
                PurchaseAppState.CurrentData.RecalculateAll();
            return PurchasesGrid.State(ws);
        }

        public static object SetStrict(Workspace ws, bool on)
        {
            PurchasesWorkspace.SetStrict(ws, on);
            return new { strict = PurchasesWorkspace.Strict(ws), summary = PurchasesGrid.Summary(ws) };
        }

        // ===== Generate (btnGenerate_Click) =====
        public static object Generate(Workspace ws, string fileName)
        {
            var client = PurchaseAppState.ActiveClient;
            var data = PurchaseAppState.CurrentData;

            if (client == null || data == null || data.Count == 0)
                throw new ApiException("Няма заредени редове.", "Генериране");

            if (PurchasesWorkspace.Strict(ws) && PurchasesGrid.CountAllInvalidCells() > 0)
                throw new ApiException(
                    "Има невалидни клетки. Коригирайте ги или изключете строгата проверка.",
                    "Генериране");

            string content = PurchaseOutputGenerator.Generate(data, client);

            string suggested = PurchasesGrid.SuggestFileName(client);
            string name = Formats.DownloadName(fileName, suggested.Substring(0, suggested.Length - 4), ".txt");

            // ANSI Windows-1251, NOT UTF-8 — BMScety needs CP1251 for Cyrillic.
            var bytes = Formats.Cp1251.GetBytes(content);

            RequestNotices.Info("Генериране",
                "Готово — " + data.DistinctDocumentCount + " документа от " + data.Count + " реда.");

            return new
            {
                fileName = name,
                mime = "text/plain; charset=windows-1251",
                base64 = Convert.ToBase64String(bytes),
                summary = PurchasesGrid.Summary(ws),
            };
        }
    }
}
