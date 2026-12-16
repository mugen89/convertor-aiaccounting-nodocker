using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.AiAccounting.Purchases;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiPurchases
{
    // „AI Accounting - Разходи/ Покупки" and its foreign mode „AI Accounting -
    // Чуждестранни покупки" — the stateless OCR purchases lane.
    //
    // A port of the desktop forms in AiAccounting/Purchases:
    //   AiPurchaseHubForm(foreign)  → launcher (the same form runs both modes);
    //   AiPurchaseReviewForm        → fix-issues editor;
    //   AiPurchaseOperationsForm    → operation-NAME override editor (hidden in
    //                                 the foreign mode, as on the desktop);
    //   AiPurchasePositionsForm     → read-only document lines.
    // The two modes keep separate working sets (the browser tab's workspace for
    // module "ai-purchases" holds both). The file is written by AiPurchaseOutput
    // → the shared PurchaseFileEmitter; nothing here formats output.
    public static class AiPurchasesLane
    {
        // The interface calls AI Accounting „Счетоводство Плюс" (2026-11-16).
        public const string OrdinaryTitle = "Счетоводство Плюс — Разходи";              // lblHeader
        public const string ForeignTitle = "Счетоводство Плюс — Чуждестранни разходи";  // AiPurchaseHubForm.ForeignTitle
        private const string OpsDialogTitle = "Операция за документите";             // AiPurchaseReviewForm.OpsDialogTitle
        private const string NamesDialogTitle = "Имена на операции";                 // AiPurchaseOperationsForm

        private static string Title(bool foreign) => foreign ? ForeignTitle : OrdinaryTitle;

        // AiPurchaseHubForm.DialogTitle
        private static string DialogTitle(bool foreign)
        {
            return foreign ? "Счетоводство Плюс - Чуждестранни разходи" : "Счетоводство Плюс - Разходи";
        }

        private static string SessionKey(bool foreign) => foreign ? "aipurch.foreign" : "aipurch.ordinary";

        internal static AiLaneSession<AiPurchaseBatch> Session(Workspace ws, bool foreign)
        {
            return ws.GetOrAdd(SessionKey(foreign), () => new AiLaneSession<AiPurchaseBatch>());
        }

        // „Чуждестранни разходи" keeps nothing between visits (web, 2026-11-16 —
        // the owner: a remembered «Валутни операции» is dangerous). The page
        // calls this when it opens and when it is left: the uploaded copy and
        // whatever was written next to it are deleted, and the working set starts
        // over — no file, no test, „Доставчик - количество", the codes PV / PN,
        // the default switches. Seq carries on, so nothing aimed at the old batch
        // can land in a new one.
        public static object Reset(Workspace ws, bool foreign)
        {
            var old = Session(ws, foreign);
            Uploads.Discard(old.File);
            ws.Set(SessionKey(foreign), new AiLaneSession<AiPurchaseBatch> { Seq = old.Seq });
            return State(ws, foreign);
        }

        // The two choices under „Вид Доставчик" (web, 2026-11-16; renamed
        // 2026-12-03 — the owner, from the accountants: «Количествени сметки» →
        // „Вид Доставчик", «Количество» → „Доставчик - количество (PV)",
        // «Валутни операции» → „Доставчик неколичествен - валута (PN)"). On the
        // foreign lane until 2026-12-15, on both since: the owner wanted the
        // quantities and the currencies of the foreign lane on this one too.
        private const string QuantityChoice = "Доставчик - количество";
        private const string CurrencyChoice = "Доставчик неколичествен - валута";

        // „Доставчик неколичествен - валута" in effect: „Вид Доставчик" on and
        // the second choice picked.
        private static bool CurrencyOn(AiLaneSession<AiPurchaseBatch> s)
        {
            return s.Quantities && s.CurrencyMode;
        }

        // „Доставчик - количество" in effect. Since 2026-12-06 its code goes
        // only on the payables of documents not in EUR, with their amount in
        // that currency, like the second choice's; with „Вид Доставчик" off the
        // payables keep PN and no slot is filled.
        private static bool QuantityCodeOn(AiLaneSession<AiPurchaseBatch> s)
        {
            return s.Quantities && !s.CurrencyMode;
        }

        // What the file puts in the quantity slots: nothing, or either choice's.
        private static int SlotsKey(AiLaneSession<AiPurchaseBatch> s)
        {
            return !s.Quantities ? 0 : s.CurrencyMode ? 2 : 1;
        }

        // Every validation of the lane: the engine's rules, then the currencies
        // of the ordinary export (AiPurchasesCurrency, 2026-12-15) — the engine's
        // Validate drops what that step adds, so the two always run together.
        private static void Revalidate(AiPurchaseBatch b)
        {
            AiPurchaseValidator.Validate(b);
            AiPurchasesCurrency.Apply(b);
        }

        // The payable's code as the file will carry it: trimmed, upper case,
        // no "|" (AiAccountCodes, shared with „Приходи" since 2026-12-06).
        private static string CleanMarker(string raw)
        {
            return AiAccountCodes.Clean(raw);
        }

        // „Дефиниране на подсметка" (2026-12-03) — AiAccountCodes.IsKnown.
        private static bool IsKnownCode(string code)
        {
            return AiAccountCodes.IsKnown(code);
        }

        // Конвертирай: the code of the choice in effect is there and known.
        private static void RequireCode(string code, string choice, string usual, bool foreign)
        {
            if (code.Length == 0)
                throw new ApiException("При „" + choice + "“ въведете кода за Кт сметката — обикновено " + usual + ".",
                                       DialogTitle(foreign));
            if (!IsKnownCode(code))
                throw new ApiException("Кодът „" + code + "“ при „" + choice + "“ не е от списъка „Дефиниране на подсметка“ "
                                       + "(ⓘ до „Вид Доставчик“) — например " + usual + ".", DialogTitle(foreign));
        }

        // Documents that are not purely EUR, and their currencies ("USD",
        // "GBP, USD").
        private static int CurrencyDocs(AiPurchaseBatch b, out string codes)
        {
            if (!b.ForeignLayout) return AiPurchasesCurrency.Count(b, out codes);
            int n = 0;
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var d in b.Documents)
            {
                if (!d.IsForeignCurrency && !d.MixedCurrency) continue;
                n++;
                foreach (var l in d.Lines)
                {
                    string c = AiPurchaseDocument.CurrencyCode(l.Currency);
                    if (c != "EUR") set.Add(c);
                }
            }
            codes = string.Join(", ", set);
            return n;
        }

        // =====================================================================
        // Launcher (AiPurchaseHubForm)
        // =====================================================================

        public static object State(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            var b = s.Batch;
            bool shown = s.Tested && b != null;
            bool issues = shown && b.HasIssues;
            bool clean = shown && !b.HasIssues;

            return new
            {
                lane = foreign ? "foreign-purchases" : "purchases",
                title = Title(foreign),
                foreign,
                fileName = s.FileName,
                quantities = s.Quantities,
                // The choice under „Вид Доставчик" (false = „Доставчик -
                // количество") and the payable's code of each choice.
                currency = s.CurrencyMode,
                marker = s.CurrencyMarker,
                quantityMarker = s.QuantityMarker,
                // «Курс към дата…» (ordinary; the foreign export has both amounts)
                rateDates = shown && AiPurchasesCurrency.Shown(b),
                accDate = s.AccDate,
                tested = s.Tested,
                seq = s.Seq,
                status = s.Status,
                actions = new
                {
                    fix = issues,
                    split = issues,
                    convert = clean,
                    // Operation names feed only the diary row, which a foreign
                    // document does not have — the button is hidden there.
                    operations = !foreign && shown && b.Documents.Count > 0,
                    operationsVisible = !foreign,
                },
                subtotal = (object)null,
                client = b == null ? null : new { name = b.ClientName, eik = b.ClientEik },
                counts = shown ? Counts(b) : null,
                columns = MasterColumns(foreign, shown ? b : null),
                docs = shown ? MasterRows(b) : null,
            };
        }

        // btnBrowse_Click. The foreign lane also deletes the copy it replaces
        // (it keeps no imported data it does not need — see Reset).
        public static object SelectFile(Workspace ws, bool foreign, UploadedFile up)
        {
            var s = Session(ws, foreign);
            if (foreign && s.File != null && !ReferenceEquals(s.File, up)) Uploads.Discard(s.File);
            s.SelectFile(up);
            return State(ws, foreign);
        }

        // chkAccDate_CheckedChanged (chkQuantities is read at Конвертирай time).
        // Web: also the choice under „Вид Доставчик" and the code of each. A
        // change of the accounting-date rule re-locks a finished test. So does
        // „Вид Доставчик" or its choice on the foreign lane, where the check
        // looks at the currency columns only with it on; on the ordinary one the
        // check is the same under either, so only the summary, which names the
        // choice, follows. The codes only shape the file and are read again at
        // Конвертирай.
        public static object SetOptions(Workspace ws, bool foreign, AiOptionsRequest req)
        {
            var s = Session(ws, foreign);
            int before = SlotsKey(s);

            if (req?.Quantities != null) s.Quantities = req.Quantities.Value;
            if (req?.Currency != null) s.CurrencyMode = req.Currency.Value;
            if (req?.Marker != null) s.CurrencyMarker = CleanMarker(req.Marker);
            if (req?.QuantityMarker != null) s.QuantityMarker = CleanMarker(req.QuantityMarker);

            string relock = null;
            if (SlotsKey(s) != before)
            {
                if (foreign) relock = AiLaneText.CurrencyChanged;
                else if (s.Tested) s.Status = BuildSummary(s.Batch, s);
            }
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
            return State(ws, foreign);
        }

        // EnsureParsed
        private static AiPurchaseBatch EnsureParsed(AiLaneSession<AiPurchaseBatch> s, bool foreign)
        {
            string path = s.File?.Path;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                RequestNotices.Info(DialogTitle(foreign), AiLaneText.ChooseFile);
                return null;
            }
            if (s.Batch != null && string.Equals(s.ParsedPath, path, StringComparison.OrdinalIgnoreCase))
                return s.Batch;

            try
            {
                s.Batch = foreign
                    ? AiForeignPurchaseParser.Parse(path)  // also runs validation
                    : AiPurchaseParser.Parse(path);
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
        public static object Test(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            s.Tested = false;

            var batch = EnsureParsed(s, foreign);
            if (batch == null)
            {
                s.Status = AiLaneText.TestFailed;
                return State(ws, foreign);
            }

            batch.AccountingDateEqualsDocDate = s.AccDate;
            batch.CurrencyOperations = foreign && s.Quantities;
            Revalidate(batch);

            s.Tested = true;
            s.Status = BuildSummary(batch, s);
            return State(ws, foreign);
        }

        // btnConvert_Click
        public static object Convert(Workspace ws, bool foreign, AiConvertRequest req)
        {
            var s = Session(ws, foreign);
            if (req?.Quantities != null && req.Quantities.Value != s.Quantities)
            {
                // On the foreign lane the main switch decides whether currency
                // amounts are booked (either choice since 2026-12-06; with
                // „Доставчик неколичествен - валута" alone before) — that
                // belongs to the test.
                if (foreign)
                    throw new ApiException(AiLaneText.CurrencyChanged, DialogTitle(foreign));
                s.Quantities = req.Quantities.Value;
            }
            if (req?.Marker != null) s.CurrencyMarker = CleanMarker(req.Marker);
            if (req?.QuantityMarker != null) s.QuantityMarker = CleanMarker(req.QuantityMarker);

            var b = s.Batch;
            if (b == null || b.Documents.Count == 0)
            {
                RequestNotices.Info(DialogTitle(foreign), "Няма документи за конвертиране.");
                return new { state = State(ws, foreign) };
            }
            if (!s.Tested || b.HasIssues)
                throw new ApiException("„Конвертирай“ е достъпно след проверка без открити проблеми. Натиснете «Провери».",
                                       DialogTitle(foreign));

            bool currency = CurrencyOn(s);
            if (foreign && b.CurrencyOperations != s.Quantities)
                throw new ApiException(AiLaneText.CurrencyChanged, DialogTitle(foreign));
            bool quantityCode = QuantityCodeOn(s);
            // on the ordinary lane the code is needed only when a document in
            // another currency is there to carry it
            bool codeUsed = foreign || AiPurchasesCurrency.Shown(b);
            if (currency && codeUsed)
                RequireCode(s.CurrencyMarker, CurrencyChoice, AiLaneSession<AiPurchaseBatch>.DefaultCurrencyMarker, foreign);
            if (quantityCode && codeUsed)
                RequireCode(s.QuantityMarker, QuantityChoice, AiLaneSession<AiPurchaseBatch>.DefaultQuantityMarker, foreign);

            string content = AiPurchaseOutput.Generate(b, s.Quantities, currency, s.CurrencyMarker,
                                                       quantityCode ? s.QuantityMarker : null);
            string name = Formats.DownloadName(req?.FileName, SuggestName(s, foreign), ".txt");
            s.Status = BuildSummary(b, s) + "\n→ Конвертирани " + b.Documents.Count + " документа.";
            return new
            {
                file = AiGrid.File(name, AiGrid.TxtMime, Formats.Cp1251.GetBytes(content)),
                state = State(ws, foreign),
            };
        }

        // „Курс към дата…" on the ordinary lane (2026-12-15, as on „Приходи"):
        // the day of the rate for the picked documents in another currency (none
        // picked = all of them), or back to the document date. Re-validates — a
        // day without a rate is a problem, one with a rate clears it — so the
        // check stays valid.
        public static object RateDate(Workspace ws, AiRateDateRequest req)
        {
            var s = Session(ws, false);
            var b = RequireBatch(s, false, req?.Seq);
            if (!s.Tested || !AiPurchasesCurrency.Shown(b))
                throw new ApiException("„Курс към дата…“ е за документите във валута след «Провери».", DialogTitle(false));

            DateTime? day = AiCurrencyRates.PickedDay(req?.Date, DialogTitle(false));
            List<int> positions = req?.DocIds == null || req.DocIds.Length == 0
                ? null
                : req.DocIds.Select(id => id - 1).ToList();
            int changed = AiPurchasesCurrency.SetDay(b, positions, day);
            if (changed == 0)
                throw new ApiException("Сред избраните документи няма документ във валута — изберете такива или махнете избора, "
                                       + "за да важи за всички.", DialogTitle(false));

            Revalidate(b);
            s.Status = BuildSummary(b, s);
            return new { changed, state = State(ws, false) };
        }

        // Development only (not mapped in the container): the file for the tested
        // batch EVEN WITH open issues — the CLAUDE.md regression gate runs the
        // generator on the raw samples. tools/compare-ai.mjs. No „Вид Доставчик"
        // codes and nothing turned into euro on purpose: every payable gets PN and
        // every amount stays as the export has it, as the desktop engine writes
        // it, so the comparison stays like for like.
        public static object DevGenerate(Workspace ws, bool foreign, AiConvertRequest req)
        {
            var s = Session(ws, foreign);
            if (s.Batch == null || !s.Tested) throw new ApiException(AiLaneText.NotTested);
            string content = AiPurchaseOutput.Generate(s.Batch, req?.Quantities ?? s.Quantities);
            return new
            {
                file = AiGrid.File(SuggestName(s, foreign), AiGrid.TxtMime, Formats.Cp1251.GetBytes(content)),
                issues = s.Batch.IssueDocumentCount,
            };
        }

        // SuggestName
        public static string SuggestName(AiLaneSession<AiPurchaseBatch> s, bool foreign)
        {
            return AiGrid.BaseName(s.FileName, "purchases") + (foreign ? "_chuzhdi_pokupki.txt" : "_pokupki.txt");
        }

        // btnSplit_Click — OK_/Issues_ written next to the uploaded copy and
        // handed to the browser (the desktop wrote them next to the original).
        public static object Split(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            if (!s.Tested || s.Batch == null || !s.Batch.HasIssues)
                throw new ApiException("„Раздели файла“ е достъпно след проверка, която е открила проблемни документи.", "Раздели файла");

            var batch = EnsureParsed(s, foreign);
            if (batch == null) return new { state = State(ws, foreign) };

            if (batch.Documents.Count == 0)
            {
                RequestNotices.Info("Раздели файла", "Няма документи за разделяне.");
                return new { state = State(ws, foreign) };
            }

            AiPurchaseSplitter.Result res;
            try
            {
                res = AiPurchaseSplitter.Split(s.ParsedPath, batch);
            }
            catch (Exception ex)
            {
                RequestNotices.Warning("Грешка", "Разделянето не успя:\n\n" + ex.Message);
                return new { state = State(ws, foreign) };
            }

            s.Status = BuildSummary(batch, s) + "\n" +
                "→ Редовни (" + res.OkDocs + "): " + Path.GetFileName(res.OkPath) + "\n" +
                "→ Проблемни (" + res.IssueDocs + "): " + Path.GetFileName(res.IssuesPath);

            return new
            {
                ok = AiGrid.SplitFile(res.OkPath, res.OkDocs),
                issues = AiGrid.SplitFile(res.IssuesPath, res.IssueDocs),
                state = State(ws, foreign),
            };
        }

        // BuildSummary — verbatim. The session says which choice under „Вид
        // Доставчик" the lane is on (web).
        private static string BuildSummary(AiPurchaseBatch batch, AiLaneSession<AiPurchaseBatch> s)
        {
            int problem = batch.IssueDocumentCount;
            int clean = batch.Documents.Count - problem;
            int cash = 0;
            foreach (var d in batch.Documents) if (d.IsCash) cash++;

            var sb = new StringBuilder();
            sb.Append("Клиент: " + (string.IsNullOrWhiteSpace(batch.ClientName) ? "—" : batch.ClientName)
                + "   ЕИК: " + (string.IsNullOrWhiteSpace(batch.ClientEik) ? "—" : batch.ClientEik)).Append('\n');
            sb.Append("Документи: " + batch.Documents.Count
                + "   —   редовни: " + clean + ",  проблемни: " + problem + "   (в брой: " + cash + ")").Append('\n');
            if (batch.ForeignLayout)
            {
                sb.Append("Чуждестранни: само статия 1 и 2 (бруто в евро, без 4531, без дневник) — "
                    + "ДДС се начислява с протокол.").Append('\n');

                // Web, 2026-11-16 (renamed 2026-12-03; both choices since
                // 2026-12-06) — what „Вид Доставчик" does with the currencies,
                // or would do.
                string codes;
                int n = CurrencyDocs(batch, out codes);
                string choice = s != null && s.CurrencyMode ? CurrencyChoice : QuantityChoice;
                if (batch.CurrencyOperations)
                    sb.Append(n > 0
                        ? choice + ": " + n + " документа във валута (" + codes + ") — към Кт сметката се записват "
                          + "сумата във валута (кол. Z) и кодът на избора; курсът се изчислява в Счетоводство Плюс. "
                          + "Документите в евро — с код PN и без сума във валута."
                        : choice + ": във файла няма документи във валута, различна от евро — всички Кт сметки са с код PN.").Append('\n');
                else if (n > 0)
                    sb.Append("Документи във валута, различна от евро: " + n + " (" + codes + "). "
                        + "Сумите във валута се записват само при включен „Вид Доставчик“.").Append('\n');
            }
            string inCurrency = CurrencyLine(batch, s);
            if (inCurrency != null) sb.Append(inCurrency).Append('\n');
            string greek = GreekLine(batch);
            if (greek != null) sb.Append(greek).Append('\n');
            if (problem > 0)
                sb.Append("Натиснете «Поправи проблемите», за да прегледате, "
                    + "или «Раздели файла», за да отделите редовните.").Append('\n');
            else
                sb.Append("Няма открити проблеми — готови за конвертиране.").Append('\n');
            return sb.ToString();
        }

        // Web, 2026-12-15 — the ordinary export's documents in another currency:
        // what the file does with them, in one line (null when there are none).
        private static string CurrencyLine(AiPurchaseBatch batch, AiLaneSession<AiPurchaseBatch> s)
        {
            if (batch.ForeignLayout) return null;
            string codes;
            int n = CurrencyDocs(batch, out codes);
            if (n == 0) return null;

            string text = (n == 1 ? "1 документ" : n + " документа") + " във валута, различна от евро"
                + (codes.Length > 0 ? " (" + codes + ")" : "")
                + " — сумите се записват в евро по курса към датата на документа (или към избраната с «Курс към дата…»)";
            if (!s.Quantities)
                return text + ". Сумата във валута се записва само при включен „Вид Доставчик“.";
            return (s.CurrencyMode ? CurrencyChoice : QuantityChoice) + ": " + text
                + ", а към Кт сметката — и сумата във валута (кол. Y) с кода на избора. "
                + "Документите в евро — с код PN и без сума във валута.";
        }

        // Web, 2026-12-03 — the documents whose № came with Greek letters, in
        // one line (null when there are none).
        private static string GreekLine(AiPurchaseBatch batch)
        {
            int n = 0;
            AiPurchaseDocument first = null;
            foreach (var d in batch.Documents)
            {
                if (d.DocNumberGreek == null) continue;
                n++;
                if (first == null) first = d;
            }
            return n == 0 ? null : AiLaneText.GreekNumbers("№ на документа", n, "документ", "документа",
                AiAccParse.Norm(first.DocNumberGreek), AiAccParse.Norm(first.DocNumber), "В таблицата");
        }

        private static object Counts(AiPurchaseBatch batch)
        {
            int problem = batch.IssueDocumentCount;
            int docs = batch.Documents.Count;
            int duplicates = batch.Documents.Count(d => d.IsDuplicate);
            int dateViolations = batch.Documents.Count(d => d.HasDateViolation);
            int cash = batch.Documents.Count(d => d.IsCash);
            // The documents not in EUR: always on the foreign lane, on the ordinary
            // one (2026-12-15) when there are any.
            string currencies;
            int currency = CurrencyDocs(batch, out currencies);
            if (!batch.ForeignLayout && currency == 0)
                return new { docs, clean = docs - problem, problem, duplicates, dateViolations, cash };
            return new { docs, clean = docs - problem, problem, duplicates, dateViolations, cash, currency, currencies };
        }

        // =====================================================================
        // Fix-issues editor (AiPurchaseReviewForm)
        // =====================================================================

        private sealed class DetCol
        {
            public readonly int Src;
            public readonly string Header;
            public DetCol(int src, string header) { Src = src; Header = header; }
        }

        private static readonly DetCol[] DetailColumns =
        {
            new DetCol(AiPurchaseColumns.GroupIndex,       "[A] №"),
            new DetCol(AiPurchaseColumns.DocCode,          "[C] Вид"),
            new DetCol(AiPurchaseColumns.DocNumber,        "[D] Документ №"),
            new DetCol(AiPurchaseColumns.DocDate,          "[E] Дата"),
            new DetCol(AiPurchaseColumns.SupplierName,     "[I] Доставчик"),
            new DetCol(AiPurchaseColumns.SupplierVat,      "[J] ЕИК"),
            new DetCol(AiPurchaseColumns.TaxPeriod,        "[H] Дан.период"),
            new DetCol(AiPurchaseColumns.AcctCode,         "[K] Дт сметка"),
            new DetCol(AiPurchaseColumns.AcctName,         "[L] Име сметка"),
            new DetCol(AiPurchaseColumns.AnalyticCode,     "[M] Аналит."),
            new DetCol(AiPurchaseColumns.AnalyticName,     "[N] Име аналит."),
            new DetCol(AiPurchaseColumns.Article,          "[R] Артикул"),
            new DetCol(AiPurchaseColumns.Quantity,         "[S] Колич."),
            // web, 2026-12-15: the amounts are in it — it decides the document's
            // amounts in euro (AiPurchasesCurrency)
            new DetCol(AiPurchaseColumns.Currency,         "[T] Валута"),
            new DetCol(AiPurchaseColumns.SellerBase,       "[V] Основа"),
            new DetCol(AiPurchaseColumns.SellerVat,        "[X] ДДС"),
            new DetCol(AiPurchaseColumns.SellerTotal,      "[Y] Общо"),
            new DetCol(AiPurchaseColumns.Treatment,        "[Z] Третиране"),
            new DetCol(AiPurchaseColumns.NoCredit,         "[AB] Без ДК"),
            new DetCol(AiPurchaseColumns.FullCreditNet,    "[AC] Пълен ДО"),
            new DetCol(AiPurchaseColumns.FullCreditVat,    "[AD] Пълен ДДС"),
            new DetCol(AiPurchaseColumns.PartialCreditNet, "[AE] Частичен ДО"),
            new DetCol(AiPurchaseColumns.PartialCreditVat, "[AF] Частичен ДДС"),
            new DetCol(AiPurchaseColumns.Payment,          "[AH] Плащане"),
            new DetCol(AiPurchaseColumns.PayableAccount,   "[AI] Кт сметка"),
            new DetCol(AiPurchaseColumns.CashAccount,      "[AJ] Каса(брой)"),
            new DetCol(AiPurchaseColumns.OperationCode,    "[AK] Код оп."),
            new DetCol(AiPurchaseColumns.OperationName,    "[AL] Име оп."),
            new DetCol(AiPurchaseColumns.CashOpCode,       "[AM] Код(брой)"),
            new DetCol(AiPurchaseColumns.CashOpName,       "[AN] Име(брой)"),
            new DetCol(AiPurchaseColumns.Comment,          "[AO] Коментар"),
            new DetCol(AiPurchaseColumns.FolderCode,       "[AP] Папка"),
        };

        // Web, 2026-11-16: the foreign export's lines also show the invoice
        // currency and the total in it (U / Z) — what „Доставчик неколичествен -
        // валута" (formerly «Валутни операции») books —
        // right after the EUR total, editable like the rest.
        private static readonly DetCol[] ForeignDetailColumns = BuildForeignDetailColumns();

        private static DetCol[] BuildForeignDetailColumns()
        {
            var list = new List<DetCol>();
            foreach (var c in DetailColumns)
            {
                if (c.Src == AiPurchaseColumns.Currency) continue;
                list.Add(c);
                if (c.Src != AiPurchaseColumns.SellerTotal) continue;
                list.Add(new DetCol(AiPurchaseColumns.Currency, "[T] Валута"));
                list.Add(new DetCol(AiPurchaseColumns.CurrencyTotal, "[Z] Общо във валута"));
            }
            return list.ToArray();
        }

        private static DetCol[] ColumnsFor(bool foreignLayout)
        {
            return foreignLayout ? ForeignDetailColumns : DetailColumns;
        }

        private static readonly HashSet<int> NumericColumns = new HashSet<int>
        {
            AiPurchaseColumns.Quantity, AiPurchaseColumns.SellerBase, AiPurchaseColumns.SellerVat,
            AiPurchaseColumns.SellerTotal, AiPurchaseColumns.NoCredit, AiPurchaseColumns.FullCreditNet,
            AiPurchaseColumns.FullCreditVat, AiPurchaseColumns.PartialCreditNet, AiPurchaseColumns.PartialCreditVat,
            AiPurchaseColumns.CurrencyTotal,
        };

        // HeaderOf — on the foreign export the same field sits in another column,
        // so the letter is re-derived, and the amounts are labelled EUR.
        private static string HeaderOf(DetCol c, bool foreignLayout)
        {
            if (!foreignLayout) return c.Header;

            string caption = c.Header.Substring(c.Header.IndexOf(']') + 2);
            switch (c.Src)
            {
                case AiPurchaseColumns.SupplierVat: caption = "VAT / ЕИК"; break;
                case AiPurchaseColumns.SellerBase:
                case AiPurchaseColumns.SellerVat:
                case AiPurchaseColumns.SellerTotal: caption += " EUR"; break;
            }
            return "[" + AiPurchaseColumns.Letter(c.Src, true) + "] " + caption;
        }

        private static bool IsDetailColumn(int src, bool foreignLayout)
        {
            foreach (var c in ColumnsFor(foreignLayout)) if (c.Src == src) return true;
            return false;
        }

        private static List<GridColumnDto> DetailColumnDtos(bool foreignLayout)
        {
            var list = new List<GridColumnDto>();
            foreach (var c in ColumnsFor(foreignLayout))
                list.Add(AiGrid.Col(AiGrid.CellKey(c.Src), HeaderOf(c, foreignLayout),
                    NumericColumns.Contains(c.Src) ? "right" : "left", readOnly: false));
            return list;
        }

        // BuildSummaryTable / FillSummaryRow. The foreign export adds the
        // invoice currency and the total in it after „Общо" (web, 2026-11-16);
        // an ordinary one with a document in another currency adds the rate too
        // (2026-12-15) — its „Основа", „ДДС" and „Общо" are in euro by it.
        internal static List<GridColumnDto> MasterColumns(bool foreign, AiPurchaseBatch b)
        {
            var list = new List<GridColumnDto>
            {
                AiGrid.Col("st", "Статус", "center"),
                AiGrid.Col("idx", "№", "right"),
                AiGrid.Col("num", "Документ №"),
                AiGrid.Col("date", "Дата", "center"),
                AiGrid.Col("party", "Доставчик"),
                AiGrid.Col("vat", "ЕИК/ДДС"),
                AiGrid.Col("acct", "Кт"),
                AiGrid.Col("lines", "Редове", "right"),
                AiGrid.Col("accts", "Сметки", "right"),
                AiGrid.Col("net", "Основа", "right"),
                AiGrid.Col("tax", "ДДС", "right"),
                AiGrid.Col("total", "Общо", "right"),
            };
            if (foreign)
            {
                list.Add(AiGrid.Col("cur", "Валута", "center"));
                list.Add(AiGrid.Col("curamt", "Във валута", "right"));
            }
            else if (AiPurchasesCurrency.Shown(b))
                list.AddRange(AiCurrencyRates.Columns());
            list.Add(AiGrid.Col("pay", "Плащане"));
            list.Add(AiGrid.Col("folder", "Папка", "right"));
            return list;
        }

        private static string Money(decimal? v)
        {
            return v.HasValue ? v.Value.ToString("0.00", Formats.BG) : "";
        }

        private static GridRowDto MasterRow(AiPurchaseDocument d, int pos, bool currency)
        {
            var bg = Formats.BG;
            var booked = AiPurchasesCurrency.Booked(d);
            var v = new Dictionary<string, object>
            {
                { "st", d.HasIssues ? "⚠ " + d.Issues.Count : "OK" },
                { "idx", AiAccParse.Norm(d.DocumentIndex) ?? "" },
                { "num", AiAccParse.Norm(d.DocNumber) ?? "" },
                { "date", AiAccParse.Norm(d.RawDocDate) ?? "" },
                { "party", AiAccParse.Norm(d.SupplierName) ?? "" },
                { "vat", AiAccParse.Norm(d.SupplierVat) ?? "" },
                { "acct", AiAccParse.Norm(d.PayableAccount) ?? "" },
                { "lines", d.Lines.Count.ToString(CultureInfo.InvariantCulture) },
                { "accts", d.Accounts.Count.ToString(CultureInfo.InvariantCulture) },
                { "net", Money(booked.Net) },
                { "tax", Money(booked.Tax) },
                { "total", Money(booked.Gross) },
                { "pay", AiAccParse.Norm(d.Payment) ?? "" },
                { "folder", AiAccParse.Norm(d.FolderCode) ?? "" },
            };
            var k = new Dictionary<string, double?>
            {
                { "st", d.HasIssues ? d.Issues.Count : 0 },
                { "idx", AiGrid.Num(AiAccParse.Norm(d.DocumentIndex)) },
                { "date", Formats.DateKey(AiAccParse.Date(d.RawDocDate)) },
                { "lines", d.Lines.Count },
                { "accts", d.Accounts.Count },
                { "net", AiGrid.Num(booked.Net) },
                { "tax", AiGrid.Num(booked.Tax) },
                { "total", AiGrid.Num(booked.Gross) },
            };
            var x = new Dictionary<string, object> { { "issues", d.HasIssues }, { "dup", d.IsDuplicate } };
            if (d.ForeignLayout)
            {
                // Σ Z only when every line has its Z — a partial sum would read as an amount.
                bool amount = d.IsForeignCurrency && d.Lines.All(l => AiAccParse.Norm(l.RawCurrencyTotal) != null);
                v["cur"] = d.MixedCurrency ? "смесени" : (d.Currency ?? "");
                v["curamt"] = amount ? d.SumCurrency.ToString("0.00", bg) : "";
                k["curamt"] = amount ? (double)d.SumCurrency : (double?)null;
            }
            else if (currency)
                AiCurrencyRates.Cells(d.Conversion, AiPurchasesCurrency.IsForeign(d), d.RateDate, d.RawDocDate, v, k, x);
            var row = new GridRowDto
            {
                Id = pos + 1,
                V = v,
                K = k,
                S = AiGrid.Blob(v),
                X = x,
            };
            AiGrid.MarkGreek(row, "num", d.DocNumberGreek);
            return row;
        }

        internal static List<GridRowDto> MasterRows(AiPurchaseBatch b)
        {
            bool currency = AiPurchasesCurrency.Shown(b);
            var list = new List<GridRowDto>(b.Documents.Count);
            for (int i = 0; i < b.Documents.Count; i++) list.Add(MasterRow(b.Documents[i], i, currency));
            return list;
        }

        // ShowDetail + dgvLines_CellFormatting: red = missing critical cell,
        // violation colour = date/period mismatch (E + H), orange = duplicate key.
        private static List<GridRowDto> DetailRows(AiPurchaseDocument doc)
        {
            var list = new List<GridRowDto>(doc.Lines.Count);
            var columns = ColumnsFor(doc.ForeignLayout);
            foreach (var line in doc.Lines)
            {
                var v = new Dictionary<string, object>(columns.Length);
                Dictionary<string, double?> k = null;
                List<string> inv = null;
                Dictionary<string, string> tint = null;
                foreach (var c in columns)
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
                AiGrid.MarkGreek(row, AiGrid.CellKey(AiPurchaseColumns.DocNumber), line.DocNumberGreek);
                list.Add(row);
            }
            return list;
        }

        private static bool IsDuplicateKey(int src)
        {
            foreach (int k in AiPurchaseValidator.DuplicateKeyColumns)
                if (k == src) return true;
            return false;
        }

        // UpdateClientLabel
        private static object ClientLabel(AiPurchaseBatch b)
        {
            int issueDocs = b.IssueDocumentCount;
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
        private static string DetailHeader(AiPurchaseDocument doc)
        {
            return "Документ " + (AiAccParse.Norm(doc.DocNumber) ?? ("#" + doc.DocumentIndex))
                + "  —  " + doc.Lines.Count + " ред(а)"
                + (doc.HasIssues ? "   ⚠ " + doc.Issues.Count + " проблем(а)" : "   ✔ без проблеми");
        }

        private static string IssuesText(AiPurchaseDocument doc)
        {
            return doc.HasIssues
                ? "• " + string.Join("\n• ", doc.Issues)
                : "Няма открити проблеми.";
        }

        // SyncOperationFields
        private static object OpsFields(AiPurchaseDocument doc)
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

        private static object DetailDto(AiPurchaseBatch b, int pos)
        {
            var doc = b.Documents[pos];
            return new
            {
                id = pos + 1,
                header = DetailHeader(doc),
                hint = AiLaneText.EditHint,
                hasIssues = doc.HasIssues,
                issues = IssuesText(doc),
                rows = DetailRows(doc),
                ops = OpsFields(doc),
            };
        }

        private static AiPurchaseBatch RequireBatch(AiLaneSession<AiPurchaseBatch> s, bool foreign, int? seq)
        {
            if (s.Batch == null) throw new ApiException(AiLaneText.NotTested, DialogTitle(foreign));
            if (seq.HasValue && seq.Value != s.Seq) throw new ApiException(AiLaneText.StaleBatch, DialogTitle(foreign));
            return s.Batch;
        }

        private static int DocPos(AiPurchaseBatch b, int docId, bool foreign)
        {
            int pos = docId - 1;
            if (pos < 0 || pos >= b.Documents.Count) throw new ApiException("Документът не е намерен.", DialogTitle(foreign));
            return pos;
        }

        private static int DocPosOrNone(AiPurchaseBatch b, int? docId)
        {
            if (docId == null) return -1;
            int pos = docId.Value - 1;
            return pos >= 0 && pos < b.Documents.Count ? pos : -1;
        }

        private static object EditorReply(AiLaneSession<AiPurchaseBatch> s, AiPurchaseBatch b, int pos, string message, bool applied = false)
        {
            return new
            {
                seq = s.Seq,
                applied,
                // a currency typed in [T] brings the rate's columns, and turns
                // the amounts into euro (web, 2026-12-15)
                columns = MasterColumns(b.ForeignLayout, b),
                rows = MasterRows(b),
                client = ClientLabel(b),
                detail = pos >= 0 ? DetailDto(b, pos) : null,
                subtotal = (object)null,
                message,
            };
        }

        // btnFix_Click → new AiPurchaseReviewForm(_batch)
        public static object FixData(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            var b = s.Batch;
            if (b == null || !s.Tested || !b.HasIssues)
                throw new ApiException("„Поправи проблемите“ е достъпно след проверка, която е открила проблеми.", DialogTitle(foreign));
            return new
            {
                seq = s.Seq,
                // AiPurchaseReviewForm: designer Text, or the foreign title.
                title = b.ForeignLayout ? ForeignTitle : OrdinaryTitle,
                fileLabel = "Файл: " + (string.IsNullOrWhiteSpace(s.FileName) ? "—" : Path.GetFileName(s.FileName)),
                client = ClientLabel(b),
                columns = MasterColumns(b.ForeignLayout, b),
                rows = MasterRows(b),
                detailColumns = DetailColumnDtos(b.ForeignLayout),
                subtotal = (object)null,
                subtotalVisible = false,
                opNameMax = AiPurchaseDocument.OperationNameMaxLength,
                cashHint = "„в брой“ се записва само в документите в брой",
            };
        }

        public static object Detail(Workspace ws, bool foreign, int? seq, int docId)
        {
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, seq);
            return DetailDto(b, DocPos(b, docId, foreign));
        }

        // RecomputeRevalidateRefresh
        private static void RecomputeRevalidate(AiPurchaseBatch b, AiPurchaseDocument doc)
        {
            doc.Recompute();
            Revalidate(b);
        }

        // dgvLines_CellEndEdit / PasteFromClipboard
        public static object Cells(Workspace ws, bool foreign, AiCellsRequest req)
        {
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, req?.Seq);
            int pos = DocPos(b, req.Doc, foreign);
            var doc = b.Documents[pos];

            int written = 0;
            string greek = null;
            if (req.Writes != null)
            {
                foreach (var w in req.Writes)
                {
                    int src;
                    if (w == null || !AiGrid.TryCellSrc(w.Key, out src) || !IsDetailColumn(src, b.ForeignLayout)) continue;
                    var line = doc.FindLine(w.Id);
                    if (line == null) continue;
                    line.SetRawCell(src, w.Value ?? "");
                    written++;
                    // Web, 2026-12-03: a № typed with Greek letters is stored in Latin — say so once.
                    if (greek == null && src == AiPurchaseColumns.DocNumber && line.DocNumberGreek != null
                        && string.Equals(line.DocNumberGreek, w.Value, StringComparison.Ordinal))
                        greek = AiLaneText.GreekEdited(AiAccParse.Norm(line.DocNumberGreek), AiAccParse.Norm(line.DocNumber));
                }
            }

            if (written > 0) RecomputeRevalidate(b, doc);
            return EditorReply(s, b, pos, greek);
        }

        // ColumnHasColoredCells
        private static bool ColumnHasColoredCells(AiPurchaseDocument doc, int src)
        {
            if (doc.IsDuplicate && IsDuplicateKey(src)) return true;
            foreach (var line in doc.Lines)
                if (doc.IsMissingCell(line.SourceRow, src)
                    || doc.IsViolationCell(line.SourceRow, src)) return true;
            return false;
        }

        // FlashFillColumn (double RIGHT-click)
        public static object Flash(Workspace ws, bool foreign, AiFlashRequest req)
        {
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, req?.Seq);
            int pos = DocPos(b, req.Doc, foreign);
            var doc = b.Documents[pos];

            int src;
            if (!AiGrid.TryCellSrc(req.Key, out src) || !IsDetailColumn(src, b.ForeignLayout))
                return EditorReply(s, b, pos, null);
            if (!ColumnHasColoredCells(doc, src))
                return EditorReply(s, b, pos, "„Попълни колоната“ работи само в колона с оцветени клетки.");

            var clicked = doc.FindLine(req.Row);
            if (clicked == null) return EditorReply(s, b, pos, null);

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

        // btnApplyOps_Click
        public static object ApplyOps(Workspace ws, bool foreign, AiOpsRequest req)
        {
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, req?.Seq);
            int current = DocPosOrNone(b, req.Current);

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
            if (rawName.Length > AiPurchaseDocument.OperationNameMaxLength)
                rawName = rawName.Substring(0, AiPurchaseDocument.OperationNameMaxLength);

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
                        subtotal = (object)null,
                        message = (string)null,
                        fields = new { code, name, cashCode, cashName, folder },
                    };
                }
            }

            bool wantsCash = cashCode.Length > 0 || cashName.Length > 0;
            int cashDocs = 0;

            foreach (var doc in docs)
            {
                bool isCash = doc.IsCash;
                if (isCash) cashDocs++;

                foreach (var line in doc.Lines)
                {
                    if (code.Length > 0)   line.SetRawCell(AiPurchaseColumns.OperationCode, code);
                    if (name.Length > 0)   line.SetRawCell(AiPurchaseColumns.OperationName, name);
                    if (folder.Length > 0) line.SetRawCell(AiPurchaseColumns.FolderCode, folder);
                    if (isCash)
                    {
                        if (cashCode.Length > 0) line.SetRawCell(AiPurchaseColumns.CashOpCode, cashCode);
                        if (cashName.Length > 0) line.SetRawCell(AiPurchaseColumns.CashOpName, cashName);
                    }
                }
                doc.Recompute();
            }

            Revalidate(b);

            if (wantsCash && cashDocs == 0)
            {
                RequestNotices.Info(OpsDialogTitle,
                    "Сред избраните документи няма плащане „в брой“ — полетата за операция в брой не бяха записани.\n\n" +
                    "Останалите полета са приложени.");
            }

            return EditorReply(s, b, current, null, applied: true);
        }

        // btnFix_Click, after ShowDialog: re-validate, summary, gating.
        public static object FixClosed(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            if (s.Batch != null)
            {
                Revalidate(s.Batch);
                s.Status = BuildSummary(s.Batch, s);
            }
            return State(ws, foreign);
        }

        // =====================================================================
        // Operation-name editor (AiPurchaseOperationsForm) — ordinary mode only
        // =====================================================================

        private static List<GridColumnDto> OpsColumns()
        {
            return new List<GridColumnDto>
            {
                AiGrid.Col("idx", "№", "right"),
                AiGrid.Col("num", "Документ №"),
                AiGrid.Col("date", "Дата", "center"),
                AiGrid.Col("party", "Доставчик"),
                AiGrid.Col("total", "Общо", "right"),
                AiGrid.Col("code", "Код"),
                AiGrid.Col("op", "Операция (име)"),
                AiGrid.Col("chg", "Променена", "center"),
            };
        }

        private static List<GridRowDto> OpsRows(AiPurchaseBatch b)
        {
            var list = new List<GridRowDto>(b.Documents.Count);
            for (int i = 0; i < b.Documents.Count; i++)
            {
                var d = b.Documents[i];
                decimal? total = AiPurchasesCurrency.Booked(d).Gross;
                var v = new Dictionary<string, object>
                {
                    { "idx", AiAccParse.Norm(d.DocumentIndex) ?? "" },
                    { "num", AiAccParse.Norm(d.DocNumber) ?? "" },
                    { "date", AiAccParse.Norm(d.RawDocDate) ?? "" },
                    { "party", AiAccParse.Norm(d.SupplierName) ?? "" },
                    { "total", Money(total) },
                    { "code", AiAccParse.Norm(d.MainOperationCode) ?? "" },
                    { "op", AiAccParse.Norm(d.MainOperationName) ?? "" },
                    { "chg", d.HasOperationOverride ? "✎ да" : "" },
                };
                var k = new Dictionary<string, double?>
                {
                    { "idx", AiGrid.Num(AiAccParse.Norm(d.DocumentIndex)) },
                    { "date", Formats.DateKey(AiAccParse.Date(d.RawDocDate)) },
                    { "total", AiGrid.Num(total) },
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
        private static object Changes(AiPurchaseBatch b)
        {
            var changed = new List<AiPurchaseDocument>();
            foreach (var d in b.Documents)
                if (d.HasOperationOverride) changed.Add(d);

            string text;
            if (changed.Count == 0)
            {
                text = "Няма промени. Имената идват директно от файла.";
            }
            else
            {
                var sb = new StringBuilder();
                foreach (var d in changed)
                {
                    string num = AiAccParse.Norm(d.DocNumber) ?? ("#" + d.DocumentIndex);
                    string orig = string.IsNullOrEmpty(d.ResolvedOperationName) ? "(празно)" : d.ResolvedOperationName;
                    sb.Append("• Док " + num + "  —  «" + orig + "»  →  «" + d.OperationNameOverride + "»").Append('\n');
                }
                text = sb.ToString().TrimEnd();
            }
            return new { title = "Промени (" + changed.Count + "):", text, count = changed.Count };
        }

        private static object OpsReply(AiLaneSession<AiPurchaseBatch> s, AiPurchaseBatch b, string name)
        {
            return new
            {
                seq = s.Seq,
                title = "Имена на операции — Разходи",
                client = (string.IsNullOrWhiteSpace(b.ClientName) ? "—" : b.ClientName)
                    + "    ЕИК: " + (string.IsNullOrWhiteSpace(b.ClientEik) ? "—" : b.ClientEik)
                    + "    (" + b.Documents.Count + " документа)",
                hint = "Маркирайте един или повече документа, въведете ново име и натиснете «Приложи». "
                     + "Двоен клик върху документ отваря редовете му. Променя се само името (не кода) — до 30 знака.",
                nameLabel = "Ново име на операция (Row 3, ≤30):",
                maxLength = AiPurchaseDocument.OperationNameMaxLength,
                columns = OpsColumns(),
                rows = OpsRows(b),
                changes = Changes(b),
                name,
            };
        }

        private static void RequireOrdinary(bool foreign)
        {
            if (foreign)
                throw new ApiException("Имената на операциите се ползват само в дневника, който чуждестранните разходи нямат.",
                                       DialogTitle(true));
        }

        public static object OpsData(Workspace ws, bool foreign)
        {
            RequireOrdinary(foreign);
            var s = Session(ws, foreign);
            var b = s.Batch;
            if (b == null || !s.Tested || b.Documents.Count == 0)
                throw new ApiException("„Операции (имена)“ е достъпно след проверка на файла.", DialogTitle(foreign));
            return OpsReply(s, b, null);
        }

        // btnApply_Click
        public static object ApplyName(Workspace ws, bool foreign, AiNameRequest req)
        {
            RequireOrdinary(foreign);
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, req?.Seq);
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

            if (name.IndexOf('|') >= 0)
            {
                name = name.Replace("|", "");
                RequestNotices.Info(NamesDialogTitle, "Символът «|» не е разрешен (разделител във файла) и беше премахнат.");
                if (string.IsNullOrWhiteSpace(name)) return OpsReply(s, b, name);
            }

            foreach (var d in docs) d.SetOperationNameOverride(name);
            return OpsReply(s, b, name);
        }

        // btnRevert_Click
        public static object RevertName(Workspace ws, bool foreign, AiNameRequest req)
        {
            RequireOrdinary(foreign);
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, req?.Seq);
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
        public static object OpsClosed(Workspace ws, bool foreign)
        {
            var s = Session(ws, foreign);
            if (s.Batch != null) s.Status = BuildSummary(s.Batch, s);
            return State(ws, foreign);
        }

        // =====================================================================
        // Positions (AiPurchasePositionsForm)
        // =====================================================================

        public static object Positions(Workspace ws, bool foreign, int? seq, int docId)
        {
            var s = Session(ws, foreign);
            var b = RequireBatch(s, foreign, seq);
            var doc = b.Documents[DocPos(b, docId, foreign)];
            var bg = Formats.BG;

            string header = "Документ № " + (AiAccParse.Norm(doc.DocNumber) ?? "—")
                + "   •   " + (AiAccParse.Norm(doc.SupplierName) ?? "—")
                + "   •   редове: " + doc.Lines.Count;

            var columns = new List<GridColumnDto>
            {
                AiGrid.Col("row", "Ред", "right"),
                AiGrid.Col("acct", "Сметка (Дт)"),
                AiGrid.Col("sub", "Аналит."),
                AiGrid.Col("article", "Артикул"),
                AiGrid.Col("qty", "Колич.", "right"),
                AiGrid.Col("net", "Основа", "right"),
                AiGrid.Col("vat", "ДДС", "right"),
                AiGrid.Col("total", "Общо", "right"),
                AiGrid.Col("treat", "Третиране"),
                AiGrid.Col("op", "Операция"),
            };
            // The foreign export: the invoice currency and the line's total in it.
            if (doc.ForeignLayout)
            {
                columns.Insert(8, AiGrid.Col("cur", "Валута", "center"));
                columns.Insert(9, AiGrid.Col("curamt", "Във валута", "right"));
            }
            // The ordinary export of a document in another currency: the lines
            // are in it, the documents grid is in euro (2026-12-15).
            bool inCurrency = AiPurchasesCurrency.IsForeign(doc);
            if (inCurrency)
            {
                columns.Insert(5, AiGrid.Col("cur", "Валута", "center"));
                header += "   •   сумите са във валутата на документа, както са във файла";
            }

            var rows = new List<GridRowDto>();
            foreach (var l in doc.Lines)
            {
                string opCode = AiAccParse.Norm(l.OperationCode);
                var v = new Dictionary<string, object>
                {
                    { "row", l.SourceRow.ToString(CultureInfo.InvariantCulture) },
                    { "acct", AiAccParse.Norm(l.AcctCode) ?? "" },
                    { "sub", AiAccParse.Norm(l.AnalyticCode) ?? "" },
                    { "article", AiAccParse.Norm(l.Article) ?? "" },
                    { "qty", l.Quantity.ToString("0.###", bg) },
                    { "net", l.SellerBase.ToString("0.00", bg) },
                    { "vat", l.SellerVat.ToString("0.00", bg) },
                    { "total", l.SellerTotal.ToString("0.00", bg) },
                    { "treat", AiAccParse.Norm(l.Treatment) ?? "" },
                    { "op", (AiAccParse.Norm(l.OperationName) ?? "") + (opCode != null ? "  (" + opCode + ")" : "") },
                };
                var k = new Dictionary<string, double?>
                {
                    { "row", l.SourceRow },
                    { "qty", (double)l.Quantity },
                    { "net", (double)l.SellerBase },
                    { "vat", (double)l.SellerVat },
                    { "total", (double)l.SellerTotal },
                };
                if (doc.ForeignLayout)
                {
                    bool hasZ = AiAccParse.Norm(l.RawCurrencyTotal) != null;
                    v["cur"] = AiPurchaseDocument.CurrencyCode(l.Currency);
                    v["curamt"] = hasZ ? l.CurrencyTotal.ToString("0.00", bg) : "";
                    k["curamt"] = hasZ ? (double)l.CurrencyTotal : (double?)null;
                }
                else if (inCurrency) v["cur"] = AiAccParse.Norm(l.Currency) ?? "";
                rows.Add(new GridRowDto { Id = l.SourceRow, V = v, K = k, S = AiGrid.Blob(v) });
            }

            return new { title = "Редове на документа", header, columns, rows };
        }
    }
}
