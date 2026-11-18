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
    // ===== request / transfer shapes =====

    public sealed class ForeignTemplateSaveRequest { public TemplateDto Template { get; set; } public bool AsNew { get; set; } }
    public sealed class ForeignDynamicRunRequest { public string Token { get; set; } public TemplateDto Template { get; set; } }
    public sealed class ForeignClientIdRequest { public long ClientId { get; set; } }

    public sealed class ForeignAddClientRequest
    {
        public string Name { get; set; }
        public string Eik { get; set; }
        public string Folder { get; set; }
        public long? PurchaseSourceId { get; set; }
        public long? ProtocolSourceId { get; set; }
    }

    public sealed class ForeignColumnDto
    {
        public string Key { get; set; }
        public string Header { get; set; }
        public bool Visible { get; set; }
    }

    public sealed class ForeignColumnsRequest { public List<ForeignColumnDto> Columns { get; set; } }

    // „Покупки · Плащания" — PurchaseClientSettingsForm.gridPayments.
    public sealed class ForeignPaymentDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public bool HasSecondStatement { get; set; }
        public string MainOperationCode { get; set; }
        public string MainOperationName { get; set; }
        public string ExpenseAccount { get; set; }
        public string ExpenseSubAccount { get; set; }
        public string PayableAccount { get; set; }
        public string PayableSubAccount { get; set; }
        public string CashAccount { get; set; }
        public string CashSubAccount { get; set; }
        public string CashOperationCode { get; set; }
        public string CashOperationName { get; set; }

        // Legacy round-trip only (no longer read by the matcher, not shown).
        public string Keywords { get; set; }
        public bool ExactMatch { get; set; }
    }

    // „Покупки · ДДС третирания" — gridTreatments. The outcome columns are
    // informational; only Label / IsVisible / IsDefault are edited.
    public sealed class ForeignTreatmentDto
    {
        public int Id { get; set; }
        public string Label { get; set; }
        public bool IsVisible { get; set; }
        public bool IsDefault { get; set; }
        public string DdsVid { get; set; }
        public int DiaryIndex { get; set; }
        public string K8a { get; set; }
    }

    // „Покупки · По доставчик" — gridSuppliers.
    public sealed class ForeignSupplierDto
    {
        public long Id { get; set; }
        public string SupplierKey { get; set; }
        public string SupplierName { get; set; }
        public int TreatmentId { get; set; }
    }

    // „Протоколи · Основания" — gridGrounds (the six-column rule-set table).
    public sealed class ForeignGroundDto
    {
        public long Id { get; set; }
        public int SeedId { get; set; }
        public string Marker { get; set; }
        public string OperationCode { get; set; }
        public string LedgerNameSales { get; set; }
        public string LedgerNamePurchases { get; set; }
        public string SalesDiaryKey { get; set; }
        public int PurchaseTreatmentId { get; set; }
        public int R { get; set; } = 255;
        public int G { get; set; } = 255;
        public int B { get; set; } = 255;
        public bool Verified { get; set; }
    }

    public sealed class ForeignSettingsDto
    {
        // ===== Клиент =====
        public long Id { get; set; }
        public string Name { get; set; }
        public string Eik { get; set; }
        public string Vat { get; set; }
        public string FolderText { get; set; }

        // ===== Файлове и архив =====
        public bool EmitPurchases { get; set; }
        public bool EmitProtocols { get; set; }
        public bool ArchiveOnGenerate { get; set; }

        // ===== Покупки =====
        public List<ForeignPaymentDto> Payments { get; set; }
        public List<ForeignTreatmentDto> Treatments { get; set; }
        public List<ForeignSupplierDto> Suppliers { get; set; }
        public bool IncludeQuantities { get; set; }
        public bool EqualizeRow2 { get; set; }
        public bool AccountingDateEqualsDocDate { get; set; }
        public bool TreatmentLocked { get; set; }
        public bool InferTreatmentFromAmounts { get; set; }
        public bool ForeignHeaderOnly { get; set; }

        // ===== Протоколи =====
        public List<ForeignGroundDto> Grounds { get; set; }
        public string TaxDebitAccount { get; set; }
        public string TaxCreditAccount { get; set; }
        public string NoCreditDebitAccount { get; set; }
        public string CommentPrefix { get; set; }
        public bool CommentIncludeDate { get; set; }
        public string VatRateText { get; set; }
        public int OutputVersion { get; set; }
        public bool AutoAdvanceNumbering { get; set; }
    }

    public static class ForeignDialogs
    {
        private static ForeignClient Client { get { return ForeignAppState.ActiveClient; } }
        private static ForeignRowCollection Data { get { return ForeignAppState.CurrentData; } }

        // ===================================================================
        // ===== Динамичен импорт (ForeignDynamicImportForm + btnImport_Click)
        // ===================================================================

        public static object DynamicFields()
        {
            return new
            {
                fields = DynamicImportSupport.Fields(ForeignDynamicTargetFields.All),
                templates = LoadTemplates(),
            };
        }

        public static List<TemplateDto> LoadTemplates()
        {
            try { return ForeignRepository.LoadAllTemplates().Select(DynamicImportSupport.ToDto).ToList(); }
            catch (Exception ex)
            {
                RequestNotices.Error("Грешка", "Грешка при четене на шаблоните: " + ex.Message);
                return new List<TemplateDto>();
            }
        }

        // btnSaveTemplate_Click / btnSaveAsTemplate_Click — a SEPARATE store
        // (ForeignImportTemplates), so these mappings never reach another
        // module's dropdown.
        public static object SaveTemplate(TemplateDto dto, bool asNew)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                throw new ApiException("Въведете име на шаблона.", "Динамичен импорт (Чуждестранни)");

            string name = dto.Name.Trim();
            if (asNew || dto.Id == 0)
            {
                // The table's Name is UNIQUE; say so instead of surfacing the
                // constraint violation.
                if (ForeignRepository.LoadAllTemplates().Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiException("Вече има шаблон с това име.", "Динамичен импорт (Чуждестранни)");
                dto.Id = 0;
            }

            var t = DynamicImportSupport.FromDto(dto);
            t.Name = name;
            try { ForeignRepository.SaveTemplate(t); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            return new { id = t.Id, templates = LoadTemplates() };
        }

        public static object DeleteTemplate(long id)
        {
            try { ForeignRepository.DeleteTemplate(id); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { templates = LoadTemplates() };
        }

        // The dialog's „Импорт" (ForeignDynamicImportForm.btnImport_Click) and
        // then the form's (ForeignForm.btnImport_Click), in the desktop's order —
        // including the RecalculateAll the dialog runs before handing the data
        // over and the second one the form runs after binding it.
        public static object DynamicImport(Workspace ws, UploadedFile file, TemplateDto dto)
        {
            if (Client == null)
            {
                RequestNotices.Info("Импорт", "Първо изберете клиент.");
                return new { imported = false };
            }

            var t = DynamicImportSupport.FromDto(dto);

            // The dialog keeps Импорт disabled until every mandatory field is
            // mapped (UpdateImportEnabled); re-checked here.
            var missing = ForeignDynamicTargetFields.All
                .Where(f => f.IsMandatory && !t.Mappings.Any(m => m.TargetField == f.Key))
                .Select(f => f.DisplayName).ToList();
            if (missing.Count > 0)
                throw new ApiException("Не са маркирани задължителните полета: " + string.Join(", ", missing) + ".",
                    "Динамичен импорт (Чуждестранни)");

            // ===== ForeignDynamicImportForm.btnImport_Click =====
            var strategy = new ForeignExcelDynamicImport(t);
            var data = strategy.Import(file.Path);

            if (data == null || data.Count == 0)
                throw new ApiException("Не бяха прочетени редове. Проверете заглавния ред и маркировките.",
                    "Динамичен импорт (Чуждестранни)");

            // Seed BOTH halves from the client's settings.
            data.RecalculateAll(ForeignAppState.ActiveClient);

            // ===== ForeignForm.btnImport_Click =====
            int dropped = data.RemoveInvalidRows();

            ForeignAppState.CurrentData = data;
            ForeignAppState.CurrentTemplate = t;
            ForeignAppState.VatFromEikFallback = strategy.VatFromEikFallback;
            ForeignAppState.RefreshProjections();

            // The undo journal points at the rows that were just discarded.
            ws.Undo.Clear();

            // Seed everything from the client FIRST, so a parked document already
            // carries its третиране, основание and dates.
            data.RecalculateAll(Client);

            // Then divert the unidentifiable documents into the временна таблица —
            // BEFORE numbering, so a parked row burns no протокол number.
            bool eikMapped = ForeignDynamicTargetFields.Maps(t, ForeignDynamicTargetFields.SupplierEIK);
            ForeignAppState.MissingEik.Capture(data, Client, eikMapped);
            int parked = ForeignAppState.MissingEik.Count;

            data.Renumber(Client);

            // A fresh import gets the standard column preset for the columns the
            // template actually mapped.
            Client.ColumnPreferences = ForeignGridColumnCatalog.BuildDynamicPreset(t);
            ForeignGrid.PersistClient();

            WarnAfterImport(dropped, parked, data);

            return new
            {
                imported = true,
                // Everything landed in the holding area — open the review dialog.
                openMissingEik = data.Count == 0 && parked > 0,
                state = ForeignGrid.State(ws),
            };
        }

        // ForeignForm.WarnAfterImport
        private static void WarnAfterImport(int dropped, int parked, ForeignRowCollection data)
        {
            var nl = Environment.NewLine;
            var sb = new StringBuilder();
            sb.Append("Заредени " + data.Count + " документа.").Append(nl);
            sb.Append(nl);
            sb.Append("→ Разходи:   " + data.PurchaseDocumentCount + " документа").Append(nl);
            sb.Append("→ Протоколи: " + data.ProtocolCount + " протокола").Append(nl);

            if (data.BulgarianCount > 0)
            {
                sb.Append(nl);
                sb.Append(data.BulgarianCount + " документа са с БЪЛГАРСКИ контрагент. Те влизат "
                    + "в разходите с всичките си редове, но за тях НЕ се издава протокол — "
                    + "българският доставчик си начислява ДДС сам.").Append(nl);
            }

            if (dropped > 0)
            {
                sb.Append(nl);
                sb.Append(dropped + " реда бяха пропуснати (междинни суми, празни редове).").Append(nl);
            }

            if (parked > 0)
            {
                sb.Append(nl);
                sb.Append("⚠ " + parked + " документа са без ЕИК И без ДДС № и са задържани "
                    + "във временната таблица — те НЕ са в таблицата и няма да влязат в "
                    + "нито един от двата файла.").Append(nl);
                sb.Append("Отворете „Редове без ЕИК“, за да ги допълните или изтриете.").Append(nl);
            }

            if (data.UnclassifiedCount > 0)
            {
                sb.Append(nl);
                sb.Append("⚠ " + data.UnclassifiedCount + " чужди документа са БЕЗ разпознато основание "
                    + "(маркерът не съвпадна с нищо). Те са оцветени в таблицата и спират генерирането — "
                    + "задайте маркер от лентата или в клетката.").Append(nl);
            }

            if (data.DuplicateKeyCount > 0)
            {
                sb.Append(nl);
                sb.Append("⚠ " + data.DuplicateKeyCount + " документа повтарят вече срещнат "
                    + "(№ документ + ЕИК). В разходите те ще се слеят в един документ — проверете номерата.").Append(nl);
            }

            // The ЕИК → ДДС № fallback is the one warning that can silently empty
            // the протоколи file, so it is stated in those terms.
            if (ForeignAppState.VatFromEikFallback)
            {
                sb.Append(nl);
                sb.Append("⚠ За част от редовете ДДС № беше взет от ЕИК (колоната „ДДС №“ не е "
                    + "маркирана или е празна).").Append(nl);
                sb.Append("Такава стойност се разчита като БЪЛГАРСКА, което означава по-малко "
                    + "протоколи от очакваното. Проверете колоната „БГ контрагент“.").Append(nl);
            }

            RequestNotices.Info("Импорт", sb.ToString().TrimEnd());
        }

        // ===================================================================
        // ===== Клиенти
        // ===================================================================

        // cmbClient_SelectedIndexChanged — re-seed both halves from the NEW
        // client's dictionaries (grid edits are discarded, as on every module).
        public static object SelectClient(Workspace ws, long clientId)
        {
            var client = ForeignAppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (client == null) throw new ApiException("Клиентът не е намерен.");

            ForeignAppState.ActiveClient = client;
            ForeignAppState.Attach(client);

            if (Data != null) Data.RecalculateAll(client);
            return ForeignGrid.State(ws);
        }

        // AddForeignClientForm.LoadCopySources — empty (and the picker disabled)
        // when that module has never been opened: its tables do not exist and
        // this dialog does not create them just to offer a dropdown.
        public static object CopySources()
        {
            return new
            {
                purchases = SafeLoad(true).Select(s => new { id = s.Id, name = s.Name }).ToList(),
                protocols = SafeLoad(false).Select(s => new { id = s.Id, name = s.Name }).ToList(),
            };
        }

        private static List<ForeignRepository.CopySource> SafeLoad(bool purchases)
        {
            try
            {
                return purchases
                    ? ForeignRepository.LoadPurchaseCopySources()
                    : ForeignRepository.LoadProtocolCopySources();
            }
            catch
            {
                // A missing or unreadable sibling module must not stop a client
                // being created — it only means there is nothing to copy.
                return new List<ForeignRepository.CopySource>();
            }
        }

        // AddForeignClientForm.btnOk_Click, then ForeignForm.btnAddClient_Click
        // (add to the list and select it).
        public static object AddClient(Workspace ws, ForeignAddClientRequest req)
        {
            string name = (req?.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име (етикет) на клиента.", "Нов клиент");

            string eik = CoreParser.ExtractDigits(req?.Eik ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК (само цифри).", "Нов клиент");

            // Duplicate guard on ЕИК — it becomes the BULSTAT header line of BOTH
            // generated files.
            foreach (var c in ForeignAppState.Clients)
                if (string.Equals(CoreParser.ExtractDigits(c.Bulstat), eik, StringComparison.Ordinal))
                    throw new ApiException("Вече съществува клиент с този ЕИК: " + c.Name, "Нов клиент");

            decimal folder;
            if (!CoreParser.TryParseFolder(req?.Folder, out folder))
                folder = 0m;

            var client = new ForeignClient(name, eik, "BG" + eik) { FolderId = folder };

            if (req?.PurchaseSourceId != null)
            {
                try
                {
                    var src = ForeignRepository.LoadPurchaseSource(req.PurchaseSourceId.Value);
                    if (src != null) client.CopyPurchaseSettingsFrom(src);
                }
                catch (Exception ex)
                {
                    RequestNotices.Warning("Копиране",
                        "Настройките за разходи не бяха копирани: " + ex.Message
                        + Environment.NewLine + Environment.NewLine
                        + "Клиентът ще бъде създаден с празни настройки за разходи.");
                }
            }

            if (req?.ProtocolSourceId != null)
            {
                try
                {
                    var src = ForeignRepository.LoadProtocolSource(req.ProtocolSourceId.Value);
                    if (src != null) client.CopyProtocolSettingsFrom(src);
                }
                catch (Exception ex)
                {
                    RequestNotices.Warning("Копиране",
                        "Настройките за протоколи не бяха копирани: " + ex.Message
                        + Environment.NewLine + Environment.NewLine
                        + "Клиентът ще бъде създаден с празни настройки за протоколи.");
                }
            }

            client.FolderId = folder;
            client.SyncIdentity();

            try { ForeignRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            ForeignAppState.Clients.Add(client);
            return SelectClient(ws, client.Id);
        }

        // ForeignClientSettingsForm.btnDeleteClient_Click, then
        // ForeignForm.DropDeletedClient. The browser asks the (default-No)
        // question first; the archive cascades with the client.
        public static object DeleteClient(Workspace ws)
        {
            var client = Client;
            if (client == null) throw new ApiException("Няма избран клиент.");

            if (ForeignAppState.Clients.Count <= 1)
                throw new ApiException("Трябва да остане поне един клиент.", "Изтриване");

            try { ForeignRepository.Delete(client); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }

            ForeignAppState.Clients.Remove(client);
            ForeignAppState.ActiveClient = ForeignAppState.Clients.Count > 0 ? ForeignAppState.Clients[0] : null;

            // The loaded batch belonged to the deleted client.
            ForeignAppState.CurrentData = new ForeignRowCollection();
            ForeignAppState.CurrentTemplate = null;
            ForeignAppState.MissingEik.Reset();
            ForeignAppState.RefreshProjections();
            ws.Undo.Clear();

            if (ForeignAppState.ActiveClient != null)
                ForeignAppState.Attach(ForeignAppState.ActiveClient);

            return ForeignGrid.State(ws);
        }

        // ===================================================================
        // ===== Настройки (ForeignClientSettingsForm — all eight tabs)
        // ===================================================================

        public static object Settings()
        {
            var c = Client;
            if (c == null) throw new ApiException("Няма избран клиент.");
            if (c.Preferences == null) c.Preferences = new ForeignPreferences();

            var pc = c.Purchases;
            var pp = pc.Preferences ?? new PurchasePreferences();
            var rc = c.Protocols;
            var rp = rc.Preferences ?? new ProtocolPreferences();
            var mp = c.Preferences;

            var dto = new ForeignSettingsDto
            {
                Id = c.Id,
                Name = c.Name,
                Eik = CoreParser.ExtractDigits(c.Bulstat),
                Vat = c.VatNumber,
                FolderText = CoreParser.FormatFolder(c.FolderId, Formats.BG),

                EmitPurchases = mp.EmitPurchases,
                EmitProtocols = mp.EmitProtocols,
                ArchiveOnGenerate = mp.ArchiveOnGenerate,

                Payments = pc.PaymentDefinitions.Where(d => d != null).Select(d => new ForeignPaymentDto
                {
                    Id = d.Id,
                    Name = d.Name,
                    HasSecondStatement = d.HasSecondStatement,
                    MainOperationCode = d.MainOperationCode,
                    MainOperationName = d.MainOperationName,
                    ExpenseAccount = d.ExpenseAccount,
                    ExpenseSubAccount = d.ExpenseSubAccount,
                    PayableAccount = d.PayableAccount,
                    PayableSubAccount = d.PayableSubAccount,
                    CashAccount = d.CashAccount,
                    CashSubAccount = d.CashSubAccount,
                    CashOperationCode = d.CashOperationCode,
                    CashOperationName = d.CashOperationName,
                    Keywords = d.KeywordsText,
                    ExactMatch = d.ExactMatch,
                }).ToList(),

                Treatments = pc.Treatments.Select(t => new ForeignTreatmentDto
                {
                    Id = t.Id,
                    Label = t.Label,
                    IsVisible = t.IsVisible,
                    IsDefault = t.IsDefault,
                    DdsVid = t.DdsVid,
                    DiaryIndex = t.DiaryIndex,
                    K8a = t.K8a,
                }).ToList(),

                Suppliers = pc.SupplierTreatments.Where(s => s != null).Select(s => new ForeignSupplierDto
                {
                    Id = s.Id,
                    SupplierKey = s.SupplierKey,
                    SupplierName = s.SupplierName,
                    TreatmentId = s.TreatmentId,
                }).ToList(),

                IncludeQuantities = pp.IncludeQuantities,
                EqualizeRow2 = pp.EqualizeRow2,
                AccountingDateEqualsDocDate = pp.AccountingDateEqualsDocDate,
                TreatmentLocked = pp.TreatmentLocked,
                InferTreatmentFromAmounts = pp.InferTreatmentFromAmounts,
                ForeignHeaderOnly = pp.ForeignHeaderOnly,

                Grounds = rc.MarkerPresets.Where(p => p != null).Select(p => new ForeignGroundDto
                {
                    Id = p.Id,
                    SeedId = p.SeedId,
                    Marker = p.Marker,
                    OperationCode = p.OperationCode,
                    LedgerNameSales = p.LedgerNameSales,
                    LedgerNamePurchases = p.LedgerNamePurchases,
                    SalesDiaryKey = p.SalesDiaryKey ?? "",
                    PurchaseTreatmentId = p.PurchaseTreatmentId,
                    R = p.R, G = p.G, B = p.B,
                    Verified = p.Verified,
                }).ToList(),

                TaxDebitAccount = rp.TaxDebitAccount,
                TaxCreditAccount = rp.TaxCreditAccount,
                NoCreditDebitAccount = rp.NoCreditDebitAccount,
                CommentPrefix = rp.CommentPrefix,
                CommentIncludeDate = rp.CommentIncludeDate,
                VatRateText = rp.DefaultVatRate.ToString("0.##", CultureInfo.InvariantCulture),
                OutputVersion = rp.OutputVersion == ProtocolPreferences.OutputVersionV3
                    ? ProtocolPreferences.OutputVersionV3 : ProtocolPreferences.OutputVersionV2,
                AutoAdvanceNumbering = rp.AutoAdvanceNumbering,
            };

            // ProtocolClientSettingsForm.BindGrounds — the two dropdowns.
            var diaryChoices = new List<object> { new { value = "", text = "(по подразбиране)" } };
            foreach (var d in DDSDiaryDefinitions.All)
            {
                if (string.IsNullOrWhiteSpace(d.DiaryKey)) continue;
                string cols = d.AmtTaxCol > 0
                    ? "к." + d.AmtBaseCol + " / к." + d.AmtTaxCol
                    : "к." + d.AmtBaseCol;
                diaryChoices.Add(new { value = d.DiaryKey, text = d.DiaryKey + "   (" + cols + ")" });
            }

            var groundTreatments = new List<object>
            {
                new { value = ProtocolMarkerPreset.PurchaseAuto, text = ProtocolMarkerPreset.AutoCaption },
            };
            foreach (var t in PurchaseTreatments.All)
                groundTreatments.Add(new { value = t.Id, text = t.Label });

            return new
            {
                settings = dto,
                diaryChoices,
                groundTreatments,
                // gridSuppliers' combo binds a snapshot of the client's own list.
                supplierTreatments = pc.Treatments.Select(t => new { value = t.Id, text = t.Label }).ToList(),
                defaultTreatmentId = pc.DefaultTreatment.Id,
                groundDefaults = new
                {
                    operationCode = ProtocolMarkerPresets.DefaultOperationCode,
                    ledgerName = ProtocolMarkerPresets.DefaultLedgerName,
                },
                lastExportFolder = mp.LastExportFolder,
                clientCount = ForeignAppState.Clients.Count,
            };
        }

        // ForeignClientSettingsForm.btnOk_Click. Every check runs BEFORE anything
        // is written, in the desktop's order (покупки → протоколи → identity →
        // module), so a refused save leaves the client exactly as it was.
        public static object SaveSettings(Workspace ws, ForeignSettingsDto dto)
        {
            var c = Client;
            if (c == null || dto == null) throw new ApiException("Няма избран клиент.");

            var payments = dto.Payments ?? new List<ForeignPaymentDto>();
            var nl = Environment.NewLine;

            // ===== PurchaseClientSettingsForm.CommitChanges(includeIdentity: false) =====
            var problems = new List<string>();
            foreach (var pd in payments)
            {
                int mainLen = pd.MainOperationName == null ? 0 : pd.MainOperationName.Length;
                int cashLen = pd.CashOperationName == null ? 0 : pd.CashOperationName.Length;
                if (mainLen > ForeignGrid.OperationNameMaxLength)
                    problems.Add("  • „" + pd.Name + "“ — „Име на счет. операция“: " + mainLen + " символа");
                if (cashLen > ForeignGrid.OperationNameMaxLength)
                    problems.Add("  • „" + pd.Name + "“ — „2-ра статия Име Операция“: " + cashLen + " символа");
            }
            if (problems.Count > 0)
                throw new ApiException(
                    "Следните полета надвишават лимита от " + ForeignGrid.OperationNameMaxLength + " символа:" + nl + nl
                    + string.Join(nl, problems) + nl + nl
                    + "Моля съкратете стойностите преди да запазите.",
                    "Невалидна дължина");

            // ForeignSupplierTreatments is UNIQUE on (ClientId, SupplierKey):
            // say which key repeats rather than surfacing the constraint.
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in dto.Suppliers ?? new List<ForeignSupplierDto>())
            {
                if (string.IsNullOrWhiteSpace(s.SupplierKey)) continue;
                if (!seenKeys.Add(s.SupplierKey))
                    throw new ApiException("Ключът „" + s.SupplierKey + "“ се повтаря в „Разходи · По доставчик“.",
                        "Настройки");
            }

            // ===== ProtocolClientSettingsForm.CommitChanges(includeIdentity: false) =====
            if (string.IsNullOrWhiteSpace(dto.TaxDebitAccount) || string.IsNullOrWhiteSpace(dto.TaxCreditAccount))
                throw new ApiException(
                    "Дт и Кт сметките за данъка са задължителни — статия 2 се състои само от тях.",
                    "Настройки");

            decimal rate;
            if (!decimal.TryParse((dto.VatRateText ?? "").Replace(',', '.'),
                    NumberStyles.Any, CultureInfo.InvariantCulture, out rate)
                || rate <= 0m || rate > 100m)
                throw new ApiException("Невалидна ставка. Въведете число между 0 и 100.", "Настройки");

            // ===== SaveIdentityTab =====
            string name = (dto.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име (етикет) на клиента.", "Настройки");

            string eik = CoreParser.ExtractDigits(dto.Eik ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК (само цифри).", "Настройки");

            decimal folder;
            if (!CoreParser.TryParseFolder(dto.FolderText, out folder))
                throw new ApiException("Невалидна счетоводна папка.", "Настройки");

            if (!dto.EmitPurchases && !dto.EmitProtocols)
                throw new ApiException(
                    "Изключени са и двата изхода — нищо няма да се генерира. Включете поне единия.",
                    "Настройки");

            // ===== write-back =====
            var pc = c.Purchases;

            // Начини на плащане: the list the dialog holds becomes the list.
            var newPayments = new List<PurchasePaymentDefinition>();
            foreach (var pd in payments)
            {
                var d = new PurchasePaymentDefinition(pd.Name ?? "", new List<string>())
                {
                    Id = pd.Id,
                    ExactMatch = pd.ExactMatch,
                    HasSecondStatement = pd.HasSecondStatement,
                    MainOperationCode = pd.MainOperationCode,
                    MainOperationName = pd.MainOperationName,
                    ExpenseAccount = pd.ExpenseAccount,
                    ExpenseSubAccount = pd.ExpenseSubAccount,
                    PayableAccount = pd.PayableAccount,
                    PayableSubAccount = pd.PayableSubAccount,
                    CashAccount = pd.CashAccount,
                    CashSubAccount = pd.CashSubAccount,
                    CashOperationCode = pd.CashOperationCode,
                    CashOperationName = pd.CashOperationName,
                };
                d.KeywordsText = pd.Keywords ?? "";
                newPayments.Add(d);
            }
            pc.PaymentDefinitions.RaiseListChangedEvents = false;
            pc.PaymentDefinitions.Clear();
            foreach (var d in newPayments) pc.PaymentDefinitions.Add(d);
            pc.PaymentDefinitions.RaiseListChangedEvents = true;
            pc.PaymentDefinitions.ResetBindings();

            // ДДС третирания: edited IN PLACE (they carry immutable output
            // parameters from the seed), matched by their stable Id.
            if (dto.Treatments != null)
            {
                foreach (var t in pc.Treatments)
                {
                    var input = dto.Treatments.FirstOrDefault(x => x.Id == t.Id);
                    if (input == null) continue;
                    t.Label = input.Label ?? "";
                    t.IsVisible = input.IsVisible;
                    t.IsDefault = input.IsDefault;
                    // A default must also be selectable in the grid dropdown.
                    if (t.IsDefault) t.IsVisible = true;
                }
            }

            // Третиране по доставчик.
            pc.SupplierTreatments.Clear();
            foreach (var s in dto.Suppliers ?? new List<ForeignSupplierDto>())
                pc.SupplierTreatments.Add(new PurchaseSupplierTreatment(
                    s.SupplierKey ?? "", s.SupplierName ?? "", s.TreatmentId) { Id = s.Id });

            var pp = pc.Preferences ?? new PurchasePreferences();
            pp.IncludeQuantities = dto.IncludeQuantities;
            pp.EqualizeRow2 = dto.EqualizeRow2;
            pp.AccountingDateEqualsDocDate = dto.AccountingDateEqualsDocDate;
            pp.TreatmentLocked = dto.TreatmentLocked;
            pp.InferTreatmentFromAmounts = dto.InferTreatmentFromAmounts;
            pp.ForeignHeaderOnly = dto.ForeignHeaderOnly;
            pc.Preferences = pp;

            // Guarantee exactly one default even if the user unticked them all.
            bool anyDefault = pc.Treatments.Any(t => t.IsDefault);
            if (!anyDefault && pc.Treatments.Count > 0)
            {
                pc.Treatments[0].IsDefault = true;
                pc.Treatments[0].IsVisible = true;
            }

            // Основания и маркери: the table the dialog holds becomes the table.
            var rc = c.Protocols;
            rc.MarkerPresets.Clear();
            foreach (var g in dto.Grounds ?? new List<ForeignGroundDto>())
            {
                var p = new ProtocolMarkerPreset
                {
                    Id = g.Id,
                    SeedId = g.SeedId,
                    Marker = g.Marker,
                    SalesDiaryKey = g.SalesDiaryKey ?? "",
                    PurchaseTreatmentId = g.PurchaseTreatmentId,
                    OperationCode = g.OperationCode,
                    LedgerNameSales = g.LedgerNameSales,
                    LedgerNamePurchases = g.LedgerNamePurchases,
                    R = Formats.Clamp(g.R), G = Formats.Clamp(g.G), B = Formats.Clamp(g.B),
                };
                ProtocolMarkerPresets.ReattachSeed(p);
                rc.MarkerPresets.Add(p);
            }

            var rp = rc.Preferences ?? (rc.Preferences = new ProtocolPreferences());
            rp.AutoAdvanceNumbering = dto.AutoAdvanceNumbering;
            rp.OutputVersion = dto.OutputVersion == ProtocolPreferences.OutputVersionV3
                ? ProtocolPreferences.OutputVersionV3
                : ProtocolPreferences.OutputVersionV2;
            rp.TaxDebitAccount = (dto.TaxDebitAccount ?? "").Trim();
            rp.TaxCreditAccount = (dto.TaxCreditAccount ?? "").Trim();
            rp.NoCreditDebitAccount = (dto.NoCreditDebitAccount ?? "").Trim();
            rp.CommentPrefix = dto.CommentPrefix ?? "";
            rp.CommentIncludeDate = dto.CommentIncludeDate;
            rp.DefaultVatRate = rate;

            // Identity last, pushed down into both nested clients.
            c.Name = name;
            c.Bulstat = eik;
            c.VatNumber = (dto.Vat ?? "").Trim();
            c.FolderId = folder;
            c.SyncIdentity();

            if (c.Preferences == null) c.Preferences = new ForeignPreferences();
            c.Preferences.EmitPurchases = dto.EmitPurchases;
            c.Preferences.EmitProtocols = dto.EmitProtocols;
            c.Preferences.ArchiveOnGenerate = dto.ArchiveOnGenerate;

            try { ForeignRepository.Save(c); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            // ForeignForm.AfterSettingsChanged — re-seed both halves.
            if (Data != null) Data.RecalculateAll(c);
            ForeignAppState.Attach(c);

            return ForeignGrid.State(ws);
        }

        // ===================================================================
        // ===== Колони (ForeignColumnSettingsForm)
        // ===================================================================

        // Id of the pseudo-source that stands for the dialog's
        // „По подразбиране" button — the layout a fresh import produces.
        public const long DefaultPresetSourceId = -1;

        public static object Columns()
        {
            var c = Client;
            var prefs = ForeignGridColumnCatalog.Reconcile(c?.ColumnPreferences);
            return new
            {
                target = c?.Name,
                columns = ToColumnDtos(prefs),
                sources = new List<object>
                {
                    new { id = DefaultPresetSourceId, name = "По подразбиране (работният набор)" },
                },
            };
        }

        public static List<ForeignColumnDto> ToColumnDtos(IEnumerable<ColumnPreference> prefs)
        {
            var list = new List<ForeignColumnDto>();
            foreach (var p in prefs.OrderBy(p => p.OrderIndex))
            {
                var spec = ForeignGridColumnCatalog.Find(p.ColumnName);
                list.Add(new ForeignColumnDto
                {
                    Key = p.ColumnName,
                    Header = spec != null ? spec.HeaderText : p.ColumnName,
                    Visible = p.IsVisible,
                });
            }
            return list;
        }

        // btnDefault_Click — back to the working set for the current template.
        public static object ColumnsFrom(long sourceId)
        {
            if (sourceId != DefaultPresetSourceId) throw new ApiException("Няма такъв източник.");
            return new { columns = ToColumnDtos(ForeignGridColumnCatalog.BuildDynamicPreset(ForeignAppState.CurrentTemplate)) };
        }

        // btnOk_Click → ForeignForm.btnColumns_Click (PersistClient + rebuild).
        public static object SaveColumns(Workspace ws, List<ForeignColumnDto> columns)
        {
            var c = Client;
            if (c == null) throw new ApiException("Няма избран клиент.");

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var col in columns ?? new List<ForeignColumnDto>())
            {
                if (col == null || string.IsNullOrEmpty(col.Key)) continue;
                if (ForeignGridColumnCatalog.Find(col.Key) == null) continue;
                if (!seen.Add(col.Key)) continue;
                prefs.Add(new ColumnPreference(col.Key, col.Visible, prefs.Count));
            }

            c.ColumnPreferences = prefs;
            ForeignGrid.PersistClient();
            return ForeignGrid.State(ws);
        }
    }
}
