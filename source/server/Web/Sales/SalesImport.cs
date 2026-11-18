using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    // Form1's import runners — RunExcelImport, RunForcedExcelImport,
    // RunShtereviTxtImport, RunDynamicImport — with the OpenFileDialog replaced
    // by an uploaded file. Order of every step is the desktop's, including the
    // automatic checkpoint taken BEFORE an import replaces the grid.
    public static class SalesImport
    {
        public sealed class SourceInfo
        {
            public string Key { get; set; }
            public string Label { get; set; }
            public string Group { get; set; }          // main | others | csv
            public bool Forced { get; set; }           // asks Тип документ / Тип плащане first
            public bool MultiFile { get; set; }
            public string Accept { get; set; }
            public string Sample { get; set; }         // SampleWorkbooks file name, if any
        }

        // The pickers of ExcelImportForm, ExcelOthersImportForm and CsvImportForm,
        // in their on-screen order and with their button captions.
        public static readonly List<SourceInfo> Sources = new List<SourceInfo>
        {
            new SourceInfo { Key = "Microinvest", Label = "Микоинвест-Инвойс ПРО", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Microinvest },
            new SourceInfo { Key = "MicroinvestStoragePRO", Label = "Microinvest Склад ПРО (ф)", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.MicroinvestStoragePRO },
            new SourceInfo { Key = "MicroInvestMain", Label = "Микроинвест Инвойс ПРО -Вариант 2", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.MicroInvestMain },
            new SourceInfo { Key = "Facturirane2", Label = "Фактуриране.BG", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Facturirane2 },
            new SourceInfo { Key = "BlackSeaSoftware", Label = "Складов Софтуер GVStore PRO", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.BlackSeaSoftware },
            new SourceInfo { Key = "SkladInvoice", Label = "Складов софтуер Store", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.SkladInvoice },
            new SourceInfo { Key = "PlusMinus", Label = "Плюс-Минус", Group = "main", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.PlusMinus },
            new SourceInfo { Key = "Static", Label = "Базов Файл", Group = "main", Accept = ".xls,.xlsx" },
            new SourceInfo { Key = "Matra", Label = "Матра", Group = "others", Forced = true, Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Matra },
            new SourceInfo { Key = "Beikari", Label = "Беикъри Кингс", Group = "others", Forced = true, Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Beikari },
            new SourceInfo { Key = "Elimar", Label = "Елимар", Group = "others", Forced = true, Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Elimar },
            new SourceInfo { Key = "Notarius", Label = "Нотариус", Group = "others", Accept = ".xls,.xlsx", Sample = SampleWorkbooks.Notarius },
            new SourceInfo { Key = "Shterevi", Label = "NSIS", Group = "csv", MultiFile = true, Accept = ".txt" },
        };

        public static string SourceLabel(ExcelImportSource? source)
        {
            if (!source.HasValue) return null;
            if (source.Value == ExcelImportSource.Dynamic) return "Динамичен импорт";
            var info = Sources.FirstOrDefault(s => s.Key == source.Value.ToString());
            return info?.Label ?? source.Value.ToString();
        }

        // ===== shared steps =====

        // Best-effort by contract: a safety net that cannot be written must
        // never block the action it was protecting.
        public static void AutoCheckpoint(CheckpointStore.CheckpointKind kind, string label)
        {
            try { CheckpointStore.Save(label, kind); }
            catch { /* intentionally swallowed */ }
        }

        private static void SeedDiffBaseFromPreference()
        {
            if (AppState.CurrentData == null) return;
            bool defaultValue = AppState.ActiveClient?.Preferences?.DiffBaseDefaultValue ?? false;
            foreach (var row in AppState.CurrentData.Items)
                row.Diff_Base_Bool = defaultValue;
        }

        private static DDSDiaryDefinition DiaryById(int id)
        {
            var client = AppState.ActiveClient;
            if (client != null && client.DDSDiaryPreferences != null)
                foreach (var d in client.DDSDiaryPreferences)
                    if (d.Id == id) return d;
            return DDSDiaryDefinitions.All.Find(d => d.Id == id);
        }

        // Every source seeds the client's IsMain diary EXCEPT Елимар, whose rows
        // are tourism-margin turnover and always belong in "17-18 кол".
        private static DDSDiaryDefinition ImportSeedDiary(ExcelImportSource source)
        {
            if (source == ExcelImportSource.Elimar)
            {
                var forced = DiaryById(SalesGrid.ElimarSeedDiaryId);
                if (forced != null) return forced;
            }
            return SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary;
        }

        // A diary an import actively USES has nothing left to gain from being
        // hidden, so flip it visible and persist the flag — only for instances
        // that belong to the ACTIVE CLIENT's list (never the static seed).
        private static void EnsureSeedDiaryVisible(DDSDiaryDefinition diary)
        {
            if (diary == null || diary.IsVisible) return;

            var client = AppState.ActiveClient;
            if (client == null || client.DDSDiaryPreferences == null) return;

            bool ownedByClient = false;
            foreach (var d in client.DDSDiaryPreferences)
                if (ReferenceEquals(d, diary)) { ownedByClient = true; break; }
            if (!ownedByClient) return;

            diary.IsVisible = true;
            try { ClientRepository.Save(client); }
            catch { }
        }

        private static void Replace(Workspace ws, SourceContainerCollection data)
        {
            AutoCheckpoint(CheckpointStore.CheckpointKind.BeforeImport, "преди нов импорт");
            AppState.CurrentData = data;
            // The undo journal points at the rows that were just discarded.
            ws.Undo.Clear();
        }

        private static void NoticeIfEmpty(SourceContainerCollection data)
        {
            if (data != null && data.Count == 0)
                RequestNotices.Warning("Импорт",
                    "Не са прочетени редове от файла.\n\n" +
                    "Проверете дали е избран правилният формат и дали файлът отговаря на шаблона.");
        }

        // ===== the runners =====

        public static object RunExcelImport(Workspace ws, IImportStrategy importer, ExcelImportSource source, string path)
        {
            var data = importer.Import(path);

            data.RemoveInvalidRows();

            AppState.CurrentImportSource = source;
            // Reset Dynamic-only state so the previous import's template /
            // VAT-fallback flag don't bleed into a fixed-source import.
            AppState.CurrentDynamicTemplate = null;
            AppState.DynamicVatFromEikFallback = false;
            AppState.MissingEik.Reset();
            Replace(ws, data);
            AppState.CurrentData.RecalculateAll();
            AppState.CurrentData.SetAllDDSDiaries(SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary);
            SeedDiffBaseFromPreference();

            NoticeIfEmpty(data);
            return new { seedDiaryId = (SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary)?.Id };
        }

        // "Други формати" without a usable payment / document-type column:
        // ForcedImportValuesForm's answers are resolved first (an unresolvable
        // payment refuses the import, as the dialog refused OK), then the parse.
        public static object RunForcedExcelImport(Workspace ws, string sourceLabel,
            Func<string, string, IImportStrategy> factory, ExcelImportSource source,
            string path, bool creditNote, bool cash)
        {
            string forcedPaymentType = ResolveForcedPayment(cash);
            string forcedDocType = creditNote ? "Кредитно известие" : "Фактура";

            var data = factory(forcedDocType, forcedPaymentType).Import(path);

            data.RemoveInvalidRows();

            AppState.CurrentImportSource = source;
            AppState.CurrentDynamicTemplate = null;
            AppState.DynamicVatFromEikFallback = false;
            AppState.MissingEik.Reset();
            Replace(ws, data);
            AppState.CurrentData.RecalculateAll();

            // Елимар seeds "17-18 кол" instead of the client's main diary.
            // Un-hiding must happen BEFORE the pickers are rebuilt, since both
            // filter on IsVisible.
            var seedDiary = ImportSeedDiary(source);
            EnsureSeedDiaryVisible(seedDiary);
            AppState.CurrentData.SetAllDDSDiaries(seedDiary);
            SeedDiffBaseFromPreference();

            NoticeIfEmpty(data);
            // The toolbar diary picker points at the diary the rows came in with.
            return new { seedDiaryId = seedDiary?.Id };
        }

        // ForcedImportValuesForm.ResolvePaymentName — exact, case-insensitive,
        // against the ACTIVE client's definitions.
        private static readonly string[] CashCandidates = { "В брой" };
        private static readonly string[] BankCandidates = { "Превод по сметка", "Банков път" };

        private static string ResolveForcedPayment(bool cash)
        {
            string wanted = cash ? "В брой" : "По сметка";
            var candidates = cash ? CashCandidates : BankCandidates;

            List<PaymentDefinition> defs = null;
            try { defs = Services.PaymentProvider.GetAll(); }
            catch { defs = null; }

            if (defs != null)
            {
                foreach (var candidate in candidates)
                {
                    var hit = defs.FirstOrDefault(d =>
                        !string.IsNullOrWhiteSpace(d.Name) &&
                        string.Equals(d.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase));
                    if (hit != null) return hit.Name.Trim();
                }
            }

            throw new ApiException(
                "За избраното плащане „" + wanted + "“ не е намерен съответстващ " +
                "начин на плащане при активния клиент.\n\n" +
                "Търсени имена: " + string.Join(", ", candidates) + "\n\n" +
                "Добавете или преименувайте начин на плащане в настройките на " +
                "клиента и опитайте отново. Без съответствие редовете щяха да " +
                "останат без счетоводни сметки.",
                "Липсващ начин на плащане");
        }

        // Multi-file CSV/TXT runner. ImportMany aggregates invoices by DocID
        // ACROSS all files.
        public static object RunShtereviTxtImport(Workspace ws, IEnumerable<string> paths)
        {
            var strategy = new ShtereviTxtImport();
            var data = strategy.ImportMany(paths);
            bool vatFallback = strategy.VatFromEikFallback;

            data.RemoveInvalidRows();

            AppState.CurrentImportSource = ExcelImportSource.Shterevi;
            AppState.CurrentDynamicTemplate = null;
            AppState.DynamicVatFromEikFallback = false;
            AppState.MissingEik.Reset();
            AppState.ShtereviVatFromEikFallback = vatFallback;
            Replace(ws, data);
            AppState.CurrentData.RecalculateAll();
            AppState.CurrentData.SetAllDDSDiaries(SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary);
            SeedDiffBaseFromPreference();

            NoticeIfEmpty(data);

            if (vatFallback)
            {
                RequestNotices.Warning("Внимание",
                    "Внимание: за част от документите липсва ДДС номер в файла.\n\n" +
                    "За тези документи за ДДС номер е приет ЕИК.\n\n" +
                    "Моля уверете се че данните са коректни преди да продължите. " +
                    "Счетоводство+ очаква ДДС номер за да разпознае партида.");
            }
            return new { seedDiaryId = (SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary)?.Id };
        }

        private static bool TemplateMaps(ImportTemplate template, string targetField)
        {
            if (template?.Mappings == null) return false;
            foreach (var m in template.Mappings)
                if (string.Equals(m.TargetField, targetField, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Dynamic-import variant. ЕИК and Тип плащане may legitimately be absent
        // (DynamicTargetKind.OptionalSetLater); blank-ЕИК rows are PARKED in the
        // holding area rather than dropped, and the MissingEik dialog opens over
        // them once the column warnings have been read.
        public static object RunDynamicImport(Workspace ws, SourceContainerCollection data, ImportTemplate template, bool vatFallback)
        {
            if (data == null) return new { openMissingEik = false };

            bool eikMapped = template == null
                || TemplateMaps(template, DynamicImportTargetFields.CounterpartyEIK);
            bool paymentMapped = template == null
                || TemplateMaps(template, DynamicImportTargetFields.RawPaymentType);

            data.RemoveInvalidRows(requireCounterpartyEik: false);

            var seedDiary = SalesGrid.ActiveClientMainDiary() ?? AppState.DefaultDDSDiary;
            bool seedDiffBase = AppState.ActiveClient?.Preferences?.DiffBaseDefaultValue ?? false;

            // Park the blank-ЕИК rows BEFORE the collection is bound.
            AppState.MissingEik.Capture(data, eikMapped, seedDiary, seedDiffBase);

            AppState.CurrentImportSource = ExcelImportSource.Dynamic;
            AppState.CurrentDynamicTemplate = template;
            AppState.DynamicVatFromEikFallback = vatFallback;
            Replace(ws, data);
            AppState.CurrentData.RecalculateAll();
            AppState.CurrentData.SetAllDDSDiaries(seedDiary);
            SeedDiffBaseFromPreference();

            if (!paymentMapped)
            {
                RequestNotices.Warning("Липсваща колона",
                    "В маркировката не е посочена колона за тип плащане.\n\n" +
                    "Редовете са импортирани, но полето е празно.\n\n" +
                    "Попълнете го от лентата с инструменти: отключете " +
                    "блока „Плащане“ с катинара, изберете вид плащане и натиснете " +
                    "Set. Обхватът следва превключвателя Всички / Избрани.\n\n" +
                    "Докато няма тип плащане, счетоводните полета остават празни " +
                    "(червени) и строгата валидация няма да позволи генериране на файл.");
            }

            // Suppressed when ЕИК itself wasn't mapped — the MissingEik dialog
            // already explains that ДДС № follows the ЕИК typed there.
            if (vatFallback && eikMapped)
            {
                RequestNotices.Warning("Внимание",
                    "Внимание: в маркировката не е посочена колона за ДДС номер.\n\n" +
                    "За ДДС номер е приет ЕИК.\n\n" +
                    "Моля уверете се че данните са коректни преди да продължите. " +
                    "Счетоводство+ очаква ДДС номер за да разпознае партида.");
            }

            return new { seedDiaryId = seedDiary?.Id, openMissingEik = AppState.MissingEik.HasRows };
        }

        // ===== routing (Form1.btnImport_Click) =====

        public static object Import(Workspace ws, string sourceKey, List<UploadedFile> files,
                                    bool creditNote, bool cash)
        {
            ExcelImportSource source;
            if (!Enum.TryParse(sourceKey, out source) || source == ExcelImportSource.None || source == ExcelImportSource.Dynamic)
                throw new ApiException("Неизвестен формат за импорт.");
            if (files == null || files.Count == 0)
                throw new ApiException("Не е избран файл.");

            string path = files[0].Path;
            switch (source)
            {
                case ExcelImportSource.Microinvest: return RunExcelImport(ws, new ExcelMicroInvestImport_01(), source, path);
                case ExcelImportSource.MicroinvestStoragePRO: return RunExcelImport(ws, new ExcelMicroInvestStoragePRO_01(), source, path);
                case ExcelImportSource.MicroInvestMain: return RunExcelImport(ws, new ExcelMicroInvestMainImport_01(), source, path);
                case ExcelImportSource.Facturirane2: return RunExcelImport(ws, new ExcelFacturiraneImport_02(), source, path);
                case ExcelImportSource.BlackSeaSoftware: return RunExcelImport(ws, new ExcelBlackSeaSoftwareImport_01(), source, path);
                case ExcelImportSource.SkladInvoice: return RunExcelImport(ws, new ExcelSkladInvoiceImport_01(), source, path);
                case ExcelImportSource.PlusMinus: return RunExcelImport(ws, new ExcelPlusMinus(), source, path);
                case ExcelImportSource.Static: return RunExcelImport(ws, new ExcelStaticImport_01(), source, path);
                case ExcelImportSource.Notarius: return RunExcelImport(ws, new ExcelNotariusImport(), source, path);

                case ExcelImportSource.Matra:
                    return RunForcedExcelImport(ws, "Матра", (doc, pay) => new ExcelMatraImport(doc, pay), source, path, creditNote, cash);
                case ExcelImportSource.Beikari:
                    return RunForcedExcelImport(ws, "Беикъри Кингс", (doc, pay) => new ExcelBeikariImport(doc, pay), source, path, creditNote, cash);
                case ExcelImportSource.Elimar:
                    return RunForcedExcelImport(ws, "Елимар", (doc, pay) => new ExcelElimarImport(doc, pay), source, path, creditNote, cash);

                case ExcelImportSource.Shterevi:
                    return RunShtereviTxtImport(ws, files.Select(f => f.Path).ToList());
            }
            throw new ApiException("Неизвестен формат за импорт.");
        }
    }
}
