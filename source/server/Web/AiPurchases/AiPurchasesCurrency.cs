using System;
using System.Collections.Generic;
using System.Linq;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.AiAccounting.Purchases;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.Rates;

namespace SchetiSalesConvertor.Web.AiPurchases
{
    // „Счетоводство Плюс - Разходи" — the documents in another currency
    // (2026-12-15, with „Вид Доставчик" — the quantities and currencies of
    // „Чуждестранни разходи" on this lane too).
    //
    // The foreign export has both amounts of a document: the one in its currency
    // (col Z) and „Обща сума евро" (col AI). The ordinary export has only the
    // first — V, X, Y and the VAT credit's AB–AF are in the currency of col T —
    // and until now the lane wrote them as they are, so an invoice for 4200
    // dollars was booked as 4200 euro. Now they are divided by the rate for the
    // document date (or the day picked with «Курс към дата…») from the
    // installation's rates, as AI Accounting does for its own „Обща сума евро";
    // the writer does the arithmetic (AiPurchaseEuroDocument), here is which
    // documents and by which rate.
    //
    // It does not depend on „Вид Доставчик": the books are in euro whatever the
    // switch says. The switch and its choice decide what goes beside the euro
    // amount on the payable, as on the foreign lane.
    internal static class AiPurchasesCurrency
    {
        // The books are in euro from this day on; before it they were in leva.
        private static readonly DateTime EuroBooks = new DateTime(2026, 1, 1);

        // Every validation of the ordinary lane goes through here: the engine's
        // Validate drops what this adds, so the two always run together.
        public static void Apply(AiPurchaseBatch b)
        {
            if (b == null || b.ForeignLayout) return;
            HashSet<string> everKnown = null;
            foreach (var d in b.Documents)
            {
                d.Conversion = Resolve(d, b.AccountingDateEqualsDocDate);
                if (!IsForeign(d)) continue;

                bool inCells = false;
                string problem = d.Conversion.LevaBooks
                    ? PostedInLeva(d.Conversion, b.AccountingDateEqualsDocDate)
                    : AiCurrencyRates.Problem(d.Conversion, null, ref everKnown, out inCells);
                if (problem != null)
                {
                    d.AddIssue(problem);
                    d.CurrencyCellsWrong = inCells;
                }
                else if (d.EmitRow3 && !new AiPurchaseEuroDocument(d).SplitAddsUp)
                    d.AddIssue("Сумите за данъчен кредит (кол. AB–AF) не се събират до общата сума (кол. Y) — не е ясно дали са във "
                               + "валутата на документа (" + d.Conversion.Code + "), затова не могат да се превърнат в евро.");
            }
        }

        // Dollars in the books of 2025: the euro by the rate would stand among
        // leva, so it is not worked out. (No such document has been seen: the
        // ones posted in 2025 are in leva.)
        private static string PostedInLeva(AiAccountingCurrency c, bool postedOnDocDate)
        {
            return "Счетоводната дата е преди 01.01.2026, когато счетоводството беше в лева — сумите в " + c.Code
                 + " не могат да се запишат в евро. "
                 + (postedOnDocDate ? "Изключете „Сч. дата = дата на документа“" : "Поправете данъчния период (кол. H)")
                 + " или въведете сумите в лева, с валута BGN (кол. T).";
        }

        // The document's currency, the rate it takes and its total in it.
        private static AiAccountingCurrency Resolve(AiPurchaseDocument d, bool postedOnDocDate)
        {
            string code = null, raw = null;
            bool mixed = false;
            // a line without amounts says nothing about their currency
            IEnumerable<AiPurchaseLine> lines = d.Lines.Where(l => l.IsValueRow).ToList();
            if (!lines.Any()) lines = d.Lines;
            foreach (var line in lines)
            {
                string cell = AiAccParse.Norm(line.Currency); // the OCR writes "-" for nothing
                string c = cell == null ? Currencies.Euro : Currencies.Normalise(cell);
                if (code == null) { code = c; raw = cell; }
                else if (!string.Equals(code, c, StringComparison.Ordinal)) mixed = true;
            }

            var cur = new AiAccountingCurrency { Code = mixed ? null : (code ?? Currencies.Euro), Raw = raw };
            if (cur.Code == null || cur.IsEuro) return cur;

            // the books it goes into; without a date the writer leaves a document
            // out, so one in leva stays as it is and any other is a problem
            DateTime? own = AiAccParse.Date(d.RawDocDate);
            DateTime? posted = own == null || postedOnDocDate ? own : AiAccParse.ResolveAccountingDate(own.Value, d.TaxPeriod).Date;
            bool known = cur.Code == Currencies.Lev || Currencies.IsCode(cur.Code);
            cur.LevaBooks = posted != null ? known && posted.Value < EuroBooks : cur.Code == Currencies.Lev;
            if (cur.OldLeva) return cur;

            decimal total = Math.Round(d.SumGross, 2, MidpointRounding.AwayFromZero);
            if (total != 0m) cur.Amount = total;

            DateTime? day = d.RateDate ?? own;
            if (day != null && !cur.LevaBooks) AiCurrencyRates.Find(cur, day.Value);
            return cur;
        }

        // ----- what the launcher shows -----

        // A document whose amounts are not the books' own (or whose lines
        // disagree, which is a problem).
        public static bool IsForeign(AiPurchaseDocument d)
        {
            return d.Conversion != null && !d.Conversion.IsEuro && !d.Conversion.OldLeva;
        }

        // The grid's currency columns and «Курс към дата…».
        public static bool Shown(AiPurchaseBatch b)
        {
            return b != null && b.Documents.Any(IsForeign);
        }

        // How many documents are in another currency, and which ("GBP, USD").
        public static int Count(AiPurchaseBatch b, out string codes)
        {
            var foreign = b.Documents.Where(IsForeign).ToList();
            codes = string.Join(", ", foreign.Select(d => d.Conversion.Code).Where(c => c != null)
                                             .Distinct().OrderBy(c => c, StringComparer.Ordinal));
            return foreign.Count;
        }

        // The amounts as the file books them: in euro for a document in another
        // currency, null while that is not possible (a problem), else the
        // export's own.
        public static (decimal? Net, decimal? Tax, decimal? Gross) Booked(AiPurchaseDocument d)
        {
            if (!IsForeign(d)) return (d.SumNet, d.SumTax, d.SumGross);
            if (d.Conversion.PerEuro == null) return (null, null, null);
            var euro = new AiPurchaseEuroDocument(d);
            return (euro.SumNet, euro.SumTax, euro.SumGross);
        }

        // «Курс към дата…»: the day for the given documents (positions), or —
        // with none given — for every document in another currency; null = back
        // to the document date. The others are left alone. Returns how many took
        // the day. The caller re-validates.
        public static int SetDay(AiPurchaseBatch b, IEnumerable<int> positions, DateTime? day)
        {
            var targets = (positions == null
                    ? b.Documents
                    : positions.Distinct().Where(p => p >= 0 && p < b.Documents.Count).Select(p => b.Documents[p]))
                .Where(IsForeign).ToList();
            foreach (var d in targets) d.RateDate = day;
            return targets.Count;
        }
    }
}
