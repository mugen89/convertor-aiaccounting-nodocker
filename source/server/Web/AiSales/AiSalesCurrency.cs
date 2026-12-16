using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.Web.AiCommon;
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

        private const string Option = "Вид Клиент";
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

            HashSet<string> everKnown = null;
            foreach (var d in batch.Documents)
            {
                var c = Resolve(d);
                d.Currency = c;
                if (c.IsEuro) continue;
                bool inCells;
                string problem = AiCurrencyRates.Problem(c, Option, ref everKnown, out inCells);
                if (problem != null) Report(d, problem, inCells);
            }
        }

        // The document's currency, the day and rate it takes, the amount in it.
        private static AiAccountingCurrency Resolve(AiAccountingDocument d)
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
            AiCurrencyRates.Find(cur, day.Value);

            if (cur.PerEuro.HasValue)
                cur.Amount = Math.Round(d.SumTotal * cur.PerEuro.Value, 2, MidpointRounding.AwayFromZero);
            return cur;
        }

        // A problem of the cells goes on each line's col T, the rest on the
        // document.
        private static void Report(AiAccountingDocument d, string message, bool inCells)
        {
            if (!inCells)
            {
                d.AddIssue(new AiAccountingIssue
                {
                    Type = AiIssueType.CurrencyProblem,
                    SourceRow = 0,
                    Column = -1,
                    Field = Field,
                    Message = message,
                });
                return;
            }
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
    }
}
