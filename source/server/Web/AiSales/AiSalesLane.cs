using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;
using SchetiSalesConvertor.Web.Rates;

namespace SchetiSalesConvertor.Web.AiSales
{
    // „AI Accounting - Приходи/ Продажби" — the stateless OCR sales lane.
    //
    // A port of the four desktop forms around the engine in Domain/AiAccounting:
    //   AiAccountingHubForm        → launcher: file, toggles, Провери and the
    //                                actions it unlocks, the status box;
    //   AiAccountingSalesForm      → fix-issues editor (master documents grid,
    //                                editable detail lines, operation setter);
    //   AiAccountingOperationsForm → operation-NAME override editor;
    //   AiAccountingPositionsForm  → read-only positions of one document.
    // Each method says which form method it came from. Nothing here formats the
    // output file: Конвертирай hands the batch to AiAccountingOutput and Раздели
    // to AiAccountingSplitter, exactly as the desktop did.
    public static class AiSalesLane
    {
        private const string BagKey = "aisales.lane";

        // The interface calls AI Accounting „Счетоводство Плюс" (2026-11-16).
        public const string Title = "Счетоводство Плюс — Приходи";               // lblHeader
        private const string DialogTitle = "Счетоводство Плюс";                    // launcher MessageBoxes
        private const string FixTitle = "Счетоводство Плюс — Поправка на проблеми"; // btnFix_Click
        private const string OpsTitle = "Счетоводство Плюс — Имена на операции";    // btnOperations_Click
        private const string OpsDialogTitle = "Операция за документите";        // AiAccountingSalesForm.OpsDialogTitle
        private const string NamesDialogTitle = "Имена на операции";            // AiAccountingOperationsForm
        private const string SubtotalTitle = "к.9 / к.10 без к.22–24";

        internal static AiLaneSession<AiAccountingBatch> Session(Workspace ws)
        {
            // „Вид Клиент" (2026-12-06 as „Клиент във валута") starts with the
            // receivable's usual code of each choice — AV, and AN for the second
            // (2026-12-07). «Количествени сметки» starts OFF on this lane
            // (2026-12-07, the owner: "in the sales this check has to be off by
            // default") — the desktop's launcher and the two purchases lanes start
            // it on. Kept for the tab once changed; a new file does not reset it
            // (only „Вид Клиент" itself).
            return ws.GetOrAdd(BagKey, () => new AiLaneSession<AiAccountingBatch>
            {
                CurrencyMarker = AiSalesCurrency.DefaultCode,
                NonQuantityMarker = AiSalesCurrency.NonQuantityCode,
                Quantities = false,
            });
        }

        // =====================================================================
        // Launcher (AiAccountingHubForm)
        // =====================================================================

        public static object State(Workspace ws)
        {
            var s = Session(ws);
            var b = s.Batch;
            bool shown = s.Tested && b != null;

            // SetActions: before a test only Провери; tested + issues → Поправи +
            // Раздели; tested + clean → Конвертирай; Операции after any test.
            bool issues = shown && b.HasIssues;
            bool clean = shown && !b.HasIssues;

            return new
            {
                lane = "sales",
                title = Title,
                fileName = s.FileName,
                quantities = s.Quantities,
                // „Вид Клиент" (2026-12-06 as „Клиент във валута"), its choice
                // and the receivable's code of each (2026-12-07)
                currency = s.CurrencyMode,
                marker = s.CurrencyMarker,
                nonQuantity = s.NonQuantityMode,
                nonQuantityMarker = s.NonQuantityMarker,
                accDate = s.AccDate,
                tested = s.Tested,
                seq = s.Seq,
                status = s.Status,
                actions = new
                {
                    fix = issues,
                    split = issues,
                    convert = clean,
                    operations = shown && b.Documents.Count > 0,
                    operationsVisible = true,
                },
                // RefreshSubtotalFixButton(btnSubtotalFix, _tested ? _batch : null)
                subtotal = SubtotalButton(s.Tested ? b : null),
                client = b == null ? null : new { name = b.ClientName, eik = b.ClientEik },
                counts = shown ? Counts(b) : null,
                columns = MasterColumns(shown ? b : null),
                docs = shown ? MasterRows(b) : null,
                // the grid has the currency columns, so «Курс към дата…» applies
                rateDates = shown && AiSalesCurrency.Shown(b),
            };
        }

        // btnBrowse_Click
        public static object SelectFile(Workspace ws, UploadedFile up)
        {
            Session(ws).SelectFile(up);
            return State(ws);
        }

        // chkQuantities is read at Конвертирай time; chkAccDate_CheckedChanged
        // re-locks a test that has already run. Web, 2026-12-06: so does
        // switching „Вид Клиент" (until 2026-12-07 „Клиент във валута", which
        // needed «Количествени сметки» too) — its problems belong to the test.
        // Its choice and the receivable's codes only shape the file — the
        // currency amounts and their problems are the same under either — and
        // are read again at Конвертирай.
        public static object SetOptions(Workspace ws, AiOptionsRequest req)
        {
            var s = Session(ws);
            bool currencyBefore = CurrencyOn(s);
            if (req?.Quantities != null) s.Quantities = req.Quantities.Value;
            if (req?.Currency != null) s.CurrencyMode = req.Currency.Value;
            if (req?.NonQuantity != null) s.NonQuantityMode = req.NonQuantity.Value;
            if (req?.Marker != null) s.CurrencyMarker = AiAccountCodes.Clean(req.Marker);
            if (req?.NonQuantityMarker != null) s.NonQuantityMarker = AiAccountCodes.Clean(req.NonQuantityMarker);

            string relock = CurrencyOn(s) != currencyBefore ? AiLaneText.ClientCurrencyChanged : null;
            if (req?.AccDate != null && req.AccDate.Value != s.AccDate)
            {
                s.AccDate = req.AccDate.Value;
                relock = AiLaneText.AccDateChanged;
            }
            if (relock != null && s.Tested)
            {
                s.Tested = false;
                s.Status = relock;
            }
            return State(ws);
        }

        // „Вид Клиент" is in effect: switched on — on its own since 2026-12-07
        // (the accountant's „Настройки клиенти": the receivable's switch, with
        // «Количествени сметки» the revenue accounts' one); from 2026-12-06,
        // as „Клиент във валута", only with «Количествени сметки» on too. Off
        // with every new file (AiLaneSession.SelectFile).
        private static bool CurrencyOn(AiLaneSession<AiAccountingBatch> s)
        {
            return s.CurrencyMode;
        }

        // The two choices under „Вид Клиент" (2026-12-07), as „Вид Доставчик"
        // names its own.
        private const string QuantityChoice = "Клиент - количество";
        private const string NonQuantityChoice = "Клиент неколичествен - валута";

        // Every validation of the lane: the engine's rules, then „Вид Клиент"
        // (2026-12-06 as „Клиент във валута") — the engine's Validate drops
        // what that step adds, so the two always run together.
        private static void Revalidate(AiAccountingBatch b)
        {
            AiAccountingValidator.Validate(b);
            AiSalesCurrency.Apply(b);
        }

        // EnsureParsed: parse + validate on demand, cached for the chosen file.
        private static AiAccountingBatch EnsureParsed(AiLaneSession<AiAccountingBatch> s)
        {
            string path = s.File?.Path;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                RequestNotices.Info(DialogTitle, AiLaneText.ChooseFile);
                return null;
            }
            if (s.Batch != null && string.Equals(s.ParsedPath, path, StringComparison.OrdinalIgnoreCase))
                return s.Batch;

            try
            {
                s.Batch = AiAccountingAnaliticParser.Parse(path); // also runs validation
                s.ParsedPath = path;
                s.Seq++;
            }
            catch (Exception ex)
            {
                s.Batch = null;
                s.ParsedPath = null;
                RequestNotices.Warning("Грешка", "Файлът не можа да бъде прочетен:\n\n" + ex.Message);
                return null;
            }
            return s.Batch;
        }

        // btnTest_Click
        public static object Test(Workspace ws)
        {
            var s = Session(ws);
            s.Tested = false;

            var batch = EnsureParsed(s);
            if (batch == null)
            {
                s.Status = AiLaneText.TestFailed;
                return State(ws);
            }

            // The batch may be a cached parse — re-validate to honour a toggle made
            // without re-picking the file (Validate is idempotent).
            batch.AccountingDateEqualsDocDate = s.AccDate;
            batch.ClientCurrency = CurrencyOn(s);
            Revalidate(batch);

            s.Tested = true;
            s.Status = BuildSummary(batch);
            return State(ws);
        }

        // btnConvert_Click — no form, the BMScety file straight from the batch.
        public static object Convert(Workspace ws, AiConvertRequest req)
        {
            var s = Session(ws);
            // «Количествени сметки» is the revenue accounts' switch alone since
            // 2026-12-07 — read here, as on the desktop (until then, with
            // „Клиент във валута" on, it also decided whether currency amounts
            // were booked, and a change was refused until a new test)
            if (req?.Quantities != null) s.Quantities = req.Quantities.Value;
            if (req?.Marker != null) s.CurrencyMarker = AiAccountCodes.Clean(req.Marker);
            if (req?.NonQuantityMarker != null) s.NonQuantityMarker = AiAccountCodes.Clean(req.NonQuantityMarker);

            var b = s.Batch;
            if (b == null || b.Documents.Count == 0)
            {
                RequestNotices.Info(DialogTitle, "Няма документи за конвертиране.");
                return new { state = State(ws) };
            }
            // The button is live only after a clean test (SetActions).
            if (!s.Tested || b.HasIssues)
                throw new ApiException("„Конвертирай“ е достъпно след проверка без открити проблеми. Натиснете «Провери».", DialogTitle);

            // „Вид Клиент" (2026-12-06 as „Клиент във валута"): the receivable's
            // code of the choice (2026-12-07), when a document carries an
            // amount in another currency.
            if (b.ClientCurrency != CurrencyOn(s))
                throw new ApiException(AiLaneText.ClientCurrencyChanged, DialogTitle);
            string code = null;
            if (b.ClientCurrency && b.Documents.Any(d => d.Currency?.Amount != null))
            {
                if (s.NonQuantityMode)
                {
                    code = s.NonQuantityMarker;
                    RequireCode(code, NonQuantityChoice, AiSalesCurrency.NonQuantityCode);
                }
                else
                {
                    code = s.CurrencyMarker;
                    RequireCode(code, QuantityChoice, AiSalesCurrency.DefaultCode);
                }
            }

            string content = AiAccountingOutput.Generate(b, s.Quantities, code);
            string name = Formats.DownloadName(req?.FileName, SuggestName(s), ".txt");
            s.Status = BuildSummary(b) + "\n→ Конвертирани " + b.Documents.Count + " документа.";
            return new
            {
                file = AiGrid.File(name, AiGrid.TxtMime, Formats.Cp1251.GetBytes(content)),
                state = State(ws),
            };
        }

        // Конвертирай with „Вид Клиент": the receivable's code of the choice is
        // there and on the „Дефиниране на подсметка" list.
        private static void RequireCode(string code, string choice, string usual)
        {
            if (string.IsNullOrEmpty(code))
                throw new ApiException("При „" + choice + "“ въведете кода за Дт сметката — обикновено " + usual + ".", DialogTitle);
            if (!AiAccountCodes.IsKnown(code))
                throw new ApiException("Кодът „" + code + "“ при „" + choice + "“ не е от списъка „Дефиниране на подсметка“ "
                                       + "(ⓘ до „Вид Клиент“) — например " + usual + ".", DialogTitle);
        }

        // „Курс към дата…" (2026-12-06): the day of the rate for the picked
        // documents in another currency (none picked = all of them), or back to
        // the document date. Re-validates — a day without a rate is a problem,
        // one with a rate clears it — so the check stays valid.
        public static object RateDate(Workspace ws, AiRateDateRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            if (!s.Tested || !AiSalesCurrency.Shown(b))
                throw new ApiException("„Курс към дата…“ е за документите във валута след «Провери» с „Вид Клиент“.", DialogTitle);

            DateTime? day = null;
            string raw = (req?.Date ?? "").Trim();
            if (raw.Length > 0)
            {
                DateTime parsed;
                if (!DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                    throw new ApiException("Невалидна дата.", DialogTitle);
                if (parsed.Date > RatesService.Today)
                    throw new ApiException("За бъдеща дата няма курс — изберете днешна или по-ранна дата.", DialogTitle);
                if (parsed.Year < 2000)
                    throw new ApiException("Изберете дата след 01.01.2000.", DialogTitle);
                day = parsed.Date;
            }

            List<int> positions = req?.DocIds == null || req.DocIds.Length == 0
                ? null
                : req.DocIds.Select(id => id - 1).ToList();
            int changed = AiSalesCurrency.SetDay(b, positions, day);
            if (changed == 0)
                throw new ApiException("Сред избраните документи няма документ във валута — изберете такива или махнете избора, "
                                       + "за да важи за всички.", DialogTitle);

            Revalidate(b);
            s.Status = BuildSummary(b);
            return new { changed, state = State(ws) };
        }

        // Development only (not mapped in the container): the file for the tested
        // batch EVEN WITH open issues — what the desktop's developers ran to
        // regression-test the generator on the raw samples. tools/compare-ai.mjs.
        public static object DevGenerate(Workspace ws, AiConvertRequest req)
        {
            var s = Session(ws);
            if (s.Batch == null || !s.Tested) throw new ApiException(AiLaneText.NotTested);
            string content = AiAccountingOutput.Generate(s.Batch, req?.Quantities ?? s.Quantities);
            return new
            {
                file = AiGrid.File(SuggestName(s), AiGrid.TxtMime, Formats.Cp1251.GetBytes(content)),
                issues = s.Batch.Documents.Count(d => d.HasIssues),
            };
        }

        // SuggestName("")
        public static string SuggestName(AiLaneSession<AiAccountingBatch> s)
        {
            return AiGrid.BaseName(s.FileName, "export") + ".txt";
        }

        // btnSplit_Click — the ORIGINAL .xlsx split into OK_{name} + Issues_{name}.
        // The desktop wrote them next to the original (asking before overwriting);
        // here they are written next to the uploaded copy and handed to the
        // browser as two downloads.
        public static object Split(Workspace ws)
        {
            var s = Session(ws);
            if (!s.Tested || s.Batch == null || !s.Batch.HasIssues)
                throw new ApiException("„Раздели файла“ е достъпно след проверка, която е открила проблемни документи.", "Раздели файла");

            var batch = EnsureParsed(s);
            if (batch == null) return new { state = State(ws) };

            if (batch.Documents.Count == 0)
            {
                RequestNotices.Info("Раздели файла", "Няма документи за разделяне.");
                return new { state = State(ws) };
            }

            AiAccountingSplitter.Result res;
            try
            {
                res = AiAccountingSplitter.Split(s.ParsedPath, batch);
            }
            catch (Exception ex)
            {
                RequestNotices.Warning("Грешка", "Разделянето не успя:\n\n" + ex.Message);
                return new { state = State(ws) };
            }

            s.Status = BuildSummary(batch) + "\n" +
                "→ Редовни (" + res.OkDocs + "): " + Path.GetFileName(res.OkPath) + "\n" +
                "→ Проблемни (" + res.IssueDocs + "): " + Path.GetFileName(res.IssuesPath);

            return new
            {
                ok = AiGrid.SplitFile(res.OkPath, res.OkDocs),
                issues = AiGrid.SplitFile(res.IssuesPath, res.IssueDocs),
                state = State(ws),
            };
        }

        // ----- к.9 / к.10 без к.22–24 -----

        // AiAccountingHubForm.RefreshSubtotalFixButton — the caption carries the
        // number of documents the action will touch; disabled when there are none.
        internal static object SubtotalButton(AiAccountingBatch batch)
        {
            int pending = batch == null ? 0 : batch.SubtotalExclusionPendingCount;
            int applied = batch == null ? 0 : batch.SubtotalExclusionAppliedCount;
            return new
            {
                enabled = pending > 0,
                caption = pending > 0
                    ? "к.9 / к.10 без к.22–24  —  приложи за " + pending + " документа"
                    : applied > 0
                        ? "к.9 / к.10 без к.22–24  —  приложено (" + applied + ")"
                        : "к.9 / к.10 без к.22–24",
                pending,
                applied,
            };
        }

        // ConfirmAndApplySubtotalExclusion, split in two: the question needs the
        // document list, so the first call returns it and the second applies.
        // Returns null when there is nothing to do (the desktop's `return false`),
        // the question when not yet confirmed, or "applied".
        private static object SubtotalStep(AiAccountingBatch batch, bool confirm)
        {
            int pending = batch == null ? 0 : batch.SubtotalExclusionPendingCount;
            if (pending == 0) return null;

            if (!confirm)
            {
                var names = new StringBuilder();
                int shown = 0;
                foreach (var d in batch.Documents)
                {
                    if (d.SubtotalExclusionApplied || !d.HasSubtotalExcludedBase) continue;
                    if (shown++ == 12) { names.Append("  …\n"); break; }
                    names.Append("  • " + (AiAccParse.Norm(d.DocNumber) ?? ("#" + d.DocumentIndex))
                        + "  " + (AiAccParse.Norm(d.CounterpartyName) ?? "") + "\n");
                }

                string text =
                    "Документи с основа в к.22 / к.23 / к.24: " + pending + "\n\n"
                    + names
                    + "\n"
                    + "Какво се променя в изходния файл (ред Prod на дневник продажби):\n"
                    + "  • сумите от колони AI / AJ / AK остават в к.22 / к.23 / к.24;\n"
                    + "  • не се добавят в к.9 (общ размер на данъчните основи) и к.10;\n"
                    + "  • останалите основи на документа (20% / 9% / ВОД / износ …) остават в к.9 / к.10 както досега.\n\n"
                    + "Стойностите в таблицата не се променят. Да се приложи ли за всички " + pending + " документа?";

                return new { needsConfirm = true, title = SubtotalTitle, message = text };
            }

            batch.ApplySubtotalExclusion();
            Revalidate(batch);
            return "applied";
        }

        // btnSubtotalFix_Click on the launcher.
        public static object SubtotalFromLauncher(Workspace ws, AiConfirmRequest req)
        {
            var s = Session(ws);
            var b = s.Batch;
            // The launcher's button is live only after a test.
            if (b == null || !s.Tested) return new { state = State(ws) };

            var step = SubtotalStep(b, req != null && req.Confirm);
            if (step == null) return new { state = State(ws) };
            if (!(step is string)) return step;

            s.Status = BuildSummary(b);
            return new { applied = true, state = State(ws) };
        }

        // btnSubtotalFix_Click in the fix-issues window.
        public static object SubtotalFromEditor(Workspace ws, AiConfirmRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            int current = DocPosOrNone(b, req?.Current);

            var step = SubtotalStep(b, req != null && req.Confirm);
            if (step != null && !(step is string)) return step;

            if (step != null) s.Status = BuildSummary(b);
            return EditorReply(s, b, current, null);
        }

        // BuildSummary — the status box text, verbatim.
        private static string BuildSummary(AiAccountingBatch batch)
        {
            int clean = 0, missing = 0, dup = 0, dateViol = 0, subtotalExcl = 0, currencyProb = 0, problem = 0;
            foreach (var d in batch.Documents)
            {
                if (!d.HasIssues) { clean++; continue; }
                problem++;
                if (d.IsDuplicate) dup++;
                bool hasMissing = false, hasDateViol = false, hasSubtotalExcl = false, hasCurrency = false;
                foreach (var i in d.ValidationIssues)
                {
                    if (i.Type == AiIssueType.MissingValue) hasMissing = true;
                    else if (i.Type == AiIssueType.AccountingDateViolation) hasDateViol = true;
                    else if (i.Type == AiIssueType.SubtotalExcludedColumn) hasSubtotalExcl = true;
                    else if (i.Type == AiIssueType.CurrencyProblem) hasCurrency = true;
                }
                if (hasMissing) missing++;
                if (hasDateViol) dateViol++;
                if (hasSubtotalExcl) subtotalExcl++;
                if (hasCurrency) currencyProb++;
            }

            var sb = new StringBuilder();
            sb.Append("Клиент: " + (string.IsNullOrWhiteSpace(batch.ClientName) ? "—" : batch.ClientName)
                + "   ЕИК: " + (string.IsNullOrWhiteSpace(batch.ClientEik) ? "—" : batch.ClientEik)).Append('\n');
            sb.Append("Документи: " + batch.Documents.Count
                + "   —   редовни: " + clean + ",  проблемни: " + problem).Append('\n');
            string greek = GreekLine(batch);
            if (greek != null) sb.Append(greek).Append('\n');
            string currency = CurrencyLine(batch);
            if (currency != null) sb.Append(currency).Append('\n');
            if (problem > 0)
            {
                sb.Append("    • с липсващи стойности: " + missing).Append('\n');
                sb.Append("    • дубликати: " + dup).Append('\n');
                sb.Append("    • грешен данъчен период (H): " + dateViol).Append('\n');
                sb.Append("    • с к.22/23/24 (извън к.9 и к.10): " + subtotalExcl
                    + (subtotalExcl > 0 ? "  →  бутон «к.9 / к.10 без к.22–24»" : "")).Append('\n');
                if (batch.ClientCurrency)
                    sb.Append("    • във валута (без курс / различни валути): " + currencyProb
                        + (currencyProb > 0 ? "  →  «Курс към дата…» или кол. T в «Поправи проблемите»" : "")).Append('\n');
                sb.Append("Натиснете «Поправи проблемите», за да прегледате и поправите, "
                    + "или «Раздели файла», за да отделите редовните.").Append('\n');
            }
            else
            {
                sb.Append("Няма открити проблеми — готови за конвертиране.").Append('\n');
            }

            int excluded = batch.SubtotalExclusionAppliedCount;
            if (excluded > 0)
                sb.Append("к.9 / к.10 без к.22–24: приложено за " + excluded + " документа.").Append('\n');
            return sb.ToString();
        }

        // „Вид Клиент" (2026-12-06 as „Клиент във валута"): one line — what the
        // receivable gets (null with the option off). It does not name the
        // choice: the amounts are the same under either, only the code differs,
        // so a change of choice needs no new test.
        private static string CurrencyLine(AiAccountingBatch batch)
        {
            if (!batch.ClientCurrency) return null;
            string codes;
            int n = AiSalesCurrency.Count(batch, out codes);
            if (n == 0)
                return "Вид Клиент: всички документи са в евро — Дт сметката е с код AN, без сума във валута.";
            return "Вид Клиент: " + n + (n == 1 ? " документ" : " документа")
                 + (codes.Length > 0 ? " в " + codes : "")
                 + " — към Дт сметката се записва и сумата във валута по курса към датата на документа "
                 + "(или към избраната с «Курс към дата…»).";
        }

        // Web, 2026-12-03 — the documents whose № came with Greek letters, in
        // one line (null when there are none).
        private static string GreekLine(AiAccountingBatch batch)
        {
            int n = 0;
            AiAccountingDocument first = null;
            foreach (var d in batch.Documents)
            {
                if (d.DocNumberGreek == null) continue;
                n++;
                if (first == null) first = d;
            }
            return n == 0 ? null : AiLaneText.GreekNumbers("№ на документа", n, "документ", "документа",
                AiAccParse.Norm(first.DocNumberGreek), AiAccParse.Norm(first.DocNumber), "В таблицата");
        }

        // The same tallies as BuildSummary, for the summary tiles.
        private static object Counts(AiAccountingBatch batch)
        {
            int clean = 0, missing = 0, dup = 0, dateViol = 0, subtotalExcl = 0, problem = 0;
            foreach (var d in batch.Documents)
            {
                if (!d.HasIssues) { clean++; continue; }
                problem++;
                if (d.IsDuplicate) dup++;
                if (d.ValidationIssues.Any(i => i.Type == AiIssueType.MissingValue)) missing++;
                if (d.ValidationIssues.Any(i => i.Type == AiIssueType.AccountingDateViolation)) dateViol++;
                if (d.ValidationIssues.Any(i => i.Type == AiIssueType.SubtotalExcludedColumn)) subtotalExcl++;
            }
            int cash = batch.Documents.Count(d => d.IsCash);
            if (!batch.ClientCurrency)
                return new
                {
                    docs = batch.Documents.Count,
                    clean,
                    problem,
                    missing,
                    duplicates = dup,
                    dateViolations = dateViol,
                    subtotalExcluded = subtotalExcl,
                    subtotalApplied = batch.SubtotalExclusionAppliedCount,
                    cash,
                };

            // „Вид Клиент" (2026-12-06 as „Клиент във валута"): the documents in
            // another currency, and which — the tile the foreign lane has.
            string currencies;
            int currency = AiSalesCurrency.Count(batch, out currencies);
            return new
            {
                docs = batch.Documents.Count,
                clean,
                problem,
                missing,
                duplicates = dup,
                dateViolations = dateViol,
                subtotalExcluded = subtotalExcl,
                subtotalApplied = batch.SubtotalExclusionAppliedCount,
                cash,
                currency,
                currencies,
            };
        }

        // =====================================================================
        // Fix-issues editor (AiAccountingSalesForm)
        // =====================================================================

        // DetailColumns — the output-feeding columns, in worksheet order; the
        // header carries the Excel letter of the source column.
        private sealed class DetCol
        {
            public readonly int Src;
            public readonly string Header;
            public DetCol(int src, string header) { Src = src; Header = header; }
        }

        private static readonly DetCol[] DetailColumns =
        {
            new DetCol(AiAccountingColumns.GroupIndex,       "[A] №"),
            new DetCol(AiAccountingColumns.DocCode,          "[C] Вид"),
            new DetCol(AiAccountingColumns.DocNumber,        "[D] Документ №"),
            new DetCol(AiAccountingColumns.DocDate,          "[E] Дата"),
            new DetCol(AiAccountingColumns.CounterpartyName, "[I] Контрагент"),
            new DetCol(AiAccountingColumns.CounterpartyVat,  "[J] ЕИК"),
            new DetCol(AiAccountingColumns.TaxPeriod,        "[H] Дан.период"),
            new DetCol(AiAccountingColumns.RevenueAcctCode,  "[K] Сметка"),
            new DetCol(AiAccountingColumns.RevenueAcctName,  "[L] Име сметка"),
            new DetCol(AiAccountingColumns.AnalyticCode,     "[M] Аналит."),
            new DetCol(AiAccountingColumns.AnalyticName,     "[N] Име аналит."),
            new DetCol(AiAccountingColumns.Article,          "[R] Артикул"),
            new DetCol(AiAccountingColumns.Quantity,         "[S] Колич."),
            new DetCol(AiAccountingColumns.SellerBase,       "[V] Основа"),
            new DetCol(AiAccountingColumns.SellerVat,        "[X] ДДС"),
            new DetCol(AiAccountingColumns.SellerTotal,      "[Y] Общо"),
            new DetCol(AiAccountingColumns.Base20,           "[AB] ДО20"),
            new DetCol(AiAccountingColumns.Vat20,            "[AC] ДДС20"),
            new DetCol(AiAccountingColumns.Base9,            "[AD] ДО9"),
            new DetCol(AiAccountingColumns.Vat9,             "[AE] ДДС9"),
            new DetCol(AiAccountingColumns.BaseICS,          "[AF] ВОД"),
            new DetCol(AiAccountingColumns.Base0,            "[AG] ДО износ0"),
            new DetCol(AiAccountingColumns.BaseIntlTransport,"[AH] Межд.трансп."),
            new DetCol(AiAccountingColumns.BaseUntaxedEU,    "[AI] Необл.ЕС"),
            new DetCol(AiAccountingColumns.BaseUntaxedNonEU, "[AJ] Необл.извън ЕС"),
            new DetCol(AiAccountingColumns.BaseExempt,       "[AK] Освоб."),
            new DetCol(AiAccountingColumns.PaymentMethod,    "[AL] Плащане"),
            new DetCol(AiAccountingColumns.DebitAccount,     "[AM] Дт сметка"),
            new DetCol(AiAccountingColumns.CashAccount,      "[AN] Сметка(брой)"),
            new DetCol(AiAccountingColumns.CreditOpCode,     "[AO] Кт код"),
            new DetCol(AiAccountingColumns.CreditOpName,     "[AP] Кт име"),
            new DetCol(AiAccountingColumns.CashOpCode,       "[AQ] Код(брой)"),
            new DetCol(AiAccountingColumns.CashOpName,       "[AR] Име(брой)"),
            new DetCol(AiAccountingColumns.Comment,          "[AS] Коментар"),
            new DetCol(AiAccountingColumns.FolderCode,       "[AT] Папка"),
            new DetCol(AiAccountingColumns.OperationName,    "[AU] Операция"),
        };

        // Amount / quantity columns: right-aligned, sorted by value.
        private static readonly HashSet<int> NumericColumns = new HashSet<int>
        {
            AiAccountingColumns.Quantity, AiAccountingColumns.SellerBase, AiAccountingColumns.SellerVat,
            AiAccountingColumns.SellerTotal, AiAccountingColumns.Base20, AiAccountingColumns.Vat20,
            AiAccountingColumns.Base9, AiAccountingColumns.Vat9, AiAccountingColumns.BaseICS,
            AiAccountingColumns.Base0, AiAccountingColumns.BaseIntlTransport, AiAccountingColumns.BaseUntaxedEU,
            AiAccountingColumns.BaseUntaxedNonEU, AiAccountingColumns.BaseExempt,
        };

        // „Вид Клиент" (2026-12-06 as „Клиент във валута"): col T after the
        // quantity while the option is on — a currency the check flags is fixed
        // there.
        private static readonly DetCol CurrencyColumn = new DetCol(AiAccountingColumns.Currency, "[T] Валута");

        private static IEnumerable<DetCol> DetailColumnsFor(bool currency)
        {
            foreach (var c in DetailColumns)
            {
                yield return c;
                if (currency && c.Src == AiAccountingColumns.Quantity) yield return CurrencyColumn;
            }
        }

        private static bool IsDetailColumn(int src, bool currency)
        {
            foreach (var c in DetailColumnsFor(currency)) if (c.Src == src) return true;
            return false;
        }

        private static List<GridColumnDto> DetailColumnDtos(bool currency)
        {
            var list = new List<GridColumnDto>();
            foreach (var c in DetailColumnsFor(currency))
                list.Add(AiGrid.Col(AiGrid.CellKey(c.Src), c.Header,
                    NumericColumns.Contains(c.Src) ? "right" : "left", readOnly: false));
            return list;
        }

        // BuildSummaryTable / FillSummaryRow — one row per document. Web,
        // 2026-12-06: with „Вид Клиент" (then „Клиент във валута") and a
        // document in another currency in the file (AiSalesCurrency.Shown), four
        // more after Общо.
        internal static List<GridColumnDto> MasterColumns(AiAccountingBatch b)
        {
            var list = new List<GridColumnDto>
            {
                AiGrid.Col("st", "Статус", "center"),
                AiGrid.Col("idx", "№", "right"),
                AiGrid.Col("num", "Документ №"),
                AiGrid.Col("date", "Дата", "center"),
                AiGrid.Col("party", "Контрагент"),
                AiGrid.Col("vat", "ЕИК/ДДС"),
                AiGrid.Col("acct", "Дт"),
                AiGrid.Col("lines", "Редове", "right"),
                AiGrid.Col("accts", "Сметки", "right"),
                AiGrid.Col("net", "Основа", "right"),
                AiGrid.Col("tax", "ДДС", "right"),
                AiGrid.Col("total", "Общо", "right"),
                AiGrid.Col("pay", "Плащане"),
                AiGrid.Col("folder", "Папка", "right"),
            };
            if (AiSalesCurrency.Shown(b))
                list.InsertRange(list.FindIndex(c => c.Key == "total") + 1, new[]
                {
                    AiGrid.Col("cur", "Валута", "center"),
                    AiGrid.Col("rday", "Курс към", "center"),
                    AiGrid.Col("rate", "Курс за 1 €", "right"),
                    AiGrid.Col("curamt", "Във валута", "right"),
                });
            return list;
        }

        // Amounts are shown in the stock bg-BG format (Formats.BG), whatever
        // regional overrides the host has — this is display, not the file.
        private static GridRowDto MasterRow(AiAccountingDocument d, int pos, bool currency)
        {
            var v = new Dictionary<string, object>
            {
                { "st", d.HasIssues ? "⚠ " + d.Issues.Count : "OK" },
                { "idx", AiAccParse.Norm(d.DocumentIndex) ?? "" },
                { "num", AiAccParse.Norm(d.DocNumber) ?? "" },
                { "date", AiAccParse.Norm(d.RawDocDate) ?? "" },
                { "party", AiAccParse.Norm(d.CounterpartyName) ?? "" },
                { "vat", AiAccParse.Norm(d.CounterpartyVat) ?? "" },
                { "acct", AiAccParse.Norm(d.DebitAccount) ?? "" },
                { "lines", d.Lines.Count.ToString(CultureInfo.InvariantCulture) },
                { "accts", d.Accounts.Count.ToString(CultureInfo.InvariantCulture) },
                { "net", d.SumNet.ToString("0.00", Formats.BG) },
                { "tax", d.SumTax.ToString("0.00", Formats.BG) },
                { "total", d.SumTotal.ToString("0.00", Formats.BG) },
                { "pay", AiAccParse.Norm(d.PaymentMethod) ?? "" },
                { "folder", AiAccParse.Norm(d.FolderCode) ?? "" },
            };
            var k = new Dictionary<string, double?>
            {
                { "st", d.HasIssues ? d.Issues.Count : 0 },
                { "idx", AiGrid.Num(AiAccParse.Norm(d.DocumentIndex)) },
                { "date", Formats.DateKey(AiAccParse.Date(d.RawDocDate)) },
                { "lines", d.Lines.Count },
                { "accts", d.Accounts.Count },
                { "net", (double)d.SumNet },
                { "tax", (double)d.SumTax },
                { "total", (double)d.SumTotal },
            };
            var row = new GridRowDto
            {
                Id = pos + 1,
                V = v,
                K = k,
                S = AiGrid.Blob(v),
                X = new Dictionary<string, object> { { "issues", d.HasIssues }, { "dup", d.IsDuplicate } },
            };
            if (currency)
            {
                AddCurrency(d, v, k, row.X);
                row.S = AiGrid.Blob(v);
            }
            AiGrid.MarkGreek(row, "num", d.DocNumberGreek);
            return row;
        }

        // „Вид Клиент" (2026-12-06 as „Клиент във валута"): the four currency cells. x.cur marks a
        // document in another currency («Курс към дата…» counts them), x.rateNote
        // is the tooltip of the day and the rate.
        private static void AddCurrency(AiAccountingDocument d, Dictionary<string, object> v,
                                        Dictionary<string, double?> k, Dictionary<string, object> x)
        {
            var c = d.Currency;
            bool foreign = AiSalesCurrency.IsForeign(d);
            v["cur"] = c == null ? "" : c.Code ?? "различни";
            v["rday"] = foreign && c.Day != null
                ? AiSalesCurrency.Date(c.Day.Value) + (d.CurrencyRateDate != null ? " ✎" : "")
                : "";
            v["rate"] = c?.PerEuro != null ? AiSalesCurrency.Rate(c.PerEuro.Value) : foreign ? "—" : "";
            v["curamt"] = c?.Amount != null ? c.Amount.Value.ToString("0.00", Formats.BG) : "";
            k["rday"] = foreign ? Formats.DateKey(c.Day) : null;
            k["rate"] = c?.PerEuro != null ? (double)c.PerEuro.Value : (double?)null;
            k["curamt"] = c?.Amount != null ? (double)c.Amount.Value : (double?)null;
            if (!foreign) return;

            x["cur"] = true;
            var note = new List<string>();
            if (d.CurrencyRateDate != null)
            {
                DateTime? own = AiAccParse.Date(d.RawDocDate);
                note.Add("Избрана дата за курса" + (own != null ? " (датата на документа е " + AiSalesCurrency.Date(own.Value) + ")" : ""));
            }
            if (c.Published != null && c.Day != null && c.Published.Value != c.Day.Value)
                note.Add("Курсът е от таблицата на " + AiSalesCurrency.Date(c.Published.Value));
            if (c.Code == Currencies.Lev)
                note.Add("Фиксиран курс на лева: " + AiSalesCurrency.Rate(Currencies.LevaPerEuro) + " за 1 €");
            if (note.Count > 0) x["rateNote"] = string.Join(" · ", note);
        }

        internal static List<GridRowDto> MasterRows(AiAccountingBatch b)
        {
            bool currency = AiSalesCurrency.Shown(b);
            var list = new List<GridRowDto>(b.Documents.Count);
            for (int i = 0; i < b.Documents.Count; i++) list.Add(MasterRow(b.Documents[i], i, currency));
            return list;
        }

        // ShowDetail + dgvLines_CellFormatting: every line × every detail column,
        // missing critical cells red, the accounting-date violation (H + E) and
        // the к.22+ buckets in the violation colour, duplicate-key cells orange.
        private static List<GridRowDto> DetailRows(AiAccountingDocument doc, bool currency)
        {
            var list = new List<GridRowDto>(doc.Lines.Count);
            foreach (var line in doc.Lines)
            {
                var v = new Dictionary<string, object>(DetailColumns.Length + 1);
                Dictionary<string, double?> k = null;
                List<string> inv = null;
                Dictionary<string, string> tint = null;
                foreach (var c in DetailColumnsFor(currency))
                {
                    string key = AiGrid.CellKey(c.Src);
                    string raw = line.RawCell(c.Src);
                    v[key] = AiAccParse.Norm(raw) ?? "";
                    if (NumericColumns.Contains(c.Src))
                    {
                        if (k == null) k = new Dictionary<string, double?>();
                        k[key] = AiAccParse.Norm(raw) == null ? (double?)null : AiGrid.Num(AiAccParse.Dec(raw));
                    }

                    if (doc.IsMissingCell(line.SourceRow, c.Src))
                        (inv ??= new List<string>()).Add(key);
                    else if (doc.IsViolationCell(line.SourceRow, c.Src))
                        (tint ??= new Dictionary<string, string>())[key] = "viol";
                    else if (doc.IsDuplicate && IsDuplicateKey(c.Src))
                        (tint ??= new Dictionary<string, string>())[key] = "dup";
                }
                var row = new GridRowDto { Id = line.SourceRow, V = v, K = k, S = AiGrid.Blob(v), Inv = inv, CellTint = tint };
                AiGrid.MarkGreek(row, AiGrid.CellKey(AiAccountingColumns.DocNumber), line.DocNumberGreek);
                list.Add(row);
            }
            return list;
        }

        private static bool IsDuplicateKey(int src)
        {
            foreach (int k in AiAccountingValidator.DuplicateKeyColumns)
                if (k == src) return true;
            return false;
        }

        // UpdateClientLabel
        private static object ClientLabel(AiAccountingBatch b)
        {
            int issueDocs = 0;
            foreach (var d in b.Documents) if (d.HasIssues) issueDocs++;
            string text = (string.IsNullOrWhiteSpace(b.ClientName) ? "—" : b.ClientName)
                + "    ЕИК: " + (string.IsNullOrWhiteSpace(b.ClientEik) ? "—" : b.ClientEik)
                + "    (" + b.Documents.Count + " документа"
                + (issueDocs > 0 ? ", " + issueDocs + " с проблеми" : "") + ")";
            return new
            {
                text,
                name = string.IsNullOrWhiteSpace(b.ClientName) ? "—" : b.ClientName,
                eik = string.IsNullOrWhiteSpace(b.ClientEik) ? "—" : b.ClientEik,
                docs = b.Documents.Count,
                issues = issueDocs,
            };
        }

        // DetailHeader (its trailing editing hint is AiLaneText.EditHint).
        private static string DetailHeader(AiAccountingDocument doc)
        {
            return "Документ " + (AiAccParse.Norm(doc.DocNumber) ?? ("#" + doc.DocumentIndex))
                + "  —  " + doc.Lines.Count + " ред(а)"
                + (doc.HasIssues ? "   ⚠ " + doc.Issues.Count + " проблем(а)" : "   ✔ без проблеми");
        }

        // IssuesText
        private static string IssuesText(AiAccountingDocument doc)
        {
            string text = doc.HasIssues
                ? "• " + string.Join("\n• ", doc.Issues)
                : "Няма открити проблеми.";
            if (doc.SubtotalExclusionApplied && doc.HasSubtotalExcludedBase)
                text += "\nℹ к.9 / к.10 без к.22–24: основите в к.22 / к.23 / к.24 "
                      + "не се включват в к.9 и к.10.";
            return text;
        }

        // SyncOperationFields — the CURRENT document's data-derived operation (not
        // the „Операции" output-only override), cash pair + folder off line 1.
        private static object OpsFields(AiAccountingDocument doc)
        {
            var first = doc.Lines.Count > 0 ? doc.Lines[0] : null;
            return new
            {
                code = AiAccParse.Norm(doc.MainOperationCode) ?? "",
                name = AiAccParse.Norm(doc.ResolvedOperationName) ?? "",
                cashCode = first == null ? "" : (AiAccParse.Norm(first.CashOpCode) ?? ""),
                cashName = first == null ? "" : (AiAccParse.Norm(first.CashOpName) ?? ""),
                folder = first == null ? "" : (AiAccParse.Norm(first.FolderCode) ?? ""),
                isCash = doc.IsCash,
            };
        }

        private static object DetailDto(AiAccountingBatch b, int pos)
        {
            var doc = b.Documents[pos];
            return new
            {
                id = pos + 1,
                header = DetailHeader(doc),
                hint = AiLaneText.EditHint,
                hasIssues = doc.HasIssues,
                issues = IssuesText(doc),
                rows = DetailRows(doc, b.ClientCurrency),
                ops = OpsFields(doc),
            };
        }

        private static AiAccountingBatch RequireBatch(AiLaneSession<AiAccountingBatch> s, int? seq)
        {
            if (s.Batch == null) throw new ApiException(AiLaneText.NotTested, DialogTitle);
            if (seq.HasValue && seq.Value != s.Seq) throw new ApiException(AiLaneText.StaleBatch, DialogTitle);
            return s.Batch;
        }

        private static int DocPos(AiAccountingBatch b, int docId)
        {
            int pos = docId - 1;
            if (pos < 0 || pos >= b.Documents.Count) throw new ApiException("Документът не е намерен.", DialogTitle);
            return pos;
        }

        private static int DocPosOrNone(AiAccountingBatch b, int? docId)
        {
            if (docId == null) return -1;
            int pos = docId.Value - 1;
            return pos >= 0 && pos < b.Documents.Count ? pos : -1;
        }

        private static object EditorReply(AiLaneSession<AiAccountingBatch> s, AiAccountingBatch b, int pos, string message, bool applied = false)
        {
            return new
            {
                seq = s.Seq,
                applied,
                rows = MasterRows(b),
                client = ClientLabel(b),
                detail = pos >= 0 ? DetailDto(b, pos) : null,
                subtotal = SubtotalButton(b),
                message,
            };
        }

        // btnFix_Click → new AiAccountingSalesForm(_batch, _parsedPath, title)
        public static object FixData(Workspace ws)
        {
            var s = Session(ws);
            var b = s.Batch;
            if (b == null || !s.Tested || !b.HasIssues)
                throw new ApiException("„Поправи проблемите“ е достъпно след проверка, която е открила проблеми.", DialogTitle);
            return new
            {
                seq = s.Seq,
                title = FixTitle,
                fileLabel = "Файл: " + (string.IsNullOrWhiteSpace(s.FileName) ? "—" : Path.GetFileName(s.FileName)),
                client = ClientLabel(b),
                columns = MasterColumns(b),
                rows = MasterRows(b),
                detailColumns = DetailColumnDtos(b.ClientCurrency),
                subtotal = SubtotalButton(b),
                subtotalVisible = true,
                opNameMax = AiAccountingDocument.OperationNameMaxLength,
                cashHint = "„в брой“ се записва само в документите в брой",
            };
        }

        // ShowDetailForSelectedRow
        public static object Detail(Workspace ws, int? seq, int docId)
        {
            var s = Session(ws);
            var b = RequireBatch(s, seq);
            return DetailDto(b, DocPos(b, docId));
        }

        private static AiAccountingLine FindLine(AiAccountingDocument doc, int sourceRow)
        {
            foreach (var l in doc.Lines)
                if (l.SourceRow == sourceRow) return l;
            return null;
        }

        // RecomputeRevalidateRefresh: re-derive the edited document, then ONE
        // batch-wide validation (it also re-runs duplicate detection).
        private static void RecomputeRevalidate(AiAccountingBatch b, AiAccountingDocument doc)
        {
            doc.Recompute();
            Revalidate(b);
        }

        // dgvLines_CellEndEdit / PasteFromClipboard: the values go into their
        // lines through SetRawCell (the inverse of RawCell), then one recompute.
        public static object Cells(Workspace ws, AiCellsRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            int pos = DocPos(b, req.Doc);
            var doc = b.Documents[pos];

            int written = 0;
            string greek = null;
            if (req.Writes != null)
            {
                foreach (var w in req.Writes)
                {
                    int src;
                    if (w == null || !AiGrid.TryCellSrc(w.Key, out src) || !IsDetailColumn(src, b.ClientCurrency)) continue;
                    var line = FindLine(doc, w.Id);
                    if (line == null) continue;
                    line.SetRawCell(src, w.Value ?? "");
                    written++;
                    // Web, 2026-12-03: a № typed with Greek letters is stored in Latin — say so once.
                    if (greek == null && src == AiAccountingColumns.DocNumber && line.DocNumberGreek != null
                        && string.Equals(line.DocNumberGreek, w.Value, StringComparison.Ordinal))
                        greek = AiLaneText.GreekEdited(AiAccParse.Norm(line.DocNumberGreek), AiAccParse.Norm(line.DocNumber));
                }
            }

            if (written > 0) RecomputeRevalidate(b, doc);
            return EditorReply(s, b, pos, greek);
        }

        // ColumnHasColoredCells
        private static bool ColumnHasColoredCells(AiAccountingDocument doc, int src)
        {
            if (doc.IsDuplicate && IsDuplicateKey(src)) return true;
            foreach (var line in doc.Lines)
                if (doc.IsMissingCell(line.SourceRow, src)
                    || doc.IsViolationCell(line.SourceRow, src)) return true;
            return false;
        }

        // FlashFillColumn (double RIGHT-click): the clicked cell's value down the
        // whole column — only on a column that currently has coloured cells.
        public static object Flash(Workspace ws, AiFlashRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            int pos = DocPos(b, req.Doc);
            var doc = b.Documents[pos];

            int src;
            if (!AiGrid.TryCellSrc(req.Key, out src) || !IsDetailColumn(src, b.ClientCurrency))
                return EditorReply(s, b, pos, null);
            if (!ColumnHasColoredCells(doc, src))
                return EditorReply(s, b, pos, "„Попълни колоната“ работи само в колона с оцветени клетки.");

            var clicked = FindLine(doc, req.Row);
            if (clicked == null) return EditorReply(s, b, pos, null);

            // The grid shows (and the desktop copied) the normalised value.
            string val = AiAccParse.Norm(clicked.RawCell(src)) ?? "";
            foreach (var line in doc.Lines) line.SetRawCell(src, val);
            RecomputeRevalidate(b, doc);
            return EditorReply(s, b, pos, null);
        }

        private static bool HasPipe(params string[] values)
        {
            foreach (var v in values)
                if (v != null && v.IndexOf('|') >= 0) return true;
            return false;
        }

        // btnApplyOps_Click — the operation setter for the SELECTED documents. A
        // real cell write (same SetRawCell path as typing), not the output-only
        // override of the „Операции" editor.
        public static object ApplyOps(Workspace ws, AiOpsRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            int current = DocPosOrNone(b, req.Current);

            // SelectedDocuments: in batch order.
            var positions = AiGrid.Positions(req.DocIds, b.Documents.Count);
            positions.Sort();
            var docs = positions.Select(p => b.Documents[p]).ToList();
            if (docs.Count == 0)
            {
                RequestNotices.Info(OpsDialogTitle, "Маркирайте поне един документ в горната таблица.");
                return EditorReply(s, b, current, null);
            }

            // txtOpName.MaxLength = OperationNameMaxLength — the box never held more.
            string rawName = req.Name ?? "";
            if (rawName.Length > AiAccountingDocument.OperationNameMaxLength)
                rawName = rawName.Substring(0, AiAccountingDocument.OperationNameMaxLength);

            string code     = (req.Code ?? "").Trim();
            string name     = rawName.Trim();
            string cashCode = (req.CashCode ?? "").Trim();
            string cashName = (req.CashName ?? "").Trim();
            string folder   = (req.Folder ?? "").Trim();

            if (code.Length == 0 && name.Length == 0 &&
                cashCode.Length == 0 && cashName.Length == 0 && folder.Length == 0)
            {
                RequestNotices.Info(OpsDialogTitle, "Въведете поне едно от полетата (операция, операция в брой, папка).");
                return EditorReply(s, b, current, null);
            }

            // "|" is the BMScety field separator — strip it before it reaches a
            // cell, and say so.
            if (HasPipe(code, name, cashCode, cashName, folder))
            {
                code     = code.Replace("|", "");
                name     = name.Replace("|", "");
                cashCode = cashCode.Replace("|", "");
                cashName = cashName.Replace("|", "");
                folder   = folder.Replace("|", "");
                RequestNotices.Info(OpsDialogTitle, "Символът «|» не е разрешен (разделител във файла) и беше премахнат.");
                if (code.Length == 0 && name.Length == 0 &&
                    cashCode.Length == 0 && cashName.Length == 0 && folder.Length == 0)
                {
                    return new
                    {
                        seq = s.Seq,
                        rows = MasterRows(b),
                        client = ClientLabel(b),
                        detail = current >= 0 ? DetailDto(b, current) : null,
                        subtotal = SubtotalButton(b),
                        message = (string)null,
                        fields = new { code, name, cashCode, cashName, folder },
                    };
                }
            }

            bool wantsCash = cashCode.Length > 0 || cashName.Length > 0;
            int cashDocs = 0;

            foreach (var doc in docs)
            {
                // The cash pair belongs ONLY on documents settled in cash.
                bool isCash = doc.IsCash;
                if (isCash) cashDocs++;

                foreach (var line in doc.Lines)
                {
                    if (code.Length > 0)   line.SetRawCell(AiAccountingColumns.CreditOpCode, code);
                    if (name.Length > 0)   line.SetRawCell(AiAccountingColumns.CreditOpName, name);
                    if (folder.Length > 0) line.SetRawCell(AiAccountingColumns.FolderCode, folder);
                    if (isCash)
                    {
                        if (cashCode.Length > 0) line.SetRawCell(AiAccountingColumns.CashOpCode, cashCode);
                        if (cashName.Length > 0) line.SetRawCell(AiAccountingColumns.CashOpName, cashName);
                    }
                }
                doc.Recompute();
            }

            // One validation pass for the whole batch.
            Revalidate(b);

            if (wantsCash && cashDocs == 0)
            {
                RequestNotices.Info(OpsDialogTitle,
                    "Сред избраните документи няма плащане „в брой“ — полетата за операция в брой не бяха записани.\n\n" +
                    "Останалите полета са приложени.");
            }

            return EditorReply(s, b, current, null, applied: true);
        }

        // btnFix_Click, after ShowDialog: refresh the summary + gating.
        public static object FixClosed(Workspace ws)
        {
            var s = Session(ws);
            if (s.Batch != null) s.Status = BuildSummary(s.Batch);
            return State(ws);
        }

        // =====================================================================
        // Operation-name editor (AiAccountingOperationsForm)
        // =====================================================================

        private static List<GridColumnDto> OpsColumns()
        {
            return new List<GridColumnDto>
            {
                AiGrid.Col("idx", "№", "right"),
                AiGrid.Col("num", "Документ №"),
                AiGrid.Col("date", "Дата", "center"),
                AiGrid.Col("party", "Контрагент"),
                AiGrid.Col("total", "Общо", "right"),
                AiGrid.Col("op", "Операция (име)"),
                AiGrid.Col("chg", "Променена", "center"),
            };
        }

        private static List<GridRowDto> OpsRows(AiAccountingBatch b)
        {
            var list = new List<GridRowDto>(b.Documents.Count);
            for (int i = 0; i < b.Documents.Count; i++)
            {
                var d = b.Documents[i];
                var v = new Dictionary<string, object>
                {
                    { "idx", AiAccParse.Norm(d.DocumentIndex) ?? "" },
                    { "num", AiAccParse.Norm(d.DocNumber) ?? "" },
                    { "date", AiAccParse.Norm(d.RawDocDate) ?? "" },
                    { "party", AiAccParse.Norm(d.CounterpartyName) ?? "" },
                    { "total", d.SumTotal.ToString("0.00", Formats.BG) },
                    { "op", AiAccParse.Norm(d.MainOperationName) ?? "" },
                    { "chg", d.HasOperationOverride ? "✎ да" : "" },
                };
                var k = new Dictionary<string, double?>
                {
                    { "idx", AiGrid.Num(AiAccParse.Norm(d.DocumentIndex)) },
                    { "date", Formats.DateKey(AiAccParse.Date(d.RawDocDate)) },
                    { "total", (double)d.SumTotal },
                };
                var row = new GridRowDto
                {
                    Id = i + 1,
                    V = v,
                    K = k,
                    S = AiGrid.Blob(v),
                    X = new Dictionary<string, object> { { "changed", d.HasOperationOverride } },
                };
                AiGrid.MarkGreek(row, "num", d.DocNumberGreek);
                list.Add(row);
            }
            return list;
        }

        // RefreshChanges
        private static object Changes(AiAccountingBatch b)
        {
            var changes = OperationNameChange.CollectFrom(b);
            string text;
            if (changes.Count == 0)
            {
                text = "Няма промени. Имената идват директно от файла.";
            }
            else
            {
                var sb = new StringBuilder();
                foreach (var ch in changes)
                {
                    string num = ch.DocNumber ?? ("#" + ch.DocumentIndex);
                    string orig = string.IsNullOrEmpty(ch.OriginalName) ? "(празно)" : ch.OriginalName;
                    sb.Append("• Док " + num + "  —  «" + orig + "»  →  «" + ch.NewName + "»").Append('\n');
                }
                text = sb.ToString().TrimEnd();
            }
            return new { title = "Промени (" + changes.Count + "):", text, count = changes.Count };
        }

        private static object OpsReply(AiLaneSession<AiAccountingBatch> s, AiAccountingBatch b, string name)
        {
            return new
            {
                seq = s.Seq,
                title = OpsTitle,
                client = (string.IsNullOrWhiteSpace(b.ClientName) ? "—" : b.ClientName)
                    + "    ЕИК: " + (string.IsNullOrWhiteSpace(b.ClientEik) ? "—" : b.ClientEik)
                    + "    (" + b.Documents.Count + " документа)",
                hint = "Маркирайте един или повече документа, въведете ново име и натиснете «Приложи». "
                     + "Двоен клик върху документ отваря позициите му. Променя се само името (не кода) — до 30 знака.",
                nameLabel = "Ново име на операция:",
                maxLength = AiAccountingDocument.OperationNameMaxLength,
                columns = OpsColumns(),
                rows = OpsRows(b),
                changes = Changes(b),
                name,
            };
        }

        // btnOperations_Click → new AiAccountingOperationsForm(_batch, title)
        public static object OpsData(Workspace ws)
        {
            var s = Session(ws);
            var b = s.Batch;
            if (b == null || !s.Tested || b.Documents.Count == 0)
                throw new ApiException("„Операции (имена)“ е достъпно след проверка на файла.", DialogTitle);
            return OpsReply(s, b, null);
        }

        // btnApply_Click
        public static object ApplyName(Workspace ws, AiNameRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            var docs = AiGrid.Positions(req.DocIds, b.Documents.Count).Select(p => b.Documents[p]).ToList();
            if (docs.Count == 0)
            {
                RequestNotices.Info(NamesDialogTitle, "Маркирайте поне един документ.");
                return OpsReply(s, b, null);
            }

            string name = req.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                RequestNotices.Info(NamesDialogTitle,
                    "Въведете ново име, или използвайте «Изчисти промяната», за да върнете оригинала.");
                return OpsReply(s, b, null);
            }

            // "|" is the BMScety field separator — strip it and tell the user.
            if (name.IndexOf('|') >= 0)
            {
                name = name.Replace("|", "");
                RequestNotices.Info(NamesDialogTitle,
                    "Символът «|» не е разрешен (използва се като разделител във файла) и беше премахнат.");
                if (string.IsNullOrWhiteSpace(name)) return OpsReply(s, b, name);
            }

            foreach (var d in docs) d.SetOperationNameOverride(name);
            return OpsReply(s, b, name);
        }

        // btnRevert_Click
        public static object RevertName(Workspace ws, AiNameRequest req)
        {
            var s = Session(ws);
            var b = RequireBatch(s, req?.Seq);
            var docs = AiGrid.Positions(req.DocIds, b.Documents.Count).Select(p => b.Documents[p]).ToList();
            if (docs.Count == 0)
            {
                RequestNotices.Info(NamesDialogTitle, "Маркирайте поне един документ.");
                return OpsReply(s, b, null);
            }
            foreach (var d in docs) d.SetOperationNameOverride(null);
            return OpsReply(s, b, null);
        }

        // btnOperations_Click, after ShowDialog.
        public static object OpsClosed(Workspace ws)
        {
            var s = Session(ws);
            var b = s.Batch;
            if (b != null)
            {
                int overrides = 0;
                foreach (var d in b.Documents) if (d.HasOperationOverride) overrides++;
                s.Status = BuildSummary(b)
                    + (overrides > 0 ? "\n→ Преименувани операции: " + overrides : "");
            }
            return State(ws);
        }

        // =====================================================================
        // Positions (AiAccountingPositionsForm)
        // =====================================================================

        private static readonly DetCol[] PositionColumns =
        {
            new DetCol(AiAccountingColumns.Kind,            "[Q] Вид"),
            new DetCol(AiAccountingColumns.Article,         "[R] Артикул"),
            new DetCol(AiAccountingColumns.Quantity,        "[S] Колич."),
            new DetCol(AiAccountingColumns.Currency,        "[T] Валута"),
            new DetCol(AiAccountingColumns.UnitPrice,       "[U] Ед. цена"),
            new DetCol(AiAccountingColumns.SellerBase,      "[V] Основа"),
            new DetCol(AiAccountingColumns.SellerVat,       "[X] ДДС"),
            new DetCol(AiAccountingColumns.SellerTotal,     "[Y] Общо"),
            new DetCol(AiAccountingColumns.RevenueAcctCode, "[K] Сметка"),
            new DetCol(AiAccountingColumns.RevenueAcctName, "[L] Име сметка"),
            new DetCol(AiAccountingColumns.AnalyticCode,    "[M] Аналит."),
            new DetCol(AiAccountingColumns.AnalyticName,    "[N] Име аналит."),
            new DetCol(AiAccountingColumns.CreditOpCode,    "[AO] Кт код"),
            new DetCol(AiAccountingColumns.CreditOpName,    "[AP] Кт име (операция)"),
        };

        public static object Positions(Workspace ws, int? seq, int docId)
        {
            var s = Session(ws);
            var b = RequireBatch(s, seq);
            var d = b.Documents[DocPos(b, docId)];

            string opName = AiAccParse.Norm(d.MainOperationName) ?? "—";
            string header = "Документ № " + (AiAccParse.Norm(d.DocNumber) ?? ("#" + d.DocumentIndex))
                + "   ·   " + (AiAccParse.Norm(d.CounterpartyName) ?? "—")
                + "   ·   " + d.Lines.Count + " позиц.   ·   операция: " + opName
                + (d.HasOperationOverride ? "  (променена)" : "");

            var columns = new List<GridColumnDto>();
            foreach (var c in PositionColumns)
                columns.Add(AiGrid.Col(AiGrid.CellKey(c.Src), c.Header,
                    c.Src == AiAccountingColumns.Quantity || c.Src == AiAccountingColumns.UnitPrice
                    || NumericColumns.Contains(c.Src) ? "right" : "left"));

            var rows = new List<GridRowDto>();
            foreach (var line in d.Lines)
            {
                var v = new Dictionary<string, object>();
                foreach (var c in PositionColumns)
                    v[AiGrid.CellKey(c.Src)] = AiAccParse.Norm(line.RawCell(c.Src)) ?? "";
                rows.Add(new GridRowDto { Id = line.SourceRow, V = v, S = AiGrid.Blob(v) });
            }

            return new { title = "Позиции на документа", header, columns, rows };
        }
    }
}
