using System;

namespace SchetiSalesConvertor.AiAccounting
{
    // One document's currency as the web lane worked it out after the last
    // validation, for the two exports that have only one of the two amounts:
    //
    //   „Приходи" (2026-12-06, „Вид Клиент" — Web/AiSales/AiSalesCurrency): the
    //   amounts in the file are euro (col Y); the currency only adds the amount
    //   in it on the receivable. The engine reads nothing here but Amount
    //   (AiAccountingOutput.BuildRow2).
    //
    //   „Разходи" (2026-12-15 — Web/AiPurchases/AiPurchasesCurrency): the
    //   amounts in the file are in the invoice's currency; the euro ones are
    //   missing. The engine divides by PerEuro and puts Amount on the payable
    //   (Purchases/AiPurchaseEuroDocument).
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

        // The document's total in the currency, to the cent — what the file puts
        // in the partner account's quantity slot. „Приходи": Σ col Y × PerEuro,
        // null for a document in euro or without a rate. „Разходи": Σ col Y as
        // the file has it, null for a document in the books' currency, with
        // different currencies or with a total of zero.
        public decimal? Amount { get; set; }

        // „Разходи" only: the document is posted before 2026, when the books were
        // in leva. One in leva is then in the books' own currency, like euro
        // since (OldLeva); one in a third currency cannot go into them by the
        // euro rate, which is a problem (Web/AiPurchases/AiPurchasesCurrency).
        public bool LevaBooks { get; set; }

        public bool OldLeva => LevaBooks && Code == "BGN";

        public bool IsEuro => Code == "EUR";
    }
}
