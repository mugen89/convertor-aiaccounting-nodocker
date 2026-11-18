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
    // The dynamic import — PurchaseDynamicImportForm (template store, the
    // mapped „Импорт") followed by PurchaseForm.btnImport_Click (drop the
    // artifacts, fill blank identifiers, park the blank-ЕИК rows, one
    // consolidated post-import dialog). Every step in the desktop's order.
    public static class PurchasesImport
    {
        // ===== the mapping dialog's data =====

        public static object DynamicFields()
        {
            return new
            {
                fields = DynamicImportSupport.Fields(PurchaseDynamicTargetFields.All),
                templates = LoadTemplates(),
            };
        }

        public static List<TemplateDto> LoadTemplates()
        {
            try { return PurchaseRepository.LoadAllTemplates().Select(DynamicImportSupport.ToDto).ToList(); }
            catch (Exception ex)
            {
                RequestNotices.Error("Грешка", "Грешка при четене на шаблоните: " + ex.Message);
                return new List<TemplateDto>();
            }
        }

        // „Запази" (the selected template) / „Запази като…" (a new one).
        public static object SaveTemplate(TemplateDto dto, bool asNew)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                throw new ApiException("Въведете име на шаблона.", "Динамичен импорт (Разходи)");

            string name = dto.Name.Trim();
            if (asNew || dto.Id == 0)
            {
                // PurchaseImportTemplates.Name is UNIQUE — say so before the
                // database does.
                List<ImportTemplate> existing;
                try { existing = PurchaseRepository.LoadAllTemplates(); }
                catch { existing = new List<ImportTemplate>(); }
                if (existing.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiException("Вече има шаблон с това име.", "Динамичен импорт (Разходи)");
                dto.Id = 0;
            }

            var t = DynamicImportSupport.FromDto(dto);
            t.Name = name;
            foreach (var m in t.Mappings) m.TemplateId = t.Id;

            try { PurchaseRepository.SaveTemplate(t); }
            catch (Exception ex) { throw new ApiException("Грешка при запис: " + ex.Message, "Грешка"); }

            if (!asNew)
                RequestNotices.Info("Динамичен импорт (Разходи)", "Шаблонът „" + t.Name + "“ е запазен.");
            return new { id = t.Id, templates = LoadTemplates() };
        }

        public static object DeleteTemplate(long id)
        {
            try { PurchaseRepository.DeleteTemplate(id); }
            catch (Exception ex) { throw new ApiException("Грешка при изтриване: " + ex.Message, "Грешка"); }
            return new { templates = LoadTemplates() };
        }

        private static bool TemplateMaps(ImportTemplate template, string targetField)
        {
            if (template == null || template.Mappings == null) return false;
            foreach (var m in template.Mappings)
                if (m != null && m.TargetField == targetField) return true;
            return false;
        }

        // ===== „Импорт" =====

        public static object DynamicImport(Workspace ws, UploadedFile file, TemplateDto dto)
        {
            if (PurchaseAppState.ActiveClient == null)
                throw new ApiException("Първо изберете клиент.", "Импорт");

            var t = DynamicImportSupport.FromDto(dto);
            foreach (var m in t.Mappings) m.TemplateId = t.Id;

            // The dialog keeps Import disabled until every mandatory field is
            // mapped (UpdateImportEnabled); re-checked here so the rule does not
            // live only in the browser.
            var missing = PurchaseDynamicTargetFields.All
                .Where(f => f.IsMandatory && !TemplateMaps(t, f.Key))
                .Select(f => f.DisplayName).ToList();
            if (missing.Count > 0)
                throw new ApiException("Не са маркирани задължителните полета: " + string.Join(", ", missing) + ".",
                                       "Динамичен импорт (Разходи)");

            // ----- PurchaseDynamicImportForm.btnImport_Click -----
            var strategy = new PurchaseExcelDynamicImport(t);
            var data = strategy.Import(file.Path);

            if (data == null || data.Count == 0)
                throw new ApiException(
                    "Не бяха прочетени редове. Проверете заглавния ред и маркировките.",
                    "Динамичен импорт (Разходи)");

            // Seed the accounting fields (Дт/Кт сметки, аналитичност, ДДС
            // третиране) from the client's settings — they are not importable,
            // so this is their only source until the user edits the grid.
            data.RecalculateAll();

            bool vatFallback = strategy.VatFromEikFallback;

            // ----- PurchaseForm.btnImport_Click -----
            bool eikMapped = TemplateMaps(t, PurchaseDynamicTargetFields.CounterpartyEIK);

            // The ЕИК leg is waived unconditionally: rows missing only an ЕИК
            // are documents we can still rescue, parked below rather than dropped.
            int dropped = data.RemoveInvalidRows(false);

            PurchaseAppState.CurrentData = data;
            PurchaseAppState.CurrentTemplate = t;
            PurchaseAppState.VatFromEikFallback = vatFallback;

            // Fill blank ЕИК / ДДС № from what the client already knows — BEFORE
            // Capture, so known suppliers are never parked in the first place.
            int autoFilled = 0;
            if (PurchaseAppState.ActiveClient != null)
            {
                var resolver = new PurchaseIdentityResolver(PurchaseAppState.ActiveClient, data);
                foreach (var kv in resolver.FillBlanks(data.Items))
                    autoFilled += kv.Value;
            }

            PurchaseAppState.MissingEik.Capture(data, eikMapped);
            int parked = PurchaseAppState.MissingEik.Count;

            // The undo journal points at the rows that were just discarded.
            ws.Undo.Clear();

            WarnAfterImport(t, vatFallback, dropped, data.Count, parked, autoFilled);

            // Open the review dialog straight away when everything landed in the
            // holding area — otherwise the user faces an empty grid with no
            // obvious explanation.
            bool openMissingEik = parked > 0 && data.Count == 0;
            return new { result = new { openMissingEik, parked, kept = data.Count }, state = PurchasesGrid.State(ws) };
        }

        // One consolidated post-import dialog (PurchaseForm.WarnAfterImport).
        private static void WarnAfterImport(ImportTemplate template, bool vatFallback, int dropped, int kept, int parked, int autoFilled)
        {
            var notes = new List<string>();

            if (dropped > 0)
                notes.Add("• Пропуснати " + dropped +
                          " реда без № документ или валидна дата (междинни суми / празни редове).");

            if (autoFilled > 0)
                notes.Add("• " + autoFilled + " реда получиха ЕИК/ДДС № автоматично "
                          + "(от речника „Доставчици“ или от други редове на файла).");

            if (parked > 0)
                notes.Add("• " + parked + " реда са без ЕИК и са задържани извън таблицата. "
                          + "Отворете „Редове без ЕИК“ → „Попълни по доставчик…“, за да въведете ЕИК "
                          + "веднъж на доставчик — нищо не е изтрито.");

            if (vatFallback)
                notes.Add("• За част от редовете „ДДС №“ е попълнен от ЕИК — проверете жълто оцветената колона.");

            if (!TemplateMaps(template, PurchaseDynamicTargetFields.RawPaymentType))
            {
                notes.Add("• Колоната „Начин на плащане“ не е маркирана — задайте я масово от лентата, "
                          + "иначе сметките остават празни и Generate е блокиран.");
            }
            else
            {
                // Matching is one-to-one, so the strings listed here are literally
                // the names that have to exist in the dictionary.
                var unmatched = UnmatchedPaymentStrings();
                if (unmatched.Count > 0)
                {
                    notes.Add("• Неразпознат начин на плащане — тези редове са без сметки:"
                              + "\n    " + string.Join("\n    ", unmatched)
                              + "\n"
                              + "    Разпознаването е ЕДНО КЪМ ЕДНО: добавете всеки от изписите като нов ред в "
                              + "„Настройки клиент“ → „Начини на плащане“ („Добави ред“, колона „Начин на плащане“), "
                              + "или задайте плащането масово от лентата.");
                }
            }

            // ДДС третиране is never imported from the file — naming the split
            // tells the user how many rows still need looking at.
            int fromDict = 0, fromAmounts = 0;
            foreach (var r in PurchaseAppState.CurrentData.Items)
            {
                if (r.TreatmentFromSupplier) fromDict++;
                else if (r.TreatmentFromAmounts) fromAmounts++;
            }

            string defLabel = PurchaseAppState.ActiveClient != null
                ? PurchaseAppState.ActiveClient.DefaultTreatment.Label : "";
            int onDefault = kept - fromDict - fromAmounts;

            var legs = new List<string>();
            if (fromDict > 0) legs.Add(fromDict + " от речника по доставчик");
            if (fromAmounts > 0) legs.Add(fromAmounts + " по сумите");
            if (onDefault > 0) legs.Add(onDefault + " с „" + defLabel + "“");

            notes.Add("• ДДС третиране: " + string.Join(", ", legs) + ".");

            // Rows the amounts could not classify are the ones worth a look.
            var oddRates = OddRateRows();
            if (oddRates.Count > 0)
            {
                notes.Add("• Нестандартна ставка ДДС (нито 0%, нито 20%) — тези редове са с "
                          + "„Частичен данъчен кредит“ по подразбиране, проверете ги:"
                          + "\n    "
                          + string.Join("\n    ", oddRates));
            }

            // Foreign counterparties are truncated to Row 1 + Row 2 — said at
            // import time, not discovered in the ledger preview.
            var client2 = PurchaseAppState.ActiveClient;
            if (client2 != null && client2.ForeignHeaderOnly)
            {
                int foreign = 0;
                foreach (var r in PurchaseAppState.CurrentData.Items)
                    if (!r.CounterpartyIsBulgarian) foreign++;

                if (foreign > 0)
                    notes.Add("• " + foreign + " реда са с ЧУЖД контрагент — за тях във файла влизат "
                              + "само статия 1 и 2. ДДС-то се декларира с отделен „протокол за "
                              + "самоначисляване на ДДС“. (Изключва се от „Настройки клиент“.)");
            }

            int docs = PurchaseAppState.CurrentData.DistinctDocumentCount;
            string head = "Заредени " + kept + " реда → " + docs + " документа.";

            if (notes.Count == 0)
            {
                RequestNotices.Info("Импорт", head);
                return;
            }

            RequestNotices.Warning("Импорт — обърнете внимание", head + "\n\n" + string.Join("\n", notes));
        }

        private const int MaxUnmatchedListed = 8;

        // Rows whose ДДС is neither zero nor the standard rate, grouped by the
        // rate they actually carry (PurchaseForm.OddRateRows).
        private static List<string> OddRateRows()
        {
            var result = new List<string>();
            var data = PurchaseAppState.CurrentData;
            var client = PurchaseAppState.ActiveClient;
            if (data == null || client == null || !client.InferTreatmentFromAmounts) return result;

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var r in data.Items)
            {
                if (!r.TreatmentFromAmounts) continue;
                if (r.Treatment == null
                    || r.Treatment.Id != PurchaseTreatmentInference.IdPartialCredit) continue;

                decimal? rate = r.EffectiveVatRate;
                string key = rate.HasValue
                    ? (rate.Value * 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%"
                    : "(без основа)";

                int n;
                if (!counts.TryGetValue(key, out n)) order.Add(key);
                counts[key] = n + 1;
            }

            foreach (var key in order)
            {
                if (result.Count >= MaxUnmatchedListed)
                {
                    result.Add("… и още " + (counts.Count - MaxUnmatchedListed) + " ставки");
                    break;
                }
                result.Add("„" + key + "“ — " + counts[key] + " реда");
            }

            return result;
        }

        // Distinct payment strings in the loaded rows that matched NO entry in
        // the client's dictionary, with a row count each
        // (PurchaseForm.UnmatchedPaymentStrings).
        private static List<string> UnmatchedPaymentStrings()
        {
            var result = new List<string>();
            var data = PurchaseAppState.CurrentData;
            if (data == null) return result;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var r in data.Items)
            {
                if (r.PaymentMatched) continue;
                string key = string.IsNullOrWhiteSpace(r.RawPaymentType)
                    ? "(празно)"
                    : r.RawPaymentType.Trim();
                int n;
                if (!counts.TryGetValue(key, out n)) order.Add(key);
                counts[key] = n + 1;
            }

            foreach (var key in order)
            {
                if (result.Count == MaxUnmatchedListed)
                {
                    result.Add("… и още " + (counts.Count - MaxUnmatchedListed) + " различни");
                    break;
                }
                result.Add("„" + key + "“ — " + counts[key] + " реда");
            }

            return result;
        }
    }
}
