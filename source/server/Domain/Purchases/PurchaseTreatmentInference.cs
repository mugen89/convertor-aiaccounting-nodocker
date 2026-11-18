using System;

namespace SchetiSalesConvertor.Purchases
{
    // Derives a row's ДДС третиране from its amounts.
    //
    // ===== Where this rule comes from =====
    // NOT from the VBA. The VBA never inferred a treatment: it read one as text
    // from column Z and dispatched `ROW_DDS_CASE` on which of five PRE-SPLIT
    // credit-bucket columns an accountant had already filled in
    // (Obj_Inv_Row.Define_Row_DDS_Case). A client convention file in this module
    // has three amount columns — Без ДДС, ДДС, Общо — so that dispatch has
    // nothing to bind to and the rule below replaces it:
    //
    //     ДДС ≈ 0                        → Без данъчен кредит
    //     ДДС ≈ 20% of Без ДДС           → Пълен данъчен кредит
    //     any other non-zero rate        → Частичен данъчен кредит
    //
    // ===== The tolerance is in MONEY, not in percent =====
    // Comparing a computed rate against 0.20 breaks down on small amounts: a
    // 0.03 / 0.01 line reads as 33%, and a half-stotinka rounding on a 2 лв base
    // moves the rate by a quarter of a percent. So the test is
    //
    //     |ДДС − round2(|Без ДДС| × 20%)| ≤ 0.02
    //
    // which is what "minor rounding error" actually means on a document folded
    // from per-item lines: each line rounds at most half a stotinka, and two
    // stotinki absorbs a realistic pile of them without ever swallowing a real
    // rate difference (the smallest interesting one, 20% vs 9%, is 11% of the
    // base — orders of magnitude away).
    //
    // Signs are ignored: a кредитно известие at −100 / −20 is still 20%.
    //
    // ===== What this rule is NOT =====
    // Частичен данъчен кредит is legally about the buyer's чл.73 coefficient,
    // not about an unusual VAT rate on the invoice — a partial-credit purchase
    // normally still shows 20%. So "rate ≠ 20% → частичен" is a HEURISTIC that
    // routes anything unclassifiable into the bucket a human has to look at,
    // not a statement of law. The per-supplier dictionary
    // (PurchaseSupplierTreatment) exists precisely to override it, and it is
    // consulted FIRST — see PurchaseRow.RecalculatePayment.
    public static class PurchaseTreatmentInference
    {
        // Rates that count as "пълен данъчен кредит". Currently 20% only, as
        // specified. NOTE: 9% (настаняване по чл.66, ал.2) is ALSO a full-credit
        // rate and would land in Частичен under this list — add 0.09m here when
        // that is confirmed to be wanted.
        public static readonly decimal[] FullCreditRates = { 0.20m };

        // Money tolerance on the expected tax, in лева. See the class comment.
        public const decimal TaxTolerance = 0.02m;

        // Below this a tax amount is "no ДДС at all" rather than a tiny one —
        // half a stotinka, i.e. anything that rounds to 0,00 in the file.
        public const decimal ZeroThreshold = 0.005m;

        // Treatment ids are the frozen VBA Buyer_Treatment_DDS values, so they
        // are safe to hard-code; labels are per-client renameable and are not.
        public const int IdFullCredit = 1;
        public const int IdNoCredit = 3;
        public const int IdPartialCredit = 4;

        // Returns null when the amounts cannot classify the row at all, so the
        // caller falls through to the client default rather than guessing:
        //   * no net to compute a rate against, but a tax that isn't zero;
        //   * the client has no treatment with the required id (renamed lists
        //     keep their ids, but a hand-edited DB may not).
        public static PurchaseTreatmentDefinition Infer(
            decimal? net, decimal? tax, PurchaseClient client)
        {
            if (client == null) return null;

            int? id = InferId(net, tax);
            return id == null ? null : client.FindTreatmentById(id.Value);
        }

        // The rule itself, decoupled from any client's treatment list.
        //
        // Split out so the ПРОТОКОЛИ lane can offer „автоматично по сумите" as a
        // purchases preset without either duplicating the rule or having to
        // invent a PurchaseClient it does not own — a protocols client has
        // grounds and marker presets, not purchase treatments. Infer() above is
        // now a thin lookup over this, so the two can never drift.
        //
        // Returns null when the amounts cannot classify the row at all:
        // a tax with no base to compute a rate against.
        public static int? InferId(decimal? net, decimal? tax)
        {
            decimal t = Abs(tax ?? 0m);
            decimal n = Abs(net ?? 0m);

            // No ДДС → без данъчен кредит. Deliberately checked BEFORE the
            // zero-net guard: a 0 / 0 row is a legitimately valueless line and
            // belongs in the no-credit bucket, not in the "can't tell" hole.
            if (t < ZeroThreshold) return IdNoCredit;

            // Tax but no base — no rate exists. Not classifiable.
            if (n < ZeroThreshold) return null;

            foreach (var rate in FullCreditRates)
            {
                decimal expected = Math.Round(n * rate, 2, MidpointRounding.AwayFromZero);
                if (Abs(t - expected) <= TaxTolerance) return IdFullCredit;
            }

            return IdPartialCredit;
        }

        // The rate a row actually carries, for the grid tooltip / diagnostics.
        // Null when there is no base to divide by.
        public static decimal? EffectiveRate(decimal? net, decimal? tax)
        {
            decimal n = Abs(net ?? 0m);
            if (n < ZeroThreshold) return null;
            return Abs(tax ?? 0m) / n;
        }

        private static decimal Abs(decimal v) { return v < 0 ? -v : v; }
    }
}
