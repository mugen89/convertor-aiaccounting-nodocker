using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Protocols
{
    public sealed class ProtocolTemplateSaveRequest
    {
        public TemplateDto Template { get; set; }
        public bool AsNew { get; set; }
    }

    public sealed class ProtocolDynamicRunRequest
    {
        public string Token { get; set; }
        public TemplateDto Template { get; set; }
    }

    public sealed class ProtocolMissingEikRowInput
    {
        public int Id { get; set; }
        public string Eik { get; set; }
        public string Vat { get; set; }
        public bool Include { get; set; }
    }

    public sealed class ProtocolMissingEikRequest
    {
        public List<ProtocolMissingEikRowInput> Rows { get; set; }
        public bool Accept { get; set; }
    }

    // ProtocolDynamicImportForm + ProtocolForm.btnImport_Click, and the
    // временна таблица (ProtocolMissingEikForm + btnMissingEik_Click).
    public static class ProtocolsImport
    {
        // ===== dynamic import: fields + templates (a separate store) =====

        public static object DynamicFields()
        {
            return new
            {
                fields = DynamicImportSupport.Fields(ProtocolDynamicTargetFields.All),
                templates = LoadTemplates(),
            };
        }

        public static List<TemplateDto> LoadTemplates()
        {
            return ProtocolRepository.LoadAllTemplates().Select(DynamicImportSupport.ToDto).ToList();
        }

        // btnSaveTemplate_Click / btnSaveAsTemplate_Click.
        public static object SaveTemplate(TemplateDto dto, bool asNew)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                throw new ApiException("Въведете име на шаблона.", "Динамичен импорт (Протоколи)");

            string name = dto.Name.Trim();
            var existing = ProtocolRepository.LoadAllTemplates();
            if (asNew || dto.Id == 0)
            {
                // ProtocolImportTemplates.Name is UNIQUE — say so instead of
                // letting the INSERT fail.
                if (existing.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiException("Вече има шаблон с това име.", "Динамичен импорт (Протоколи)");
                dto.Id = 0;
            }
            else if (!existing.Any(x => x.Id == dto.Id))
            {
                throw new ApiException("Шаблонът не е намерен.", "Динамичен импорт (Протоколи)");
            }

            var t = DynamicImportSupport.FromDto(dto);
            t.Name = name;
            try { ProtocolRepository.SaveTemplate(t); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            return new { id = t.Id, templates = LoadTemplates() };
        }

        // btnDeleteTemplate_Click (the browser has asked).
        public static object DeleteTemplate(long id)
        {
            try { ProtocolRepository.DeleteTemplate(id); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { templates = LoadTemplates() };
        }

        private static bool Maps(ImportTemplate t, string field)
        {
            return t?.Mappings != null && t.Mappings.Any(m => m != null && m.TargetField == field);
        }

        // ===== Импорт =====

        // ProtocolDynamicImportForm.btnImport_Click (with the dialog's own
        // Import gate: every mandatory field AND at least one amount mapped),
        // then ProtocolForm.btnImport_Click step by step, in its order.
        public static object DynamicImport(Workspace ws, UploadedFile file, TemplateDto dto)
        {
            ProtocolsGrid.Ensure();
            var activeClient = ProtocolAppState.ActiveClient;
            if (activeClient == null) throw new ApiException("Няма избран клиент.");

            var t = DynamicImportSupport.FromDto(dto);

            var missing = ProtocolDynamicTargetFields.All
                .Where(f => f.IsMandatory && !Maps(t, f.Key))
                .Select(f => f.DisplayName).ToList();
            if (missing.Count > 0)
                throw new ApiException("Не са маркирани задължителните полета: " + string.Join(", ", missing) + ".",
                                       "Динамичен импорт (Протоколи)");

            // ProtocolDynamicImportForm.AnyAmountMapped — none of the three
            // would yield a file full of zeroes, which fails silently in
            // Счетоводство+ rather than here.
            if (!Maps(t, ProtocolDynamicTargetFields.RawAmountNet) &&
                !Maps(t, ProtocolDynamicTargetFields.RawAmountTax) &&
                !Maps(t, ProtocolDynamicTargetFields.RawAmountGross))
                throw new ApiException(AmountHint, "Динамичен импорт (Протоколи)");

            // --- ProtocolDynamicImportForm.btnImport_Click ---
            var strategy = new ProtocolExcelDynamicImport(t);
            var importedData = strategy.Import(file.Path);
            if (importedData == null || importedData.Count == 0)
                throw new ApiException("Не бяха прочетени редове. Проверете заглавния ред и маркировките.",
                                       "Динамичен импорт (Протоколи)");

            bool vatFromEikFallback = strategy.VatFromEikFallback;
            bool eikColumnMapped = Maps(t, ProtocolDynamicTargetFields.SupplierEik);

            // --- ProtocolForm.btnImport_Click ---
            var ui = ProtocolsGrid.Ui(ws);
            int count = importedData.Count;
            int num = importedData.RemoveInvalidRows();
            importedData.RecalculateAll(activeClient, ui.ProtocolDate.Date);
            int num2 = importedData.SetAllAccountingDates(ProtocolsGrid.BatchAccountingDate(ws));
            ProtocolAppState.BatchAccountingDate = ui.AccountingDate.Date;
            ProtocolAppState.BatchProtocolDate = ui.ProtocolDate.Date;
            ProtocolAppState.MissingEik.Capture(importedData, activeClient, eikColumnMapped);
            int count2 = ProtocolAppState.MissingEik.Count;
            importedData.Renumber(activeClient);
            ProtocolAppState.CurrentData = importedData;
            ProtocolAppState.CurrentTemplate = t;

            // The undo journal points at the rows that were just discarded.
            ws.Undo.Clear();

            var sb = new StringBuilder();
            sb.AppendLine("Прочетени редове: " + importedData.Count + ((num > 0) ? ("   (пропуснати " + num + " от " + count + ")") : ""));
            int num3 = importedData.CountDroppedAsBulgarian(activeClient);
            if (num3 > 0)
                sb.AppendLine().AppendLine("⚠ " + num3 + " от " + importedData.Count + " реда са с БЪЛГАРСКИ контрагент и НЯМА да влязат във файла (няма какво да се самоначислява). Те са сиви в таблицата и не заемат номера.");
            if (num2 > 0)
                sb.AppendLine().AppendLine("⚠ " + num2 + " реда са с документ СЛЕД счетоводната дата и поеха собствената си дата — пакетът попада в два данъчни периода.");
            if (count2 > 0)
                sb.AppendLine().AppendLine("⚠ " + count2 + " реда са без ЕИК и без ДДС № и СА ОТДЕЛЕНИ във временната таблица — не са в таблицата и няма да влязат във файла. Натиснете „Редове без ЕИК“, за да ги допълните и върнете.");
            if (vatFromEikFallback)
                sb.AppendLine().AppendLine("⚠ За част от редовете ДДС № е взет от ЕИК. Контрагентът по протокол е ЧУЖД доставчик — проверете колоната „ДДС № доставчик“.");
            int num4 = importedData.Items.Count(r => r.Ground != null && !r.Ground.Verified);
            if (num4 > 0)
                sb.AppendLine().AppendLine("⚠ " + num4 + " реда са с основание, чиито параметри още не са потвърдени срещу приет файл. Проверете ги в двата прегледа на дневниците.");
            // Not on the desktop: an unclassified row now blocks Generate, so
            // the import says how many arrived that way.
            int unclassified = importedData.Items.Count(r => r.Ground == null);
            if (unclassified > 0)
                sb.AppendLine().AppendLine("⚠ " + unclassified + " реда са без основание — маркерът им липсва или не съвпада с „Основания и маркери“. Задайте им маркер преди генериране.");
            RequestNotices.Info("Импорт на протоколи", sb.ToString().TrimEnd());

            return new { result = new { missingEik = count2 }, state = ProtocolsGrid.State(ws) };
        }

        // lblAmountHint, worded with the current target names.
        public const string AmountHint =
            "⚠ Свържете поне една от сумите — „Обща сума по документа“, „Без ДДС“ или „ДДС по документа“. " +
            "Данъкът по протокола се изчислява по ставката.";

        // ===== Временна таблица (ProtocolMissingEikForm) =====

        private static string Callout(bool eikColumnMapped)
        {
            return eikColumnMapped
                ? "Тези редове са без ЕИК и без ДДС № и НЕ са в таблицата. Въведете единия идентификатор, отметнете реда и натиснете „Добави отметнатите“. Останалите остават тук — нищо не се губи."
                : "Шаблонът за импорт няма маркирана колона „ЕИК“, затова редовете без ДДС № останаха без идентификатор и НЕ са в таблицата. Въведете ЕИК или ДДС №, отметнете и добавете. Останалите остават тук — нищо не се губи.";
        }

        public static object MissingEik(Workspace ws)
        {
            var store = ProtocolAppState.MissingEik;
            var rows = store.Pending.Select(r =>
            {
                string eik = (r.SupplierEik ?? "").Trim();
                string vat = (r.SupplierVat ?? "").Trim();
                return new
                {
                    id = ws.Rows.IdOf(r),
                    eik,
                    vat,
                    // Blank on the first pass; a draft left by a previous visit
                    // comes back pre-ticked (MissingEikRow's constructor).
                    include = eik.Length > 0 || vat.Length > 0,
                    docTypeStr = r.DocTypeStr ?? "",
                    documentNo = r.DocumentNo ?? "",
                    docDate = r.DocumentDate.HasValue ? r.DocumentDate.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "",
                    supplierName = r.SupplierName ?? "",
                    marker = r.Marker ?? "",
                    vatRate = r.VatRateDisplay ?? "",
                    amountGross = Formats.Number(r.AmountGross, "0.00"),
                    amountNet = Formats.Number(r.AmountNet, "0.00"),
                    amountTax = Formats.Number(r.AmountTax, "0.00"),
                };
            }).ToList();
            return new { callout = Callout(store.EikColumnMapped), rows };
        }

        // btnFillFromImport_Click — fill from the OTHER rows of this import,
        // matched on the supplier name. Works on the dialog's rows (nothing is
        // written to a parked row until „Добави“ or closing).
        public static object FillFromImport(Workspace ws, ProtocolMissingEikRequest req)
        {
            var inputs = req?.Rows ?? new List<ProtocolMissingEikRowInput>();
            var data = ProtocolAppState.CurrentData;
            var identifiedRows = data != null ? data.Items : new List<ProtocolRow>();

            var known = new Dictionary<string, ProtocolRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in identifiedRows)
            {
                string key = (r.SupplierName ?? "").Trim();
                if (key.Length == 0) continue;
                if (string.IsNullOrWhiteSpace(r.SupplierEik) && string.IsNullOrWhiteSpace(r.SupplierVat))
                    continue;
                if (!known.ContainsKey(key)) known[key] = r;
            }

            int filled = 0;
            foreach (var input in inputs)
            {
                bool hasIdentifier = !string.IsNullOrWhiteSpace(input.Eik) || !string.IsNullOrWhiteSpace(input.Vat);
                if (hasIdentifier) continue;   // never overwrite what is there

                var row = ws.Rows.Find<ProtocolRow>(input.Id);
                if (row == null) continue;
                string key = (row.SupplierName ?? "").Trim();
                ProtocolRow src;
                if (key.Length == 0 || !known.TryGetValue(key, out src)) continue;

                if (!string.IsNullOrWhiteSpace(src.SupplierEik)) input.Eik = src.SupplierEik.Trim();
                if (!string.IsNullOrWhiteSpace(src.SupplierVat)) input.Vat = src.SupplierVat.Trim();
                if (string.IsNullOrWhiteSpace(input.Eik) && string.IsNullOrWhiteSpace(input.Vat)) continue;

                input.Include = true;
                filled++;
            }

            if (filled == 0)
                RequestNotices.Info("Попълване от импорта",
                    "Няма какво да се попълни — никой от тези доставчици не се среща с идентификатор в останалите редове на импорта." +
                    Environment.NewLine + Environment.NewLine + "Въведете ЕИК или ДДС № ръчно.");
            else
                RequestNotices.Info("Попълване от импорта",
                    "Попълнени " + filled + " реда от останалите редове на импорта." +
                    Environment.NewLine + Environment.NewLine + "Прегледайте ги и натиснете „Добави отметнатите“.");

            return new { filled, rows = inputs };
        }

        // „Добави отметнатите в таблицата“ (accept = true: btnAdd_Click, then
        // btnMissingEik_Click's Accept) or closing (accept = false: the
        // OnFormClosing drafts). Nothing is destructive either way.
        public static object SaveMissingEik(Workspace ws, ProtocolMissingEikRequest req)
        {
            var store = ProtocolAppState.MissingEik;
            var pending = new HashSet<ProtocolRow>(store.Pending, ReferenceEqualityComparer.Instance);
            var pairs = new List<(ProtocolRow row, ProtocolMissingEikRowInput input)>();
            foreach (var input in req?.Rows ?? new List<ProtocolMissingEikRowInput>())
            {
                var row = ws.Rows.Find<ProtocolRow>(input.Id);
                if (row == null || !pending.Contains(row)) continue;
                pairs.Add((row, input));
            }

            if (req != null && req.Accept)
            {
                var accepted = new List<ProtocolRow>();
                foreach (var p in pairs)
                {
                    bool hasEik = !string.IsNullOrWhiteSpace(p.input.Eik);
                    bool hasVat = !string.IsNullOrWhiteSpace(p.input.Vat);
                    if (!p.input.Include || !(hasEik || hasVat)) continue;

                    string eik = hasEik ? p.input.Eik.Trim() : null;
                    string vat = hasVat ? p.input.Vat.Trim() : null;

                    // Whichever is missing takes the other, the same fallback the
                    // importer applies — and the copy is cleaned.
                    p.row.SupplierEik = eik ?? vat;
                    p.row.SupplierVat = vat ?? ProtocolExcelDynamicImport.CleanIdentifier(eik);
                    accepted.Add(p.row);
                }

                if (accepted.Count == 0)
                    throw new ApiException("Няма отметнати редове с ЕИК или ДДС №." + Environment.NewLine + Environment.NewLine +
                                           "Въведете идентификатор и отметнете реда.", "Временна таблица");

                var list = store.Accept(accepted);
                RequestNotices.Info("Временна таблица",
                    "Добавени " + list.Count + " реда в таблицата." + Environment.NewLine + Environment.NewLine +
                    "Номерата НЕ са пресметнати автоматично — новите редове се връщат на местата си и ще преместят номерата след тях. Натиснете „Преномерирай“, ако още не сте подавали част от пакета.");
                return new { added = list.Count, state = ProtocolsGrid.State(ws) };
            }

            // OnFormClosing — a typed-but-not-added identifier is kept as a
            // draft; the row stays parked.
            foreach (var p in pairs)
            {
                if (!string.IsNullOrWhiteSpace(p.input.Eik)) p.row.SupplierEik = p.input.Eik.Trim();
                if (!string.IsNullOrWhiteSpace(p.input.Vat)) p.row.SupplierVat = p.input.Vat.Trim();
            }
            return new { added = 0, state = ProtocolsGrid.State(ws) };
        }
    }
}
