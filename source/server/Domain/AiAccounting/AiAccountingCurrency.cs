using System;

namespace SchetiSalesConvertor.AiAccounting
{
    // „Клиент във валута" (web, 2026-12-06) — one sales document's currency as
    // the web lane worked it out after the last validation
    // (Web/AiSales/AiSalesCurrency). The amounts in the file are euro (col Y);
    // the currency only adds the amount in it on the receivable. The engine
    // reads nothing here but Amount (AiAccountingOutput.BuildRow2).
    public sealed class AiAccountingCurrency
    {
        // Col T of the lines as a code ("GBP"); "EUR" for euro in any spelling
        // or when no currency is stated; null when the lines name different ones.
        public string Code { get; set; }

        // The cell as the file has it, for the messages.
        public string Raw { get; set; }

        // The day the rate is for: the document date, or the day the user picked.
        public DateTime? Day { get; set; }

        // The table the rate comes from (for a Sunday, Friday's); for the lev,
        // fixed by law, Day itself.
        public DateTime? Published { get; set; }

        // Units of the currency for one euro; null when there is no rate.
        public decimal? PerEuro { get; set; }

        // What the file books on the receivable: Σ col Y × PerEuro, to the
        // cent. Null for a document in euro or without a rate.
        public decimal? Amount { get; set; }

        public bool IsEuro => Code == "EUR";
    }
}
