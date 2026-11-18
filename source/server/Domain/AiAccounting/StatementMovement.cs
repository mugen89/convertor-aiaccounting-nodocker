using System.Globalization;

namespace SchetiSalesConvertor.AiAccounting
{
    public enum AccountSide { Debit, Credit }

    // One financial-movement "block" on a BMScety Row 2 (accounting entry).
    //
    // Wire layout of a block: account|subaccount|pnomer|amount|quantity, with a
    // single-letter side prefix on the account ("D" = Debit, "K" = Kredit).
    //
    // A statement is an ordered list of these: the DEBIT side is always first,
    // followed by one or more CREDIT blocks (sales) — or the mirror for
    // purchases (1 credit vs many debits). The invariant is
    // Sum(credits) − Sum(debits) = 0. Modelling each block explicitly keeps the
    // generator honest and makes the multi-credit analytic build straightforward.
    public class StatementMovement
    {
        public AccountSide Side { get; set; }

        public string Account { get; set; }      // GL code, no prefix
        public string SubAccount { get; set; }   // analytic / partida, may be empty
        public string Pnomer { get; set; }       // "$" marks a text/alphanumeric partida; else empty
        public decimal? Amount { get; set; }     // sign already applied by the caller
        public string Quantity { get; set; }     // col S (Колич.); credit/goods blocks only, else empty

        public string Prefix => Side == AccountSide.Debit ? "D" : "K";

        // Render the 5 block fields joined by '|'. Strings are pipe-stripped;
        // the amount uses bg-BG "0.##" (zero/null → empty).
        public string Render()
        {
            return Prefix + PipeSafe(Account)
                 + "|" + PipeSafe(SubAccount)
                 + "|" + PipeSafe(Pnomer)
                 + "|" + FormatAmount(Amount)
                 + "|" + PipeSafe(Quantity);
        }

        private static readonly CultureInfo Bg = new CultureInfo("bg-BG");

        public static string FormatAmount(decimal? v)
        {
            if (!v.HasValue || v.Value == 0m) return "";
            return v.Value.ToString("0.##", Bg);
        }

        // Quantity (col S) keeps a little more precision than money (OCR samples
        // carry values like 609.01). Zero/null → empty, same as amounts.
        public static string FormatQuantity(decimal? v)
        {
            if (!v.HasValue || v.Value == 0m) return "";
            return v.Value.ToString("0.###", Bg);
        }

        private static string PipeSafe(string s) => s == null ? "" : s.Replace("|", "");
    }
}
