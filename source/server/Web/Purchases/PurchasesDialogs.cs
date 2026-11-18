using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Purchases;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Purchases
{
    // ===== request shapes =====

    // One line of the holding-area dialog as the browser holds it. The
    // dialog edits these, NOT the parked PurchaseRows — nothing is written back
    // until „Добави отметнатите" (or, as drafts, until the dialog closes),
    // exactly like PurchaseMissingEikForm.MissingEikRow.
    public sealed class MissingEikLine
    {
        public int Id { get; set; }
        public bool Include { get; set; }
        public string Eik { get; set; }
        public string Vat { get; set; }
    }

    public sealed class MissingEikSaveRequest
    {
        public List<MissingEikLine> Rows { get; set; }
        public bool Accept { get; set; }
    }

    public sealed class MissingEikRowsRequest
    {
        public List<MissingEikLine> Rows { get; set; }
    }

    public sealed class SupplierEntryDto
    {
        public string SupplierName { get; set; }
        public int RowCount { get; set; }
        public string Eik { get; set; }
        public string VatNumber { get; set; }
        public string SourceNote { get; set; }
    }

    public sealed class SupplierApplyRequest
    {
        public List<MissingEikLine> Rows { get; set; }
        public List<SupplierEntryDto> Entries { get; set; }
    }

    public sealed class PurchasePaymentDto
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
        // Legacy, round-tripped untouched so older databases keep their values.
        public string Keywords { get; set; }
        public bool ExactMatch { get; set; }
    }

    public sealed class PurchaseTreatmentDto
    {
        public int Id { get; set; }
        public string Label { get; set; }
        public bool IsVisible { get; set; }
        public bool IsDefault { get; set; }
        public string DdsVid { get; set; }
        public int DiaryIndex { get; set; }
        public string K8a { get; set; }
    }

    public sealed class SupplierTreatmentDto
    {
        public string SupplierKey { get; set; }
        public string SupplierName { get; set; }
        public int TreatmentId { get; set; }
    }

    public sealed class PurchasePrefsDto
    {
        public bool IncludeQuantities { get; set; }
        public bool EqualizeRow2 { get; set; }
        public bool AccountingDateEqualsDocDate { get; set; }
        public bool TreatmentLocked { get; set; }
        public bool InferTreatmentFromAmounts { get; set; }
        public bool ForeignHeaderOnly { get; set; }
    }

    public sealed class PurchaseSettingsDto
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Eik { get; set; }
        public string FolderText { get; set; }
        public List<PurchasePaymentDto> Payments { get; set; }
        public List<PurchaseTreatmentDto> Treatments { get; set; }
        public List<SupplierTreatmentDto> Suppliers { get; set; }
        public PurchasePrefsDto Prefs { get; set; }
    }

    public sealed class AddPurchaseClientRequest
    {
        public string Name { get; set; }
        public string Eik { get; set; }
        public string Folder { get; set; }
    }

    public sealed class PurchaseColumnDto
    {
        public string Key { get; set; }
        public string Header { get; set; }
        public bool Visible { get; set; }
    }

    public sealed class PurchaseColumnsRequest { public List<PurchaseColumnDto> Columns { get; set; } }

    public static class PurchasesDialogs
    {
        // ================= Редове без ЕИК (PurchaseMissingEikForm) =================

        private static string Text(string s) { return (s ?? "").Trim(); }

        private static bool HasEik(MissingEikLine r) { return !string.IsNullOrWhiteSpace(r.Eik); }
        private static bool HasVat(MissingEikLine r) { return !string.IsNullOrWhiteSpace(r.Vat); }
        private static bool HasIdentifier(MissingEikLine r) { return HasEik(r) || HasVat(r); }

        public static object MissingEik(Workspace ws)
        {
            var store = PurchaseAppState.MissingEik;
            var rows = store.Pending.Select(r =>
            {
                string eik = Text(r.CounterpartyEIK);
                string vat = Text(r.CounterpartyVAT);
                return new
                {
                    id = ws.Rows.IdOf(r),
                    eik,
                    vat,
                    // Blank on the first pass; non-blank only when a previous
                    // visit left a draft, in which case the row is pre-ticked.
                    include = eik.Length > 0 || vat.Length > 0,
                    docTypeStr = r.DocTypeStr ?? "",
                    docId = r.DocID ?? "",
                    docDate = r.DocDate.HasValue ? r.DocDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "",
                    counterpartyName = r.CounterpartyName ?? "",
                    rawPaymentType = r.RawPaymentType ?? "",
                    expenseAccount = r.ExpenseAccount ?? "",
                    amountNet = Formats.Number(r.AmountNet, "0.00"),
                    amountTax = Formats.Number(r.AmountTax, "0.00"),
                    amountTotal = Formats.Number(r.AmountTotal, "0.00"),
                };
            }).ToList();

            string callout = store.EikColumnMapped
                ? "Тези редове са без ЕИК и НЕ са в таблицата. Въведете ЕИК, отметнете реда и натиснете "
                  + "„Добави отметнатите“. Останалите остават тук — нищо не се губи."
                : "Шаблонът за импорт няма маркирана колона „ЕИК“, затова всички редове са без ЕИК и НЕ са в "
                  + "таблицата. Въведете ЕИК, отметнете и добавете. Останалите остават тук — нищо не се губи.";

            return new { callout, rows };
        }

        private static List<(PurchaseRow row, MissingEikLine line)> Pair(Workspace ws, List<MissingEikLine> lines)
        {
            var pending = new HashSet<PurchaseRow>(PurchaseAppState.MissingEik.Pending);
            var list = new List<(PurchaseRow, MissingEikLine)>();
            foreach (var line in lines ?? new List<MissingEikLine>())
            {
                var row = ws.Rows.Find<PurchaseRow>(line.Id);
                if (row == null || !pending.Contains(row)) continue;
                list.Add((row, line));
            }
            return list;
        }

        private static object Lines(IEnumerable<MissingEikLine> lines)
        {
            return lines.Select(l => new { id = l.Id, include = l.Include, eik = l.Eik ?? "", vat = l.Vat ?? "" }).ToList();
        }

        private static PurchaseIdentityResolver BuildResolver()
        {
            return new PurchaseIdentityResolver(PurchaseAppState.ActiveClient, PurchaseAppState.CurrentData);
        }

        // „Автоматично попълване" (btnAutoFill_Click) — fills only blanks, from
        // the доставчик book, other rows of this import and the ДДС № речник,
        // and reports where each value came from. Writes nothing to the rows.
        public static object AutoFill(Workspace ws, List<MissingEikLine> lines)
        {
            var pairs = Pair(ws, lines);
            if (pairs.Count == 0) return new { rows = Lines(lines ?? new List<MissingEikLine>()) };

            var resolver = BuildResolver();
            var bySource = new Dictionary<PurchaseIdentitySource, int>();
            var order = new List<PurchaseIdentitySource>();
            int filled = 0;

            foreach (var (row, r) in pairs)
            {
                if (HasIdentifier(r)) continue;   // never overwrite what is there

                var c = resolver.Resolve(row.CounterpartyName);
                if (c == null) continue;

                if (!string.IsNullOrWhiteSpace(c.Eik)) r.Eik = c.Eik;
                if (!string.IsNullOrWhiteSpace(c.VatNumber)) r.Vat = c.VatNumber;
                if (!HasIdentifier(r)) continue;

                r.Include = true;
                filled++;

                int n;
                if (!bySource.TryGetValue(c.Source, out n)) order.Add(c.Source);
                bySource[c.Source] = n + 1;
            }

            if (filled == 0)
            {
                RequestNotices.Info("Автоматично попълване",
                    "Няма какво да се попълни автоматично — тези доставчици не са известни нито от "
                    + "речника, нито от вече заредените редове.\n\n"
                    + "Използвайте „Попълни по доставчик…“, за да въведете ЕИК веднъж на доставчик.");
            }
            else
            {
                var parts = order.Select(s => bySource[s] + " от " + PurchaseIdentityResolver.Describe(s));
                RequestNotices.Info("Автоматично попълване",
                    "Попълнени " + filled + " реда:\n    "
                    + string.Join("\n    ", parts) + "\n\n"
                    + "Прегледайте ги и натиснете „Добави отметнатите“.");
            }

            return new { rows = Lines(lines) };
        }

        // „Попълни по доставчик…" (PurchaseSupplierFillForm.Build) — one line per
        // DISTINCT supplier (normalised name), most-repeated first, prefilled
        // from the resolver.
        public static object Suppliers(Workspace ws, List<MissingEikLine> lines)
        {
            var pairs = Pair(ws, lines);
            var resolver = BuildResolver();

            var byKey = new Dictionary<string, SupplierEntryDto>(StringComparer.Ordinal);
            var order = new List<SupplierEntryDto>();

            foreach (var (row, _) in pairs)
            {
                string name = row.CounterpartyName ?? "";
                string key = PurchaseSupplierIdentity.Normalize(name) ?? " (без име)";

                SupplierEntryDto e;
                if (!byKey.TryGetValue(key, out e))
                {
                    e = new SupplierEntryDto { SupplierName = name, RowCount = 0 };

                    var c = resolver.Resolve(name);
                    if (c != null)
                    {
                        e.Eik = c.Eik;
                        e.VatNumber = c.VatNumber;
                        e.SourceNote = "от " + PurchaseIdentityResolver.Describe(c.Source);
                    }

                    byKey[key] = e;
                    order.Add(e);
                }
                e.RowCount++;
            }

            // Most-repeated first (a stable sort, like OrderByDescending).
            var entries = order.OrderByDescending(e => e.RowCount).ToList();
            return new { entries };
        }

        // „Приложи" in the supplier dialog, then the caller's fan-out
        // (PurchaseMissingEikForm.btnFillBySupplier_Click). A per-supplier value
        // is an explicit instruction, so it DOES overwrite.
        public static object ApplySuppliers(Workspace ws, SupplierApplyRequest req)
        {
            var pairs = Pair(ws, req?.Rows);

            var byKey = new Dictionary<string, SupplierEntryDto>(StringComparer.Ordinal);
            foreach (var entry in req?.Entries ?? new List<SupplierEntryDto>())
            {
                bool hasAny = !string.IsNullOrWhiteSpace(entry.Eik) || !string.IsNullOrWhiteSpace(entry.VatNumber);
                if (!hasAny) continue;
                string key = PurchaseSupplierIdentity.Normalize(entry.SupplierName);
                if (key != null) byKey[key] = entry;
            }

            int touched = 0;
            foreach (var (row, r) in pairs)
            {
                string key = PurchaseSupplierIdentity.Normalize(row.CounterpartyName);
                SupplierEntryDto entry;
                if (key == null || !byKey.TryGetValue(key, out entry)) continue;

                if (!string.IsNullOrWhiteSpace(entry.Eik)) r.Eik = entry.Eik.Trim();
                if (!string.IsNullOrWhiteSpace(entry.VatNumber)) r.Vat = entry.VatNumber.Trim();

                if (HasIdentifier(r)) { r.Include = true; touched++; }
            }

            RequestNotices.Info("Попълни по доставчик", "Обновени " + touched + " реда от " + byKey.Count + " доставчика.");
            return new { rows = Lines(req?.Rows ?? new List<MissingEikLine>()) };
        }

        // „Добави отметнатите" (accept = true) or closing the dialog.
        public static object SaveMissingEik(Workspace ws, MissingEikSaveRequest req)
        {
            var store = PurchaseAppState.MissingEik;
            var pairs = Pair(ws, req?.Rows);

            if (req != null && req.Accept)
            {
                // btnAdd_Click — apply the typed identifiers and hand the ticked
                // rows back. A ticked row with no identifier is skipped: adding
                // it would put the very problem back into the grid.
                var accepted = new List<PurchaseRow>();
                var learned = new List<(PurchaseRow row, MissingEikLine line)>();

                foreach (var (row, r) in pairs)
                {
                    if (!r.Include || !HasIdentifier(r)) continue;

                    string eik = HasEik(r) ? r.Eik.Trim() : null;
                    string vat = HasVat(r) ? r.Vat.Trim() : null;

                    // Neither field may reach the grid blank; whichever is
                    // missing takes the other, the importer's own fallback.
                    row.CounterpartyEIK = eik ?? vat;
                    row.CounterpartyVAT = vat ?? eik;

                    accepted.Add(row);
                    learned.Add((row, r));
                }

                if (accepted.Count == 0)
                    return new { added = 0, closed = false };

                RememberSuppliers(learned);

                // PurchaseForm.OpenMissingEikForm — back into the grid at the
                // original position, re-seeded.
                var added = store.Accept(accepted);
                RequestNotices.Info("Редове без ЕИК", "Добавени " + added.Count + " реда в таблицата.");
                return new { added = added.Count, closed = true, state = PurchasesGrid.State(ws) };
            }

            // Closing — persist typed-but-not-added values as drafts, so
            // reopening picks up where the user left off (SaveDrafts).
            foreach (var (row, r) in pairs)
            {
                if (HasEik(r)) row.CounterpartyEIK = r.Eik.Trim();
                if (HasVat(r)) row.CounterpartyVAT = r.Vat.Trim();
            }
            return new { added = 0, closed = true, state = PurchasesGrid.State(ws) };
        }

        // Record every rescued supplier in the client's доставчик → ЕИК book, so
        // next month's import fills them before the rows are ever parked. Saved
        // immediately; a failure is non-fatal (the rows still go back).
        private static void RememberSuppliers(List<(PurchaseRow row, MissingEikLine line)> rows)
        {
            var client = PurchaseAppState.ActiveClient;
            if (client == null || rows == null || rows.Count == 0) return;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            int remembered = 0;

            foreach (var (row, r) in rows)
            {
                string key = PurchaseSupplierIdentity.Normalize(row.CounterpartyName);
                if (key == null || !seen.Add(key)) continue;

                if (client.RememberSupplierIdentity(row.CounterpartyName, r.Eik, r.Vat))
                    remembered++;
            }

            if (remembered == 0) return;

            try
            {
                PurchaseRepository.Save(client);
            }
            catch (Exception ex)
            {
                RequestNotices.Warning("Запис",
                    "Редовете са добавени, но доставчиците не бяха запомнени за следващ импорт: " + ex.Message);
            }
        }

        // ================= clients =================

        // cmbClient_SelectedIndexChanged — re-seed the accounting fields from
        // the NEW client's dictionary (grid edits are discarded, the same
        // deliberate contract as sales).
        public static object SelectClient(Workspace ws, long clientId)
        {
            var client = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (client == null) throw new ApiException("Клиентът не е намерен.");

            PurchaseAppState.ActiveClient = client;
            if (PurchaseAppState.CurrentData != null)
                PurchaseAppState.CurrentData.RecalculateAll();
            return PurchasesGrid.State(ws);
        }

        // AddPurchaseClientForm.btnOk_Click, then cmbClient.SelectedItem = created.
        public static object AddClient(Workspace ws, AddPurchaseClientRequest req)
        {
            string name = (req?.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име (етикет) на клиента.", "Нов клиент");

            string eik = CoreParser.ExtractDigits(req?.Eik ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК (само цифри).", "Нов клиент");

            // Duplicate guard on ЕИК — PurchaseClient.Equals keys on Bulstat.
            foreach (var c in PurchaseAppState.Clients)
            {
                if (string.Equals(CoreParser.ExtractDigits(c.Bulstat), eik, StringComparison.Ordinal))
                    throw new ApiException("Вече съществува клиент с този ЕИК: " + c.Name, "Нов клиент");
            }

            decimal folder;
            if (!CoreParser.TryParseFolder(req?.Folder, out folder))
                folder = 0m;

            var client = new PurchaseClient(name, eik, "BG" + eik) { FolderId = folder };

            try { PurchaseRepository.Save(client); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            PurchaseAppState.Clients.Add(client);
            return SelectClient(ws, client.Id);
        }

        // ================= Настройки клиент (PurchaseClientSettingsForm) =================

        public static PurchasePaymentDto ToDto(PurchasePaymentDefinition p)
        {
            return new PurchasePaymentDto
            {
                Id = p.Id,
                Name = p.Name,
                HasSecondStatement = p.HasSecondStatement,
                MainOperationCode = p.MainOperationCode,
                MainOperationName = p.MainOperationName,
                ExpenseAccount = p.ExpenseAccount,
                ExpenseSubAccount = p.ExpenseSubAccount,
                PayableAccount = p.PayableAccount,
                PayableSubAccount = p.PayableSubAccount,
                CashAccount = p.CashAccount,
                CashSubAccount = p.CashSubAccount,
                CashOperationCode = p.CashOperationCode,
                CashOperationName = p.CashOperationName,
                Keywords = p.KeywordsText,
                ExactMatch = p.ExactMatch,
            };
        }

        public static object Settings()
        {
            var c = PurchaseAppState.ActiveClient;
            if (c == null) throw new ApiException("Няма избран клиент.");
            var p = c.Preferences ?? new PurchasePreferences();

            return new
            {
                settings = new PurchaseSettingsDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    Eik = CoreParser.ExtractDigits(c.Bulstat),
                    FolderText = CoreParser.FormatFolder(c.FolderId, Formats.BG),
                    Payments = c.PaymentDefinitions.Select(ToDto).ToList(),
                    Treatments = c.Treatments.Select(t => new PurchaseTreatmentDto
                    {
                        Id = t.Id,
                        Label = t.Label,
                        IsVisible = t.IsVisible,
                        IsDefault = t.IsDefault,
                        DdsVid = t.DdsVid,
                        DiaryIndex = t.DiaryIndex,
                        K8a = t.K8a,
                    }).ToList(),
                    Suppliers = c.SupplierTreatments.Select(s => new SupplierTreatmentDto
                    {
                        SupplierKey = s.SupplierKey,
                        SupplierName = s.SupplierName,
                        TreatmentId = s.TreatmentId,
                    }).ToList(),
                    Prefs = new PurchasePrefsDto
                    {
                        IncludeQuantities = p.IncludeQuantities,
                        EqualizeRow2 = p.EqualizeRow2,
                        AccountingDateEqualsDocDate = p.AccountingDateEqualsDocDate,
                        TreatmentLocked = p.TreatmentLocked,
                        InferTreatmentFromAmounts = p.InferTreatmentFromAmounts,
                        ForeignHeaderOnly = p.ForeignHeaderOnly,
                    },
                },
                // „Зареди от клиент" — the other PURCHASES clients only.
                copySources = PurchaseAppState.Clients.Where(x => x.Id != c.Id)
                                                       .Select(x => new { id = x.Id, name = x.Name }).ToList(),
                defaultTreatmentId = c.DefaultTreatment.Id,
                canDelete = PurchaseAppState.Clients.Count > 1,
            };
        }

        // „Зареди настройките" — a deep clone of the source's dictionary for the
        // dialog to show; nothing is saved until „Запази".
        public static object CopySource(long sourceId)
        {
            var src = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            return new
            {
                name = src.Name,
                payments = src.PaymentDefinitions.Select(p =>
                {
                    var d = ToDto(new PurchasePaymentDefinition(p));   // copy-ctor resets Id to 0
                    d.Id = 0;
                    return d;
                }).ToList(),
            };
        }

        // btnOk_Click → CommitChanges(includeIdentity: true) → Save, then the
        // main form's re-seed and rebuild (btnClientSettings_Click).
        public static object SaveSettings(Workspace ws, PurchaseSettingsDto dto)
        {
            var c = PurchaseAppState.ActiveClient;
            if (c == null || dto == null) throw new ApiException("Няма избран клиент.");

            // ----- SaveClientTab -----
            string name = (dto.Name ?? "").Trim();
            if (name.Length == 0)
                throw new ApiException("Въведете име на клиента.", "Настройки");

            string eik = CoreParser.ExtractDigits(dto.Eik ?? "");
            if (eik.Length == 0)
                throw new ApiException("Въведете ЕИК.", "Настройки");

            decimal folder;
            if (!CoreParser.TryParseFolder(dto.FolderText, out folder))
                throw new ApiException("Невалидна счетоводна папка.", "Настройки");

            // ----- ValidateOperationNameLengths -----
            var problems = new List<string>();
            foreach (var pd in dto.Payments ?? new List<PurchasePaymentDto>())
            {
                int mainLen = pd.MainOperationName == null ? 0 : pd.MainOperationName.Length;
                int cashLen = pd.CashOperationName == null ? 0 : pd.CashOperationName.Length;

                if (mainLen > PurchasesGrid.OperationNameMaxLength)
                    problems.Add("  • „" + pd.Name + "“ — „Име на счет. операция“: " + mainLen + " символа");
                if (cashLen > PurchasesGrid.OperationNameMaxLength)
                    problems.Add("  • „" + pd.Name + "“ — „2-ра статия Име Операция“: " + cashLen + " символа");
            }
            if (problems.Count > 0)
                throw new ApiException(
                    "Следните полета надвишават лимита от " + PurchasesGrid.OperationNameMaxLength + " символа:\n\n" +
                    string.Join("\n", problems) + "\n\n" +
                    "Моля съкратете стойностите преди да запазите.",
                    "Невалидна дължина");

            // ----- write everything onto the live client -----
            c.Name = name;
            c.Bulstat = eik;
            c.VatNumber = "BG" + eik;
            c.FolderId = folder;

            // Начини на плащане: the list the dialog holds becomes the list.
            var pds = c.PaymentDefinitions;
            pds.RaiseListChangedEvents = false;
            try
            {
                pds.Clear();
                foreach (var pd in dto.Payments ?? new List<PurchasePaymentDto>())
                {
                    var p = new PurchasePaymentDefinition(pd.Name ?? "", new List<string>())
                    {
                        Id = pd.Id,
                        ExactMatch = pd.ExactMatch,
                        ExpenseAccount = pd.ExpenseAccount,
                        ExpenseSubAccount = pd.ExpenseSubAccount,
                        PayableAccount = pd.PayableAccount,
                        PayableSubAccount = pd.PayableSubAccount,
                        CashAccount = pd.CashAccount,
                        CashSubAccount = pd.CashSubAccount,
                        HasSecondStatement = pd.HasSecondStatement,
                        MainOperationCode = pd.MainOperationCode,
                        MainOperationName = pd.MainOperationName,
                        CashOperationCode = pd.CashOperationCode,
                        CashOperationName = pd.CashOperationName,
                    };
                    p.KeywordsText = pd.Keywords ?? "";
                    pds.Add(p);
                }
            }
            finally
            {
                pds.RaiseListChangedEvents = true;
                pds.ResetBindings();
            }

            // ДДС третирания are edited IN PLACE — rows hold references to these
            // very objects — matched by their immutable Id.
            if (dto.Treatments != null)
            {
                foreach (var t in c.Treatments)
                {
                    var input = dto.Treatments.FirstOrDefault(x => x.Id == t.Id);
                    if (input == null) continue;
                    t.Label = input.Label ?? "";
                    t.IsVisible = input.IsVisible;
                    t.IsDefault = input.IsDefault;
                }

                // Exactly one default; a default must also be selectable
                // (gridTreatments_CellValueChanged).
                var def = c.Treatments.FirstOrDefault(t => t.IsDefault);
                if (def != null)
                {
                    foreach (var t in c.Treatments) if (!ReferenceEquals(t, def)) t.IsDefault = false;
                    def.IsVisible = true;
                }
            }

            // Третиране по доставчик — mutated in place so the client's lookup
            // index (wired to this list's ListChanged) is dropped.
            if (dto.Suppliers != null)
            {
                var st = c.SupplierTreatments;
                st.Clear();
                foreach (var s in dto.Suppliers)
                    st.Add(new PurchaseSupplierTreatment(s.SupplierKey ?? "", s.SupplierName ?? "", s.TreatmentId));
            }

            // ----- SavePreferencesTab -----
            var prefs = c.Preferences ?? new PurchasePreferences();
            if (dto.Prefs != null)
            {
                prefs.IncludeQuantities = dto.Prefs.IncludeQuantities;
                prefs.EqualizeRow2 = dto.Prefs.EqualizeRow2;
                prefs.AccountingDateEqualsDocDate = dto.Prefs.AccountingDateEqualsDocDate;
                prefs.TreatmentLocked = dto.Prefs.TreatmentLocked;
                prefs.InferTreatmentFromAmounts = dto.Prefs.InferTreatmentFromAmounts;
                prefs.ForeignHeaderOnly = dto.Prefs.ForeignHeaderOnly;
            }
            c.Preferences = prefs;

            // Guarantee exactly one default even if the user unticked them all.
            bool anyDefault = c.Treatments.Any(t => t.IsDefault);
            if (!anyDefault && c.Treatments.Count > 0)
            {
                c.Treatments[0].IsDefault = true;
                c.Treatments[0].IsVisible = true;
            }

            try { PurchaseRepository.Save(c); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            // Settings may have changed accounts, operations, folder, treatment
            // visibility or the default — re-seed and rebuild.
            if (PurchaseAppState.CurrentData != null)
                PurchaseAppState.CurrentData.RecalculateAll();

            return PurchasesGrid.State(ws);
        }

        // btnDeleteClient_Click — behind the lock toggle and a confirmation in
        // the browser; the settings dialog then closes as if saved.
        public static object DeleteClient(Workspace ws, long clientId)
        {
            var client = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == clientId);
            if (client == null) throw new ApiException("Клиентът не е намерен.");

            if (PurchaseAppState.Clients.Count <= 1)
                throw new ApiException("Трябва да остане поне един клиент.", "Изтриване");

            try { PurchaseRepository.Delete(client); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }

            PurchaseAppState.Clients.Remove(client);
            if (PurchaseAppState.ActiveClient == client && PurchaseAppState.Clients.Count > 0)
                PurchaseAppState.ActiveClient = PurchaseAppState.Clients[0];

            if (PurchaseAppState.CurrentData != null)
                PurchaseAppState.CurrentData.RecalculateAll();
            return PurchasesGrid.State(ws);
        }

        // ================= Колони (PurchaseColumnSettingsForm) =================

        private static List<PurchaseColumnDto> ToColumnDtos(IEnumerable<ColumnPreference> prefs)
        {
            var list = new List<PurchaseColumnDto>();
            foreach (var p in prefs.OrderBy(p => p.OrderIndex))
            {
                var spec = PurchaseGridColumnCatalog.Find(p.ColumnName);
                if (spec == null) continue;
                list.Add(new PurchaseColumnDto { Key = p.ColumnName, Header = spec.HeaderText, Visible = p.IsVisible });
            }
            return list;
        }

        public static object Columns()
        {
            var active = PurchaseAppState.ActiveClient;
            if (active == null) throw new ApiException("Няма избран клиент.");
            // Reconcile first so newly-added catalog columns appear for a client
            // saved before they existed, and stale ones drop out.
            var prefs = PurchaseGridColumnCatalog.Reconcile(active.ColumnPreferences);
            return new
            {
                target = active.Name,
                columns = ToColumnDtos(prefs),
                sources = PurchaseAppState.Clients.Where(c => c.Id != active.Id)
                                                  .Select(c => new { id = c.Id, name = c.Name }).ToList(),
            };
        }

        public static object ColumnsFrom(long sourceId)
        {
            var src = PurchaseAppState.Clients.FirstOrDefault(c => c.Id == sourceId);
            if (src == null) throw new ApiException("Клиентът не е намерен.");
            var copied = PurchaseGridColumnCatalog.Reconcile(
                (src.ColumnPreferences ?? new List<ColumnPreference>())
                    .Select(p => new ColumnPreference(p.ColumnName, p.IsVisible, p.OrderIndex)).ToList());
            return new { columns = ToColumnDtos(copied) };
        }

        // btnColumnSettings_Click — store the profile and persist the client.
        public static object SaveColumns(Workspace ws, List<PurchaseColumnDto> columns)
        {
            var active = PurchaseAppState.ActiveClient;
            if (active == null) throw new ApiException("Няма избран клиент.");

            var prefs = new List<ColumnPreference>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int i = 0;
            foreach (var c in columns ?? new List<PurchaseColumnDto>())
            {
                if (c == null || PurchaseGridColumnCatalog.Find(c.Key) == null || !seen.Add(c.Key)) continue;
                prefs.Add(new ColumnPreference(c.Key, c.Visible, i++));
            }
            active.ColumnPreferences = PurchaseGridColumnCatalog.Reconcile(prefs);

            try { PurchaseRepository.Save(active); }
            catch (Exception ex)
            {
                RequestNotices.Error("Грешка", "Грешка при запис на колоните: " + ex.Message);
            }
            return PurchasesGrid.State(ws);
        }

        // ================= Дневник покупки — преглед (Приложение № 11) =================

        private const int AmountWidth = 128;   // PurchaseDiaryPreviewForm.WidthFor

        public static LedgerViewDto DiaryPreview(bool ignoreForeign)
        {
            var data = PurchaseAppState.CurrentData;
            var client = PurchaseAppState.ActiveClient;
            if (data == null || data.Items.Count == 0)
                throw new ApiException("Няма заредени данни за преглед. Първо импортирайте файл.", "Дневник покупки");

            // The what-if checkbox is offered only when there is something to
            // bypass — decided on the REAL build (with no bypass).
            var real = PurchaseDiaryPreviewBuilder.Build(data, client);
            bool hasForeign = real.ExcludedBy(PurchaseDiaryExclusion.Foreign) > 0;
            var preview = ignoreForeign && hasForeign ? PurchaseDiaryPreviewBuilder.Build(data, client, true) : real;

            var specs = PurchaseDiaryColumns.All;
            var columns = Ledger.Columns(specs);
            foreach (var col in columns) if (col.IsAmount) col.Width = AmountWidth;

            // HeaderStripText — documents FIRST and unqualified.
            string line2 = "Документи: " + preview.Rows.Count;
            if (preview.SkippedDocuments > 0)
                line2 += "   (в дневника: " + preview.DiaryRowCount
                       + "   ·   зачертани, извън дневника: "
                       + preview.SkippedDocuments + ")";
            if (preview.ForeignCheckBypassed)
                line2 += "        ⚠ ПРЕГЛЕД „като български“ — НЕ е това, което ще се запише";

            var view = new LedgerViewDto
            {
                Title = "Дневник покупки — преглед (Приложение № 11)",
                HeaderStrip = "ИН по ЗДДС: " + Ledger.Dash(preview.VatNumber)
                            + "        Задължено лице: " + Ledger.Dash(preview.CompanyName)
                            + "        Данъчен период: " + Ledger.Dash(preview.TaxPeriod)
                            + "\n" + line2,
                Hint = "Зачертан ред = документът е изнесен, но НЕ влиза в дневника — показан е, "
                     + "за да съвпада броят редове с броя документи.\n"
                     + "Кликнете заглавие за сортиране. Задръжте мишката върху заглавие "
                     + "за пълното описание по Приложение № 11 и клетката от справката-декларация.",
                Columns = columns,
            };

            foreach (var r in preview.Rows)
            {
                var row = Ledger.Row(r, specs);
                if (!r.InDiary)
                {
                    row.Struck = true;
                    row.Note = r.Exclusion == PurchaseDiaryExclusion.Foreign
                        ? "Чужд контрагент — във файла влизат само статия 1 и 2."
                        : "„Не влиза в дневник покупки“ — записва се във файла, но не и в дневника.";
                }
                else if (!r.ValueOk)
                {
                    // The whole bucket group, not one cell: the row's value is
                    // wrong as a set (FailedColumns).
                    row.Failed = PurchaseDiaryPreviewRow.ValueColumns
                        .Select(c => c.ToString(CultureInfo.InvariantCulture)).ToList();
                }
                view.Rows.Add(row);
            }

            // Totals row (BuildTotalsRow) — over the in-diary rows only.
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

            // Line 1 — the value control (RenderValueControl).
            int good = 0, totalRows = 0;
            foreach (var r in preview.DiaryRows) { totalRows++; if (r.ValueOk) good++; }
            decimal declared = 0m;
            foreach (var c in PurchaseDiaryPreviewRow.ValueColumns) declared += preview.Total(c);
            view.Controls.Add(Ledger.Comparison("стойност", "к.9+10+11+12+13",
                                                preview.TotalGross, declared, good, totalRows));

            // Line 2 — the справка-декларация map (RenderDeclarationMap).
            view.Controls.Add(new LedgerControl
            {
                Ok = true,
                Text = "СД:  кл.30 " + Formats.Money(preview.Total(9))
                     + "  ·  кл.31 " + Formats.Money(preview.Total(10))
                     + "  ·  кл.41 " + Formats.Money(preview.Total(11))
                     + "  ·  кл.32 " + Formats.Money(preview.Total(12))
                     + "  ·  кл.42 " + Formats.Money(preview.Total(13))
                     + "  ·  кл.43 " + Formats.Money(preview.Total(14))
                     + "  ·  кл.33 " + Formats.Money(preview.Total(15)),
            });

            // StatusWarnings.
            if (preview.ForeignCheckBypassed)
                view.Warnings.Add("⚠ РЕЖИМ „както ако бяха български“ — чуждите контрагенти са показани "
                                + "в дневника, за да се види къде БИХА попаднали. Това НЕ е съдържанието "
                                + "на файла: при експорт за тях излизат само статия 1 и 2. "
                                + "Нищо не е променено в данните.");

            if (preview.Rows.Count == 0)
                view.Warnings.Add("Няма документи за преглед.");

            int byTreatment = preview.ExcludedBy(PurchaseDiaryExclusion.Treatment);
            if (byTreatment > 0)
                view.Warnings.Add("⚠ " + byTreatment
                                + " зачертани реда: третиране „Не влиза в дневник покупки“ — "
                                + "записват се във файла (статия 1, 2 и STTV), но НЕ влизат в дневника "
                                + "и не участват в сумите.");

            int byForeign = preview.ExcludedBy(PurchaseDiaryExclusion.Foreign);
            if (byForeign > 0)
                view.Warnings.Add("⚠ " + byForeign
                                + " зачертани реда: ЧУЖД контрагент — във файла влизат само статия 1 и 2. "
                                + "ДДС-то се декларира с отделен „протокол за самоначисляване на ДДС“, "
                                + "затова тези документи не са в този дневник.");

            int failures = preview.ValueFailures;
            if (failures > 0)
                view.Warnings.Add("⚠ " + failures + " документа не разпределят цялата си стойност в к.9–13 "
                                + "(най-често обратно начисляване по чл.163а, което не пълни колона) — "
                                + "проверете ги преди да подадете дневника.");

            int credits = preview.Rows.Count(r => DocTypes.Current.IsNegativeCode(r.DocTypeCode));
            if (credits > 0)
                view.Warnings.Add("Кредитни известия: " + credits + " — отразени с отрицателен знак.");

            view.Extra = new Dictionary<string, object>
            {
                { "hasForeign", hasForeign },
                { "bypass", preview.ForeignCheckBypassed },
                { "documents", preview.Rows.Count },
                { "inDiary", preview.DiaryRowCount },
            };
            return view;
        }
    }
}
