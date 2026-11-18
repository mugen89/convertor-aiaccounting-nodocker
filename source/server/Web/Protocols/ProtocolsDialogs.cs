using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Protocols
{
    // ===== request / response shapes =====

    public sealed class ProtocolClientIdRequest { public long ClientId { get; set; } }

    public sealed class ProtocolAddClientRequest
    {
        public string Name { get; set; }
        public string Eik { get; set; }
        public string Vat { get; set; }
        public string Folder { get; set; }
        public string LastNo { get; set; }
    }

    public sealed class ProtocolPresetDto
    {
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

    public sealed class ProtocolChoiceDto
    {
        public string Value { get; set; }
        public string Text { get; set; }
    }

    public sealed class ProtocolSettingsDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Bulstat { get; set; }
        public string VatNumber { get; set; }
        public string FolderText { get; set; }
        public bool AutoAdvance { get; set; }
        public int OutputVersion { get; set; }
        public string TaxDebitAccount { get; set; }
        public string TaxCreditAccount { get; set; }
        public string NoCreditDebitAccount { get; set; }
        public string CommentPrefix { get; set; }
        public bool CommentIncludeDate { get; set; }
        public string VatRateText { get; set; }
        public List<ProtocolPresetDto> Presets { get; set; }
    }

    public sealed class ProtocolColumnPrefDto
    {
        public string Key { get; set; }
        public string Header { get; set; }
        public bool Visible { get; set; }
    }

    public sealed class ProtocolColumnsRequest { public List<ProtocolColumnPrefDto> Columns { get; set; } }

    public static class ProtocolsDialogs
    {
        // ===== clients =====

        // cmbClient_SelectedIndexChanged: the batch is re-seeded against the
        // newly selected client (its rule-sets, its defaults), then the grid
        // is rebuilt from that client's profile.
        public static object SelectClient(Workspace ws, long clientId)
        {
            var protocolClient = ProtocolAppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (protocolClient == null) throw new ApiException("Клиентът не е намерен.");
            Activate(ws, protocolClient);
            return ProtocolsGrid.State(ws);
        }

        private static void Activate(Workspace ws, ProtocolClient protocolClient)
        {
            ProtocolAppState.ActiveClient = protocolClient;
            if (ProtocolAppState.CurrentData != null)
                ProtocolAppState.CurrentData.RecalculateAll(protocolClient, ProtocolsGrid.Ui(ws).ProtocolDate.Date);
            ProtocolsGrid.RefreshProtocolDateMode(ws);
        }

        // AddProtocolClientForm.btnOk_Click, then btnAddClient_Click (add to the
        // list and select it — which runs the client switch).
        public static object AddClient(Workspace ws, ProtocolAddClientRequest req)
        {
            string name = (req?.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име (етикет) на клиента.", "Нов клиент");

            string eik = CoreParser.ExtractDigits(req.Eik ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК (само цифри).", "Нов клиент");

            // Duplicate guard on ЕИК — ProtocolClient.Equals keys on Bulstat.
            foreach (var c in ProtocolAppState.Clients)
            {
                if (CoreParser.ExtractDigits(c.Bulstat) != eik) continue;
                throw new ApiException("Вече има клиент с този ЕИК: " + c.Name, "Нов клиент");
            }

            string vat = (req.Vat ?? "").Trim();
            if (vat.Length == 0) vat = "BG" + eik;

            var client = new ProtocolClient(name, eik, vat);

            decimal folder;
            if (CoreParser.TryParseFolder(req.Folder, out folder))
                client.FolderId = folder;

            client.Preferences.LastDocumentId = (req.LastNo ?? "").Trim();

            try { ProtocolRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            ProtocolAppState.Clients.Add(client);
            Activate(ws, client);
            return ProtocolsGrid.State(ws);
        }

        // Not on the desktop (ProtocolRepository.Delete had no caller there):
        // removes a client and its settings. The last client cannot go — the
        // module always needs one to bind to.
        public static object DeleteClient(Workspace ws, long clientId)
        {
            var client = ProtocolAppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (client == null) throw new ApiException("Клиентът не е намерен.");
            if (ProtocolAppState.Clients.Count <= 1)
                throw new ApiException("Това е единственият клиент — не може да бъде изтрит.", "Изтриване на клиент");

            try { ProtocolRepository.Delete(client); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }

            // By reference: ProtocolClient.Equals keys on the ЕИК, and the
            // settings dialog can give two clients the same one.
            for (int i = 0; i < ProtocolAppState.Clients.Count; i++)
                if (ReferenceEquals(ProtocolAppState.Clients[i], client)) { ProtocolAppState.Clients.RemoveAt(i); break; }
            if (ReferenceEquals(ProtocolAppState.ActiveClient, client))
                Activate(ws, ProtocolAppState.Clients.First());
            return ProtocolsGrid.State(ws);
        }

        // ===== client settings (ProtocolClientSettingsForm) =====

        public static List<ProtocolChoiceDto> DiaryChoices()
        {
            var list = new List<ProtocolChoiceDto> { new ProtocolChoiceDto { Value = "", Text = "(по подразбиране)" } };
            foreach (var d in DDSDiaryDefinitions.All)
            {
                if (string.IsNullOrWhiteSpace(d.DiaryKey)) continue;
                string cols = d.AmtTaxCol > 0
                    ? "к." + d.AmtBaseCol + " / к." + d.AmtTaxCol
                    : "к." + d.AmtBaseCol;
                list.Add(new ProtocolChoiceDto { Value = d.DiaryKey, Text = d.DiaryKey + "   (" + cols + ")" });
            }
            return list;
        }

        public static List<ProtocolChoiceDto> TreatmentChoices()
        {
            var list = new List<ProtocolChoiceDto>
            {
                new ProtocolChoiceDto
                {
                    Value = ProtocolMarkerPreset.PurchaseAuto.ToString(CultureInfo.InvariantCulture),
                    Text = ProtocolMarkerPreset.AutoCaption,
                },
            };
            foreach (var t in PurchaseTreatments.All)
                list.Add(new ProtocolChoiceDto { Value = t.Id.ToString(CultureInfo.InvariantCulture), Text = t.Label });
            return list;
        }

        public static object Settings()
        {
            var c = ProtocolAppState.ActiveClient;
            if (c == null) throw new ApiException("Няма избран клиент.");
            if (c.Preferences == null) c.Preferences = new ProtocolPreferences();
            var p = c.Preferences;

            var dto = new ProtocolSettingsDto
            {
                Id = c.Id,
                Name = c.Name,
                Bulstat = c.Bulstat,
                VatNumber = c.VatNumber,
                FolderText = CoreParser.FormatFolder(c.FolderId, Formats.BG),
                AutoAdvance = p.AutoAdvanceNumbering,
                OutputVersion = p.OutputVersion == ProtocolPreferences.OutputVersionV3 ? 3 : 2,
                TaxDebitAccount = p.TaxDebitAccount,
                TaxCreditAccount = p.TaxCreditAccount,
                NoCreditDebitAccount = p.NoCreditDebitAccount,
                CommentPrefix = p.CommentPrefix,
                CommentIncludeDate = p.CommentIncludeDate,
                VatRateText = p.DefaultVatRate.ToString("0.##", CultureInfo.InvariantCulture),
                Presets = (c.MarkerPresets ?? new System.ComponentModel.BindingList<ProtocolMarkerPreset>())
                    .Select(ToDto).ToList(),
            };

            return new
            {
                settings = dto,
                diaryChoices = DiaryChoices(),
                treatmentChoices = TreatmentChoices(),
                defaults = new
                {
                    operationCode = ProtocolMarkerPresets.DefaultOperationCode,
                    ledgerName = ProtocolMarkerPresets.DefaultLedgerName,
                },
                canDelete = ProtocolAppState.Clients.Count > 1,
            };
        }

        private static ProtocolPresetDto ToDto(ProtocolMarkerPreset p)
        {
            return new ProtocolPresetDto
            {
                SeedId = p.SeedId,
                Marker = p.Marker ?? "",
                OperationCode = p.OperationCode ?? "",
                LedgerNameSales = p.LedgerNameSales ?? "",
                LedgerNamePurchases = p.LedgerNamePurchases ?? "",
                SalesDiaryKey = p.SalesDiaryKey ?? "",
                PurchaseTreatmentId = p.PurchaseTreatmentId,
                R = p.R,
                G = p.G,
                B = p.B,
                Verified = p.Verified,
            };
        }

        // btnOk_Click → CommitChanges(includeIdentity: true) + Save, then
        // ProtocolForm.btnClientSettings_Click's follow-up: re-seed the batch,
        // rebuild the grid.
        //
        // The dialog edits a COPY, so „Отказ“ discards everything — including
        // the rule-set table, which the desktop grid edited live.
        public static object SaveSettings(Workspace ws, ProtocolSettingsDto dto)
        {
            var client = ProtocolAppState.ActiveClient;
            if (client == null || dto == null) throw new ApiException("Няма избран клиент.");
            if (client.Preferences == null) client.Preferences = new ProtocolPreferences();

            string name = (dto.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име на клиента.", "Настройки");

            string eik = CoreParser.ExtractDigits(dto.Bulstat ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК (само цифри).", "Настройки");

            decimal folder;
            if (!CoreParser.TryParseFolder(dto.FolderText, out folder))
                throw new ApiException("Невалидна счетоводна папка.", "Настройки");

            // Both tax accounts must be present: Row 2 is nothing BUT those two
            // blocks, so a blank one emits "D|||67|" and the statement is
            // unbalanced in Счетоводство+.
            if (string.IsNullOrWhiteSpace(dto.TaxDebitAccount) || string.IsNullOrWhiteSpace(dto.TaxCreditAccount))
                throw new ApiException("Дт и Кт сметките за данъка са задължителни — статия 2 се състои само от тях.", "Настройки");

            decimal rate;
            if (!decimal.TryParse((dto.VatRateText ?? "").Replace(',', '.'),
                    NumberStyles.Any, CultureInfo.InvariantCulture, out rate)
                || rate <= 0m || rate > 100m)
                throw new ApiException("Невалидна ставка. Въведете число между 0 и 100.", "Настройки");

            client.Name = name;
            client.Bulstat = eik;
            client.VatNumber = (dto.VatNumber ?? "").Trim();
            client.FolderId = folder;

            var p = client.Preferences;
            p.AutoAdvanceNumbering = dto.AutoAdvance;
            p.OutputVersion = dto.OutputVersion == 3
                ? ProtocolPreferences.OutputVersionV3
                : ProtocolPreferences.OutputVersionV2;
            p.TaxDebitAccount = (dto.TaxDebitAccount ?? "").Trim();
            p.TaxCreditAccount = (dto.TaxCreditAccount ?? "").Trim();
            p.NoCreditDebitAccount = (dto.NoCreditDebitAccount ?? "").Trim();
            p.CommentPrefix = dto.CommentPrefix ?? "";
            p.CommentIncludeDate = dto.CommentIncludeDate;
            p.DefaultVatRate = rate;

            // „Основания и маркери“ — the dialog's table becomes the table. The
            // two preset columns come back as the values the dialog was given
            // (or picked from its own lists), so a stored key the lists no
            // longer offer is kept as stored, as the desktop grid kept it.
            var presets = new List<ProtocolMarkerPreset>();
            foreach (var d in dto.Presets ?? new List<ProtocolPresetDto>())
            {
                if (d == null) continue;
                var preset = new ProtocolMarkerPreset
                {
                    SeedId = d.SeedId,
                    Marker = d.Marker ?? "",
                    OperationCode = Cap(d.OperationCode, 3),
                    LedgerNameSales = Cap(d.LedgerNameSales, 30),
                    LedgerNamePurchases = Cap(d.LedgerNamePurchases, 30),
                    SalesDiaryKey = d.SalesDiaryKey ?? "",
                    PurchaseTreatmentId = d.PurchaseTreatmentId,
                    R = Formats.Clamp(d.R),
                    G = Formats.Clamp(d.G),
                    B = Formats.Clamp(d.B),
                };
                ProtocolMarkerPresets.ReattachSeed(preset);
                presets.Add(preset);
            }
            if (client.MarkerPresets == null)
                client.MarkerPresets = new System.ComponentModel.BindingList<ProtocolMarkerPreset>();
            client.MarkerPresets.RaiseListChangedEvents = false;
            client.MarkerPresets.Clear();
            foreach (var preset in presets) client.MarkerPresets.Add(preset);
            client.MarkerPresets.RaiseListChangedEvents = true;

            try { ProtocolRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            if (ProtocolAppState.CurrentData != null)
                ProtocolAppState.CurrentData.RecalculateAll(client, ProtocolsGrid.Ui(ws).ProtocolDate.Date);
            ProtocolsGrid.RefreshProtocolDateMode(ws);
            return ProtocolsGrid.State(ws);
        }

        // MaxInputLength, as the desktop grid enforced it while typing.
        private static string Cap(string s, int max)
        {
            s = s ?? "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        // ===== column profile (ProtocolColumnSettingsForm) =====

        public static object Columns()
        {
            var active = ProtocolAppState.ActiveClient;
            var prefs = ProtocolGridColumnCatalog.Reconcile(active?.ColumnPreferences);
            return new
            {
                target = active?.Name,
                columns = ToColumnDtos(prefs),
                sources = ProtocolAppState.Clients.Where(c => active == null || !ReferenceEquals(c, active))
                                                 .Select(c => new { id = c.Id, name = c.Name }).ToList(),
            };
        }

        private static List<ProtocolColumnPrefDto> ToColumnDtos(IEnumerable<ColumnPreference> prefs)
        {
            var list = new List<ProtocolColumnPrefDto>();
            foreach (var p in prefs.OrderBy(p => p.OrderIndex))
            {
                var spec = ProtocolGridColumnCatalog.Find(p.ColumnName);
                if (spec == null) continue;
                list.Add(new ProtocolColumnPrefDto { Key = p.ColumnName, Header = spec.HeaderText, Visible = p.IsVisible });
            }
            return list;
        }

        // The shared column dialog can load another client's profile; nothing
        // is saved until OK.
        public static object ColumnsFrom(long sourceId)
        {
            var src = ProtocolAppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            var copied = ProtocolGridColumnCatalog.Reconcile(
                (src.ColumnPreferences ?? new List<ColumnPreference>())
                    .Select(p => new ColumnPreference(p.ColumnName, p.IsVisible, p.OrderIndex)).ToList());
            return new { columns = ToColumnDtos(copied) };
        }

        // ProtocolColumnSettingsForm.btnOk_Click, then btnColumns_Click: save,
        // drop the import preset, rebuild.
        public static object SaveColumns(Workspace ws, List<ProtocolColumnPrefDto> columns)
        {
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient == null) throw new ApiException("Няма избран клиент.");

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in columns ?? new List<ProtocolColumnPrefDto>())
            {
                if (c == null || ProtocolGridColumnCatalog.Find(c.Key) == null || !seen.Add(c.Key)) continue;
                prefs.Add(new ColumnPreference(c.Key, c.Visible, prefs.Count));
            }
            // Anything the dialog did not send keeps its catalog default.
            activeClient.ColumnPreferences = ProtocolGridColumnCatalog.Reconcile(prefs);

            try { ProtocolRepository.Save(activeClient); }
            catch (Exception ex) { RequestNotices.Error("Грешка", "Грешка при запис на настройките: " + ex.Message); }

            ProtocolAppState.CurrentTemplate = null;
            return ProtocolsGrid.State(ws);
        }

        // ===== the two ledger previews =====

        private static ProtocolRowCollection RequireRows()
        {
            var data = ProtocolAppState.CurrentData;
            if (data == null || data.Count == 0)
                throw new ApiException("Няма заредени протоколи.", "Преглед");
            return data;
        }

        // btnSalesLedger_Click → ProtocolSalesLedgerWindow: the sales module's
        // own Приложение № 10 window over the protocol batch.
        public static LedgerViewDto SalesLedger()
        {
            var data = RequireRows();
            var preview = ProtocolSalesDiaryPreviewBuilder.Build(data, ProtocolAppState.ActiveClient);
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
                Columns = WidenIdentity(Ledger.Columns(specs)),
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

            view.Controls.Add(SalesControl(preview, "к.9 ", "к.11+13+14+17+19+20+21+22+23",
                                           9, DiaryPreviewRow.Col9Components, r => r.Control9Ok));
            view.Controls.Add(SalesControl(preview, "к.10", "к.12+15+16+18",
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

        private static LedgerControl SalesControl(DiaryPreview preview, string name, string formula,
                                                  int subtotalColumn, int[] components,
                                                  Func<DiaryPreviewRow, bool> rowOk)
        {
            decimal expected = 0m;
            foreach (var c in components) expected += preview.Total(c);
            int good = preview.Rows.Count(rowOk);
            return Ledger.Comparison(name, formula, expected, preview.Total(subtotalColumn), good, preview.Rows.Count);
        }

        // btnPurchaseLedger_Click → ProtocolPurchaseLedgerForm: the shared
        // ledger chrome over the PURCHASES column list.
        public static LedgerViewDto PurchaseLedger()
        {
            var data = RequireRows();
            var preview = ProtocolPurchaseDiaryPreviewBuilder.Build(data, ProtocolAppState.ActiveClient);
            var specs = PurchaseDiaryColumns.All;

            string line2 = "Протоколи: " + preview.Rows.Count;
            if (preview.SkippedDocuments > 0)
                line2 += "   (в дневника: " + preview.DiaryRowCount
                       + "   ·   зачертани, извън дневника: " + preview.SkippedDocuments + ")";

            var columns = WidenIdentity(Ledger.Columns(specs));
            // „these captions carry the credit type … and truncate badly at the
            // 96px default“ — ProtocolPurchaseLedgerForm.WidthFor.
            foreach (var c in columns) if (c.IsAmount) c.Width = 128;

            var view = new LedgerViewDto
            {
                Title = "Протоколи · дневник покупки — преглед (Приложение № 11)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\n" + line2,
                Hint = "Приспаднатият данък по протоколите. При пълен данъчен кредит този дневник "
                     + "огледално компенсира начисленото в дневник продажби и ефектът в СД е нулев.\n"
                     + "Зачертан ред = протоколът не влиза в дневник покупки (напр. лични нужди). "
                     + "Кликнете заглавие за сортиране.",
                Columns = columns,
            };

            // The value control. ProtocolPurchaseLedgerForm documents it as
            // „every protocol routes its whole value into exactly one bucket
            // pair, so к.9…к.13 must reproduce основа + данък — a mismatch means
            // the two ledgers declare different amounts for the same protocol“.
            // Its builder compares against row.AmountGross, which since the
            // 2026-09-04 amounts rework is the основа ALONE, so on the desktop
            // the check fails on every row. Here the reference is what дневник
            // продажби declares for the same protocol — its основа and данък
            // columns — and both sides are the emitter's own strings, so the
            // preview still computes no amount of its own.
            var client = ProtocolAppState.ActiveClient;
            var emitted = data.Items.Where(r => ProtocolFileEmitter.PreviewIsEmitted(r, client)).ToList();

            int good = 0, totalRows = 0, failures = 0;
            decimal expectedTotal = 0m;
            for (int i = 0; i < preview.Rows.Count; i++)
            {
                var r = preview.Rows[i];
                var row = Ledger.Row(r, specs);
                if (!r.InDiary)
                {
                    row.Struck = true;
                    view.Rows.Add(row);
                    continue;
                }

                decimal expected = i < emitted.Count ? SalesLedgerValue(emitted[i]) : 0m;
                expectedTotal += expected;
                totalRows++;
                if (r.DeclaredValue == expected) good++;
                else
                {
                    failures++;
                    row.Failed = PurchaseDiaryPreviewRow.ValueColumns
                        .Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList();
                }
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

            // RenderValueControl.
            decimal declared = 0m;
            foreach (var c in PurchaseDiaryPreviewRow.ValueColumns) declared += preview.Total(c);
            view.Controls.Add(Ledger.Comparison("стойност", "к.9+10+11+12+13",
                                                expectedTotal, declared, good, totalRows));

            // RenderDeclarationMap — information, not a pass/fail line.
            view.Extra = new Dictionary<string, object>
            {
                {
                    "sdMap",
                    "СД:  кл.30 " + Formats.Money(preview.Total(9))
                    + "  ·  кл.31 " + Formats.Money(preview.Total(10))
                    + "  ·  кл.41 " + Formats.Money(preview.Total(11))
                    + "  ·  кл.32 " + Formats.Money(preview.Total(12))
                    + "  ·  кл.42 " + Formats.Money(preview.Total(13))
                },
            };

            // StatusWarnings.
            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма протоколи за преглед.");
            int excluded = preview.ExcludedBy(PurchaseDiaryExclusion.Treatment);
            if (excluded > 0)
                view.Warnings.Add("⚠ " + excluded + " зачертани реда: основанието не влиза в дневник "
                                + "покупки (напр. „лични нужди“) — за тях се начислява данък, но не се "
                                + "приспада. Проверете дали това е желаното третиране.");
            if (failures > 0)
                view.Warnings.Add("⚠ " + failures + " протокола не разпределят цялата си стойност "
                                + "в к.9–13 — проверете ги преди да подадете дневника.");

            return view;
        }

        // A протокол's к.5 is a full date and its к.6 a foreign VAT number
        // (often 15+ characters) — wider than the sales defaults.
        private static List<LedgerColumn> WidenIdentity(List<LedgerColumn> columns)
        {
            foreach (var c in columns)
            {
                if (c.Number == "5") c.Width = 92;
                else if (c.Number == "6") c.Width = 150;
            }
            return columns;
        }

        // What дневник продажби declares for one protocol: its основа and
        // данък columns, read back from the emitter's Prod slots. An
        // unclassified row has no columns there, so it reads 0 and fails the
        // control — which is right: it cannot be filed.
        private static decimal SalesLedgerValue(ProtocolRow row)
        {
            var g = row.Ground;
            if (g == null) return 0m;
            var slots = ProtocolFileEmitter.PreviewProdSlots(row);
            decimal v = Slot(slots, g.ProdBaseCol);
            if (g.ProdTaxCol != g.ProdBaseCol) v += Slot(slots, g.ProdTaxCol);
            return v;
        }

        private static decimal Slot(string[] slots, int column)
        {
            int i = column - OutputGenerator.PreviewFirstProdColumn;
            if (slots == null || i < 0 || i >= slots.Length) return 0m;
            return OutputGenerator.PreviewParseAmount(slots[i]) ?? 0m;
        }
    }
}
