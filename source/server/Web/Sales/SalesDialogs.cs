using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    // ===== request shapes =====

    public sealed class MissingEikRowInput
    {
        public int Id { get; set; }
        public string Eik { get; set; }
        public bool Include { get; set; }
    }

    public sealed class MissingEikRequest
    {
        public List<MissingEikRowInput> Rows { get; set; }
        public bool Accept { get; set; }
    }

    public sealed class PaymentDefinitionDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public bool HasSecondStatement { get; set; }
        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }
        public string DebitAccount { get; set; }
        public string DebitSubAccount { get; set; }
        public string CreditAccount { get; set; }
        public string CreditSubAccount { get; set; }
        public string CashAccount { get; set; }
        public string CashSubAccount { get; set; }
        public string CashOperationCode { get; set; }
        public string CashOperationStr { get; set; }
        public string Keywords { get; set; }
        public bool ExactMatch { get; set; }
    }

    public sealed class DiaryPrefDto
    {
        public int Id { get; set; }
        public string DiaryKey { get; set; }
        public bool IsVisible { get; set; }
        public bool IsMain { get; set; }
        public string Info3 { get; set; }
        public int DdsVidParam { get; set; }
        public int Row5Index { get; set; }
        public int R { get; set; }
        public int G { get; set; }
        public int B { get; set; }
    }

    public sealed class ClientSettingsDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }
        public string FolderText { get; set; }
        public List<PaymentDefinitionDto> Payments { get; set; }
        public List<DiaryPrefDto> Diaries { get; set; }
        public bool DiffBaseDefaultValue { get; set; }
        public bool DiffBaseLocked { get; set; }
        public bool Has8aTreatment { get; set; }
    }

    public sealed class ColumnPrefDto
    {
        public string Key { get; set; }
        public string Header { get; set; }
        public bool Visible { get; set; }
    }

    public static class SalesDialogs
    {
        // ===== Дневник продажби — преглед (Приложение № 10) =====

        public static LedgerViewDto DiaryPreview(bool noDiary)
        {
            if (AppState.CurrentData == null || AppState.CurrentData.Items.Count == 0)
                throw new ApiException("Няма заредени данни за преглед. Първо импортирайте файл.", "Дневник продажби");

            var preview = DiaryPreviewBuilder.Build(AppState.CurrentData, AppState.ActiveClient, noDiary);
            var specs = DiaryColumns.All;

            var view = new LedgerViewDto
            {
                Title = "Дневник продажби — преглед (Приложение № 10)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\nДокументи: " + preview.Rows.Count,
                Hint = "Кликнете заглавие за сортиране. Задръжте мишката върху заглавие "
                     + "за пълното описание по Приложение № 10.",
                Columns = Ledger.Columns(specs),
            };

            foreach (var r in preview.Rows)
            {
                var row = Ledger.Row(r, specs);
                var failed = new List<string>();
                if (!r.Control9Ok) failed.Add("9");
                if (!r.Control10Ok) failed.Add("10");
                if (failed.Count > 0) row.Failed = failed;
                view.Rows.Add(row);
            }

            foreach (var spec in specs)
            {
                if (!spec.IsAmount)
                {
                    view.Totals[spec.Number] = spec.Number == "7" ? "ОБЩО:" : "";
                    continue;
                }
                decimal total = preview.Total(int.Parse(spec.Number, CultureInfo.InvariantCulture));
                view.Totals[spec.Number] = total == 0m ? "" : Ledger.Amount(total);
            }

            view.Controls.Add(Control(preview, "к.9 ", "к.11+13+14+17+19+20+21+22+23",
                                      9, DiaryPreviewRow.Col9Components, r => r.Control9Ok));
            view.Controls.Add(Control(preview, "к.10", "к.12+15+16+18",
                                      10, DiaryPreviewRow.Col10Components, r => r.Control10Ok));

            if (preview.NoDiaryMode)
                view.Warnings.Add("⚠ Режим „Без Дневник\" е включен — дневникът НЯМА да бъде записан "
                                + "във файла (колони 9–25 остават празни).");
            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма редове за преглед.");
            int credits = preview.Rows.Count(r => DocTypes.Current.IsNegativeCode(r.DocTypeCode));
            if (credits > 0)
                view.Warnings.Add("Кредитни известия: " + credits + " — отразени с отрицателен знак.");

            return view;
        }

        private static LedgerControl Control(DiaryPreview preview, string name, string formula,
                                             int subtotalColumn, int[] components,
                                             Func<DiaryPreviewRow, bool> rowOk)
        {
            decimal expected = 0m;
            foreach (var c in components) expected += preview.Total(c);
            int good = preview.Rows.Count(rowOk);
            return Ledger.Comparison(name, formula, expected, preview.Total(subtotalColumn), good, preview.Rows.Count);
        }

        // ===== Редове без ЕИК — the holding area =====

        public static object MissingEik(Workspace ws)
        {
            var store = AppState.MissingEik;
            var rows = store.Pending.Select(sc =>
            {
                string eik = (sc.CounterpartyEIK ?? "").Trim();
                return new
                {
                    id = ws.Rows.IdOf(sc),
                    eik,
                    include = !string.IsNullOrEmpty(eik),
                    docTypeStr = sc.DocTypeStr ?? "",
                    docId = sc.DocID ?? "",
                    docDate = Formats.Date(sc.DocDate),
                    counterpartyName = sc.CounterpartyName ?? "",
                    counterpartyVat = sc.CounterpartyVAT ?? "",
                    rawPaymentType = sc.RawPaymentType ?? "",
                    amountNet = Formats.Number(sc.AmountNet, "0.00"),
                    amountTax = Formats.Number(sc.AmountTax, "0.00"),
                    amountTotal = Formats.Number(sc.AmountTotal, "0.00"),
                };
            }).ToList();

            int count = rows.Count;
            string head = store.EikColumnMapped
                ? "В " + count + " реда липсва ЕИК."
                : "В маркировката не е посочена колона за ЕИК, затова и " + count + " реда са без ЕИК.";
            return new { info = head, eikColumnMapped = store.EikColumnMapped, rows };
        }

        // „Добави избраните" (accept = true) or closing the dialog (accept =
        // false). Either way, a typed-but-not-added ЕИК is kept as a DRAFT on
        // the parked row, so reopening resumes where the user stopped.
        public static object SaveMissingEik(Workspace ws, MissingEikRequest req)
        {
            var store = AppState.MissingEik;
            var inputs = req?.Rows ?? new List<MissingEikRowInput>();
            var pending = new HashSet<SourceContainer>(store.Pending, ReferenceEqualityComparer.Instance);

            var pairs = new List<(SourceContainer row, string eik, bool include)>();
            foreach (var input in inputs)
            {
                var sc = ws.Rows.Find<SourceContainer>(input.Id);
                if (sc == null || !pending.Contains(sc)) continue;
                pairs.Add((sc, (input.Eik ?? "").Trim(), input.Include));
            }

            var accepted = new List<SourceContainer>();
            if (req != null && req.Accept)
            {
                for (int i = 0; i < pairs.Count; i++)
                {
                    if (pairs[i].include && string.IsNullOrEmpty(pairs[i].eik))
                        throw new ApiException(
                            "Ред " + (i + 1) + " е отметнат, но няма ЕИК.\n\nВъведете ЕИК или махнете отметката.",
                            "Липсващ ЕИК");
                }

                var included = pairs.Where(p => p.include && !string.IsNullOrEmpty(p.eik)).ToList();
                if (included.Count == 0)
                    throw new ApiException(
                        "Нито един ред не е отметнат.\n\n" +
                        "Въведете ЕИК на редовете, които искате да добавите — отметката се поставя автоматично.",
                        "Няма включени редове");

                foreach (var p in included)
                {
                    var sc = p.row;
                    string oldEik = sc.CounterpartyEIK?.Trim();
                    string vat = sc.CounterpartyVAT?.Trim();
                    // ДДС № follows the new ЕИК only when it is blank or a copy
                    // of the row's old ЕИК — a real VAT is never clobbered.
                    bool vatMirrorsEik = string.IsNullOrEmpty(vat) ||
                                         string.Equals(vat, oldEik, StringComparison.OrdinalIgnoreCase);
                    sc.CounterpartyEIK = p.eik;
                    if (vatMirrorsEik) sc.CounterpartyVAT = p.eik;
                    accepted.Add(sc);
                }
            }

            // Drafts — OnFormClosing.
            var addedSet = new HashSet<SourceContainer>(accepted, ReferenceEqualityComparer.Instance);
            foreach (var p in pairs)
            {
                if (addedSet.Contains(p.row)) continue;
                p.row.CounterpartyEIK = p.eik;
            }

            if (accepted.Count > 0)
                store.Accept(accepted);

            return new { added = accepted.Count, state = SalesGrid.State(ws) };
        }

        // ===== clients =====

        public static object SelectClient(Workspace ws, long clientId)
        {
            var selected = AppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (selected == null) throw new ApiException("Клиентът не е намерен.");

            AppState.ActiveClient = selected;
            if (AppState.CurrentData != null)
                AppState.CurrentData.RecalculateAll();
            return SalesGrid.State(ws);
        }

        public static object AddClient(Workspace ws, string name, string eik)
        {
            name = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
                throw new ApiException("Името е задължително.", "Невалидни данни");

            var eikDigits = CoreParser.ExtractDigits(eik);
            if (string.IsNullOrWhiteSpace(eikDigits))
                throw new ApiException("ЕИК е задължителен (цифров идентификатор на фирмата).", "Невалидни данни");

            var client = new Client(name, eikDigits, "BG" + eikDigits);
            try { ClientRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис в базата: " + ex.Message, "Грешка"); }

            AppState.Clients.Add(client);
            return SelectClient(ws, client.Id);
        }

        public static ClientSettingsDto Settings()
        {
            var c = AppState.ActiveClient;
            if (c == null) throw new ApiException("Няма избран клиент.");

            decimal folder = c.FolderId;
            if (folder < CoreParser.FolderMin) folder = CoreParser.FolderMin;
            else if (folder > CoreParser.FolderMax) folder = CoreParser.FolderMax;

            return new ClientSettingsDto
            {
                Id = c.Id,
                Name = c.Name,
                Bulstat = c.Bulstat,
                VatNumber = c.VatNumber,
                FolderText = CoreParser.FormatFolder(folder, Formats.BG),
                Payments = c.PaymentDefinitions.Select(ToDto).ToList(),
                Diaries = c.DDSDiaryPreferences.Select(d => new DiaryPrefDto
                {
                    Id = d.Id,
                    DiaryKey = d.DiaryKey,
                    IsVisible = d.IsVisible,
                    IsMain = d.IsMain,
                    Info3 = d.Info3,
                    DdsVidParam = d.DDSVidParam,
                    Row5Index = d.Row5Index,
                    R = d.R, G = d.G, B = d.B,
                }).ToList(),
                DiffBaseDefaultValue = c.Preferences?.DiffBaseDefaultValue ?? false,
                DiffBaseLocked = c.Preferences?.DiffBaseLocked ?? true,
                Has8aTreatment = c.Preferences?.Has8aTreatment ?? false,
            };
        }

        public static PaymentDefinitionDto ToDto(PaymentDefinition p)
        {
            return new PaymentDefinitionDto
            {
                Id = p.Id,
                Name = p.Name,
                HasSecondStatement = p.HasSecondStatement,
                MainOperationCode = p.MainOperationCode,
                MainOperationName = p.MainOperationName,
                DebitAccount = p.DebitAccount,
                DebitSubAccount = p.DebitSubAccount,
                CreditAccount = p.CreditAccount,
                CreditSubAccount = p.CreditSubAccount,
                CashAccount = p.CashAccount,
                CashSubAccount = p.CashSubAccount,
                CashOperationCode = p.CashOperationCode,
                CashOperationStr = p.CashOperationStr,
                Keywords = p.KeywordsText,
                ExactMatch = p.ExactMatch,
            };
        }

        // „Зареди" on the copy-from strip: the SOURCE client's payment list,
        // deep-copied, for the dialog to show — nothing is saved until Запази.
        public static object CopySource(long sourceId)
        {
            var src = AppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            return new
            {
                name = src.Name,
                payments = src.PaymentDefinitions.Select(p => { var d = ToDto(new PaymentDefinition(p)); d.Id = 0; return d; }).ToList(),
            };
        }

        public static object SaveSettings(Workspace ws, ClientSettingsDto dto)
        {
            var c = AppState.ActiveClient;
            if (c == null || dto == null) throw new ApiException("Няма избран клиент.");

            // 30-char limit on the two operation names (ValidateOperationNameLengths).
            var problems = new List<string>();
            foreach (var pd in dto.Payments ?? new List<PaymentDefinitionDto>())
            {
                int mainLen = pd.MainOperationName?.Length ?? 0;
                int cashLen = pd.CashOperationStr?.Length ?? 0;
                if (mainLen > SalesGrid.OperationNameMaxLength)
                    problems.Add($"  • „{pd.Name}“ — „Име на счет. операция“: {mainLen} символа");
                if (cashLen > SalesGrid.OperationNameMaxLength)
                    problems.Add($"  • „{pd.Name}“ — „2-ра статия Име Операция“: {cashLen} символа");
            }
            if (problems.Count > 0)
                throw new ApiException(
                    $"Следните полета надвишават лимита от {SalesGrid.OperationNameMaxLength} символа:\n\n" +
                    string.Join("\n", problems) +
                    "\n\nМоля съкратете стойностите преди да запазите.",
                    "Невалидна дължина");

            decimal folder;
            if (!CoreParser.TryParseFolder(dto.FolderText, out folder))
                throw new ApiException(
                    "Счетоводната папка трябва да е число между " +
                    CoreParser.FormatFolder(CoreParser.FolderMin, Formats.BG) + " и " +
                    CoreParser.FormatFolder(CoreParser.FolderMax, Formats.BG) + ".\n\n" +
                    "Обикновено е цяло число. Ако папката Ви е с десетична част, " +
                    "въведете я с точка или запетая (напр. 2,5).",
                    "Невалидна счетоводна папка");

            c.Name = (dto.Name ?? "").Trim();
            c.Bulstat = (dto.Bulstat ?? "").Trim();
            c.VatNumber = (dto.VatNumber ?? c.VatNumber ?? "").Trim();
            c.FolderId = folder;

            // Payment definitions: the list the dialog holds becomes the list.
            var newList = new List<PaymentDefinition>();
            foreach (var pd in dto.Payments ?? new List<PaymentDefinitionDto>())
            {
                var p = new PaymentDefinition(pd.Name ?? "", new List<string>())
                {
                    Id = pd.Id,
                    HasSecondStatement = pd.HasSecondStatement,
                    MainOperationCode = pd.MainOperationCode,
                    MainOperationName = pd.MainOperationName,
                    DebitAccount = pd.DebitAccount,
                    DebitSubAccount = pd.DebitSubAccount,
                    CreditAccount = pd.CreditAccount,
                    CreditSubAccount = pd.CreditSubAccount,
                    CashAccount = pd.CashAccount,
                    CashSubAccount = pd.CashSubAccount,
                    CashOperationCode = pd.CashOperationCode,
                    CashOperationStr = pd.CashOperationStr,
                    ExactMatch = pd.ExactMatch,
                };
                p.KeywordsText = pd.Keywords ?? "";
                newList.Add(p);
            }
            c.PaymentDefinitions.RaiseListChangedEvents = false;
            c.PaymentDefinitions.Clear();
            foreach (var p in newList) c.PaymentDefinitions.Add(p);
            c.PaymentDefinitions.RaiseListChangedEvents = true;

            // Diaries are edited IN PLACE (rows hold references to these very
            // objects), matched by their immutable Id.
            if (dto.Diaries != null)
            {
                foreach (var d in c.DDSDiaryPreferences)
                {
                    var input = dto.Diaries.FirstOrDefault(x => x.Id == d.Id);
                    if (input == null) continue;
                    d.DiaryKey = input.DiaryKey ?? "";
                    d.IsVisible = input.IsVisible;
                    d.Info3 = input.Info3 ?? "";
                    d.R = Formats.Clamp(input.R);
                    d.G = Formats.Clamp(input.G);
                    d.B = Formats.Clamp(input.B);
                }
                // Exactly one IsMain (the "Главен дневник" picker).
                var mainInput = dto.Diaries.FirstOrDefault(x => x.IsMain);
                if (mainInput != null)
                    foreach (var d in c.DDSDiaryPreferences) d.IsMain = d.Id == mainInput.Id;
            }

            if (c.Preferences == null) c.Preferences = new ClientPreferences();
            c.Preferences.DiffBaseDefaultValue = dto.DiffBaseDefaultValue;
            c.Preferences.DiffBaseLocked = dto.DiffBaseLocked;
            c.Preferences.Has8aTreatment = dto.Has8aTreatment;

            try { ClientRepository.Save(c); }
            catch (Exception ex) { throw new ApiException("Грешка при запис в базата: " + ex.Message, "Грешка"); }

            if (AppState.CurrentData != null)
                AppState.CurrentData.RecalculateAll();

            return SalesGrid.State(ws);
        }

        // ===== column profile (ColumnSettingsForm) =====

        public static object Columns()
        {
            var active = AppState.ActiveClient;
            var prefs = active != null
                ? GridColumnCatalog.Reconcile(active.ColumnPreferences)
                : GridColumnCatalog.DefaultPreferences();
            return new
            {
                target = active?.Name,
                columns = ToColumnDtos(prefs),
                sources = AppState.Clients.Where(c => active == null || c.Id != active.Id)
                                          .Select(c => new { id = c.Id, name = c.Name }).ToList(),
            };
        }

        public static List<ColumnPrefDto> ToColumnDtos(IEnumerable<ColumnPreference> prefs)
        {
            var list = new List<ColumnPrefDto>();
            foreach (var p in prefs.OrderBy(p => p.OrderIndex))
            {
                var spec = GridColumnCatalog.Find(p.ColumnName);
                if (spec == null) continue;
                list.Add(new ColumnPrefDto { Key = p.ColumnName, Header = spec.HeaderText, Visible = p.IsVisible });
            }
            return list;
        }

        public static object ColumnsFrom(long sourceId)
        {
            var src = AppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            var copied = GridColumnCatalog.Reconcile(
                src.ColumnPreferences.Select(p => new ColumnPreference(p.ColumnName, p.IsVisible, p.OrderIndex)));
            return new { columns = ToColumnDtos(copied) };
        }

        public static object SaveColumns(Workspace ws, List<ColumnPrefDto> columns)
        {
            var active = AppState.ActiveClient;
            if (active == null) throw new ApiException("Няма избран клиент.");
            var prefs = new List<ColumnPreference>();
            int i = 0;
            foreach (var c in columns ?? new List<ColumnPrefDto>())
            {
                if (GridColumnCatalog.Find(c.Key) == null) continue;
                prefs.Add(new ColumnPreference(c.Key, c.Visible, i++));
            }
            active.ColumnPreferences = prefs;
            ClientRepository.Save(active);
            return SalesGrid.State(ws);
        }

        // ===== saved states (CheckpointForm) =====

        public static object Checkpoints(string module)
        {
            string m = string.IsNullOrWhiteSpace(module) ? CheckpointStore.ModuleSales : module;
            var current = AppState.ActiveClient?.Name;
            return new
            {
                modules = CheckpointStore.AllModules,
                items = CheckpointStore.List(m == "*" ? null : m).Select(c => new
                {
                    id = c.Id,
                    module = c.Module,
                    takenAt = c.TakenAt.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                    kind = c.Kind.ToString(),
                    kindLabel = KindLabel(c.Kind),
                    pinned = c.IsPinned,
                    label = string.IsNullOrWhiteSpace(c.Label) ? KindLabel(c.Kind) : c.Label,
                    client = c.ClientName,
                    otherClient = !string.IsNullOrEmpty(c.ClientName) && current != null &&
                                  !string.Equals(c.ClientName, current, StringComparison.Ordinal),
                    rows = c.RowCount,
                    source = c.ImportSource,
                }).ToList(),
            };
        }

        public static string KindLabel(CheckpointStore.CheckpointKind kind)
        {
            switch (kind)
            {
                case CheckpointStore.CheckpointKind.Manual: return "Ръчно";
                case CheckpointStore.CheckpointKind.BeforeGenerate: return "Преди генериране";
                case CheckpointStore.CheckpointKind.BeforeImport: return "Преди импорт";
                case CheckpointStore.CheckpointKind.BeforeMassSet: return "Преди масова промяна";
            }
            return kind.ToString();
        }

        public static object SaveCheckpoint(string label)
        {
            if (AppState.CurrentData == null || AppState.CurrentData.Items.Count == 0)
                throw new ApiException("Няма заредени данни за запазване.", "Запазени състояния");
            var id = CheckpointStore.Save(string.IsNullOrWhiteSpace(label) ? "Ръчно запазване" : label.Trim(),
                                          CheckpointStore.CheckpointKind.Manual, CheckpointStore.ModuleSales);
            return new { id };
        }

        // CheckpointForm.DoRestore: the browser has already confirmed (default
        // No). The current grid is saved first, so a restore is never the one
        // irreversible step; the import source and the column preset stay as
        // they are, exactly as on the desktop.
        public static object RestoreCheckpoint(Workspace ws, long id)
        {
            try
            {
                CheckpointStore.Save("преди възстановяване",
                    CheckpointStore.CheckpointKind.BeforeMassSet, CheckpointStore.ModuleSales);
            }
            catch { /* non-fatal */ }

            CheckpointStore.RestoreResult result;
            try
            {
                result = CheckpointStore.Restore(id);
            }
            catch (Exception ex)
            {
                throw new ApiException("Състоянието не беше възстановено.\n\n" + ex.Message, "Възстановяване на състояние");
            }

            // The undo journal points at the rows that were just replaced.
            ws.Undo.Clear();

            if (result.UnresolvedDiaryRows > 0)
                RequestNotices.Warning("Възстановяване на състояние",
                    "Възстановени са " + result.RowCount + " реда, но при " +
                    result.UnresolvedDiaryRows + " от тях ДДС дневникът не беше разпознат " +
                    "и остава празен.\n\nПрегледайте колоната „ДДС дневник“ преди генериране.");

            return SalesGrid.State(ws);
        }

        public static object DeleteCheckpoint(long id)
        {
            CheckpointStore.Delete(id);
            return new { ok = true };
        }

        public static object ClearCheckpoints(bool onlyAuto, string module)
        {
            int removed = CheckpointStore.Clear(onlyAuto, string.IsNullOrWhiteSpace(module) ? CheckpointStore.ModuleSales : module);
            return new { removed };
        }

        // ===== dynamic import + saved templates (DynamicImportForm / ExcelImportForm) =====

        public static object DynamicFields()
        {
            return new
            {
                fields = DynamicImportSupport.Fields(DynamicImportTargetFields.All),
                templates = LoadTemplates(),
            };
        }

        public static List<TemplateDto> LoadTemplates()
        {
            try { return ClientRepository.LoadAllTemplates().Select(DynamicImportSupport.ToDto).ToList(); }
            catch { return new List<TemplateDto>(); }
        }

        public static object SaveTemplate(TemplateDto dto, bool asNew)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                throw new ApiException("Въведете име на шаблона.", "Динамичен импорт");

            var existing = ClientRepository.LoadAllTemplates();
            string name = dto.Name.Trim();
            if (asNew || dto.Id == 0)
            {
                if (existing.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiException("Вече има шаблон с това име.", "Динамичен импорт");
                dto.Id = 0;
            }

            var t = DynamicImportSupport.FromDto(dto);
            t.Name = name;
            try { ClientRepository.SaveTemplate(t); }
            catch (Exception ex) { throw new ApiException("Грешка при запис на шаблона: " + ex.Message, "Грешка"); }

            if (!asNew && dto.Id != 0)
                RequestNotices.Info("Динамичен импорт", "Шаблонът е запазен.");
            return new { id = t.Id, templates = LoadTemplates() };
        }

        public static object DeleteTemplate(long id)
        {
            try { ClientRepository.DeleteTemplate(id); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { templates = LoadTemplates() };
        }

        // The mapped dialog's „Импорт" — and the saved-template shortcut
        // (ExcelImportForm.btnApplyTemplate), which is the same thing with the
        // stored template applied as-is.
        public static object DynamicImport(Workspace ws, UploadedFile file, TemplateDto dto, bool fromSavedTemplate)
        {
            var t = DynamicImportSupport.FromDto(dto);

            // The dialog keeps Import disabled until every mandatory field is
            // mapped; re-checked here so the rule does not live only in JS.
            if (!fromSavedTemplate)
            {
                var missing = DynamicImportTargetFields.All
                    .Where(f => f.IsMandatory && !t.Mappings.Any(m => m.TargetField == f.Key))
                    .Select(f => f.DisplayName).ToList();
                if (missing.Count > 0)
                    throw new ApiException("Не са маркирани задължителните полета: " + string.Join(", ", missing) + ".", "Динамичен импорт");
            }

            SourceContainerCollection data;
            bool vatFallback;
            try
            {
                var strategy = new ExcelDynamicImport(t);
                data = strategy.Import(file.Path);
                vatFallback = strategy.VatFromEikFallback;
            }
            catch (Exception ex)
            {
                throw new ApiException(
                    (fromSavedTemplate ? "Грешка при четене с шаблона „" + t.Name + "“: " : "Грешка при четене: ") + ex.Message,
                    "Грешка");
            }

            if (data == null || data.Count == 0)
            {
                throw new ApiException(fromSavedTemplate
                    ? "Не са прочетени редове. Провери дали файлът отговаря на шаблона (начален ред, имена/индекси на колоните)."
                    : "Не бяха прочетени редове. Проверете заглавния ред и маркировките.",
                    fromSavedTemplate ? "Шаблон" : "Динамичен импорт");
            }

            var result = SalesImport.RunDynamicImport(ws, data, t, vatFallback);
            return new { result, state = SalesGrid.State(ws) };
        }
    }
}
