using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.Web.Infrastructure;
using SchetiSalesConvertor.Web.Rates;

namespace SchetiSalesConvertor.Web.AiSales
{
    // „Вид Клиент" — „Счетоводство Плюс - Приходи" (2026-12-06 as „Клиент във
    // валута"; renamed 2026-12-07 and given a second choice — the accountant's
    // „Настройки клиенти", the twin of „Вид Доставчик").
    //
    // The owner: the sales export comes with the amounts already in euro, the
    // original amount is missing, and the lane should book an invoice in
    // another currency the way „Вид Доставчик" does on „Чуждестранни разходи".
    // The export names the currency (col T) but has no amount in it, so the
    // amount is worked out from the installation's exchange rates (Web/Rates):
    // Σ col Y × the rate for the document date — or for the day the user
    // picked („Курс към дата…") — to the cent. Счетоводство Плюс divides the
    // two amounts back into a rate, so a cent either way does not matter (the
    // owner, 2026-12-06). The amount goes in the receivable's (Дт, col AM)
    // quantity slot under the code of the choice — „Клиент - количество"
    // (DefaultCode) or „Клиент неколичествен - валута" (NonQuantityCode),
    // unless the user typed another; a document in euro keeps AN and an empty
    // slot. The two choices differ only in that code. The cash payment's
    // statement is not changed (the owner: not known yet).
    //
    // Only with „Вид Клиент" on — switched on by hand, file by file; since
    // 2026-12-07 on its own (until then it also needed «Количествени
    // сметки», which is now only the revenue accounts' switch). With it off
    // nothing here runs: the grid, the check and the file are what they were
    // (AiAccountingBatch.ClientCurrency = false → every Currency is null).
    // The foreign lane does not use the rates: its export has the amount in
    // the currency (col Z).
    internal static class AiSalesCurrency
    {
        // The receivable's code under „Клиент - количество" when none is
        // typed: AV — активна, партидна, валута, към дата (AccountCodes.tsx),
        // the active twin of the PV that „Вид Доставчик" writes to a supplier:
        // 411 is active, which is why a euro document gets AN and not PN. The
        // owner was not sure (it might be PV) — the launcher's box takes any
        // code from the list.
        public const string DefaultCode = "AV";

        // … and under „Клиент неколичествен - валута" (2026-12-07): AN, the
        // code a euro document keeps — the twin of the PN of „Доставчик
        // неколичествен - валута".
        public const string NonQuantityCode = "AN";

        private const string Field = "Валута";

        // After every AiAccountingValidator.Validate (which drops the issues
        // this adds): each document's Currency, and the problems.
        public static void Apply(AiAccountingBatch batch)
        {
            if (batch == null) return;
            if (!batch.ClientCurrency)
            {
                foreach (var d in batch.Documents) d.Currency = null;
                return;
            }

            var store = RateStore.Instance;
            HashSet<string> everKnown = null; // the codes the tables have had — read once, only for a message
            foreach (var d in batch.Documents)
            {
                var c = Resolve(d, store);
                d.Currency = c;
                if (!c.IsEuro) Report(d, c, store, ref everKnown);
            }
        }

        // The document's currency, the day and rate it takes, the amount in it.
        private static AiAccountingCurrency Resolve(AiAccountingDocument d, RateStore store)
        {
            string code = null, raw = null;
            bool mixed = false;
            foreach (var line in d.Lines)
            {
                string cell = AiAccParse.Norm(line.Currency); // the OCR writes "-" for nothing
                if (cell == null) continue;
                string c = Currencies.Normalise(cell);
                if (code == null) { code = c; raw = cell; }
                else if (!string.Equals(code, c, StringComparison.Ordinal)) mixed = true;
            }

            // No currency stated = euro, as the amounts are.
            var cur = new AiAccountingCurrency { Code = mixed ? null : (code ?? Currencies.Euro), Raw = raw };
            if (cur.Code == null || cur.IsEuro) return cur;

            DateTime? day = d.CurrencyRateDate ?? AiAccParse.Date(d.RawDocDate);
            if (day == null) return cur;
            cur.Day = day.Value.Date;

            if (cur.Code == Currencies.Lev)
            {
                // fixed by law — no table needed
                cur.PerEuro = Currencies.LevaPerEuro;
                cur.Published = cur.Day;
            }
            else if (Currencies.IsCode(cur.Code))
            {
                var rate = store.Find(cur.Code, cur.Day.Value);
                if (rate != null)
                {
                    cur.PerEuro = rate.PerEuro;
                    cur.Published = rate.Published;
                }
            }

            if (cur.PerEuro.HasValue)
                cur.Amount = Math.Round(d.SumTotal * cur.PerEuro.Value, 2, MidpointRounding.AwayFromZero);
            return cur;
        }

        // The problems of a document not in euro: the lines disagree, the code
        // is not a currency, no date, or no rate for the day.
        private static void Report(AiAccountingDocument d, AiAccountingCurrency c, RateStore store,
                                   ref HashSet<string> everKnown)
        {
            if (c.Code == null)
            {
                PaintCurrencyCells(d, "Редовете на документа са в различни валути (кол. T) — "
                                     + "„Вид Клиент“ изисква една валута за документ.");
                return;
            }
            if (c.Code != Currencies.Lev && !Currencies.IsCode(c.Code))
            {
                PaintCurrencyCells(d, "Непозната валута „" + c.Raw + "“ (кол. T) — очаква се код от три латински букви, "
                                     + "например USD.");
                return;
            }
            if (c.Day == null)
            {
                d.AddIssue(DocIssue("Няма дата на документа (кол. E) — курсът на " + c.Code + " не може да се определи."));
                return;
            }
            if (c.PerEuro == null)
                d.AddIssue(DocIssue(NoRateText(c, store, ref everKnown)));
        }

        private static void PaintCurrencyCells(AiAccountingDocument d, string message)
        {
            foreach (var line in d.Lines)
            {
                if (AiAccParse.Norm(line.Currency) == null) continue;
                d.AddIssue(new AiAccountingIssue
                {
                    Type = AiIssueType.CurrencyProblem,
                    SourceRow = line.SourceRow,
                    Column = AiAccountingColumns.Currency,
                    Field = Field,
                    Message = message,
                });
            }
        }

        private static AiAccountingIssue DocIssue(string message)
        {
            return new AiAccountingIssue
            {
                Type = AiIssueType.CurrencyProblem,
                SourceRow = 0,
                Column = -1,
                Field = Field,
                Message = message,
            };
        }

        // "Няма курс на GBP към 03.01.2025 (изтеглените курсове започват от
        // 01.01.2026) — …": why, so the user knows whether another day helps
        // or the administrator has to download.
        private static string NoRateText(AiAccountingCurrency c, RateStore store, ref HashSet<string> everKnown)
        {
            DateTime day = c.Day.Value;
            DateTime? first = store.FirstDay(), last = store.LastDay();
            string why;
            if (first == null)
                why = "курсовете още не са изтеглени — Администрация → Валутни курсове";
            else if (day < first.Value)
                why = "изтеглените курсове започват от " + Date(first.Value);
            else if (day > last.Value)
                why = "последният изтеглен ден е " + Date(last.Value);
            else if (!store.Knows(day))
                why = "денят не е изтеглен — Администрация → Валутни курсове";
            else
            {
                if (everKnown == null)
                    everKnown = new HashSet<string>(store.CurrencyList().Select(p => p.Key), StringComparer.Ordinal);
                why = everKnown.Contains(c.Code) ? "валутата липсва в таблицата за този ден" : "валутата я няма в таблиците с курсове";
            }
            return "Няма курс на " + c.Code + " към " + Date(day) + " (" + why + ") — изберете друга дата с «Курс към дата…».";
        }

        // ----- what the launcher shows -----

        // A document the option books in another currency (or whose lines
        // disagree, which is a problem).
        public static bool IsForeign(AiAccountingDocument d)
        {
            return d.Currency != null && !d.Currency.IsEuro;
        }

        // The grid's currency columns and «Курс към дата…»: only with the option
        // on and a document in another currency in the file.
        public static bool Shown(AiAccountingBatch b)
        {
            return b != null && b.ClientCurrency && b.Documents.Any(IsForeign);
        }

        // How many documents are in another currency, and which ("GBP, USD").
        public static int Count(AiAccountingBatch b, out string codes)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            int n = 0;
            foreach (var d in b.Documents)
            {
                if (!IsForeign(d)) continue;
                n++;
                if (d.Currency.Code != null) set.Add(d.Currency.Code);
            }
            codes = string.Join(", ", set);
            return n;
        }

        public static bool HasProblem(AiAccountingDocument d)
        {
            return d.ValidationIssues.Any(i => i.Type == AiIssueType.CurrencyProblem);
        }

        // „Курс към дата…": the day for the given documents (positions), or —
        // with none given — for every document in another currency; null =
        // back to the document date. Documents in euro are left alone. Returns
        // how many took the day. The caller re-validates.
        public static int SetDay(AiAccountingBatch b, IEnumerable<int> positions, DateTime? day)
        {
            var targets = positions == null
                ? b.Documents.Where(IsForeign).ToList()
                : positions.Distinct().Where(p => p >= 0 && p < b.Documents.Count)
                           .Select(p => b.Documents[p]).Where(IsForeign).ToList();
            foreach (var d in targets) d.CurrencyRateDate = day?.Date;
            return targets.Count;
        }

        public static string Date(DateTime day)
        {
            return day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }

        // The rate as the tables print it: four decimals at least, up to ten.
        public static string Rate(decimal perEuro)
        {
            return perEuro.ToString("0.0000######", Formats.BG);
        }
    }
}
