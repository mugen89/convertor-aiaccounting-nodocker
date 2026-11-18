using System;
using System.Text;

namespace SchetiSalesConvertor.Purchases
{
    // Is this counterparty's identifier a BULGARIAN one?
    //
    // ===== Why it matters =====
    // A purchase from a foreign supplier is not booked the way a domestic one
    // is. The invoice itself gets only its accounting entry; the VAT is
    // self-charged and declared through a separate „протокол за самоначисляване
    // на ДДС", which is its own import. So for a foreign counterparty this
    // module emits ONLY Row 1 and Row 2 — no POK, no STTV, no cash settlement —
    // and the diary side is left for the protocol build.
    //
    // ===== The rule =====
    // Bulgarian identifiers, after normalisation (upper-case, everything that is
    // not a letter or digit removed):
    //
    //     [BG] + 9 digits    ЕИК на фирма
    //     [BG] + 10 digits   ЕГН — физическо лице
    //     [BG] + 13 digits   ЕИК на клон / поделение
    //
    // The BG prefix is optional in every case: client files carry the number
    // both ways, and „123456789" and „BG123456789" are the same partner.
    // Anything else is foreign — which is exactly what the real data looks like:
    //
    //     EU123456789 · IE1234567AB · FR12345678901 · EU VAT IE7654321CD
    //     US EIN 12-3456789 · FEIN 98-7654321
    //
    // none of which is all-digits after the prefix, so none is mistaken for a
    // Bulgarian number.
    //
    // ===== Failure direction =====
    // A blank or unreadable identifier is NOT treated as foreign. Suppressing
    // rows is the destructive outcome, so an identifier we cannot judge gets the
    // full domestic treatment and the existing strict validation is what stops
    // it reaching the file at all.
    public static class PurchaseCounterpartyOrigin
    {
        private const string BgPrefix = "BG";

        // Digit counts that make a normalised, all-digit identifier Bulgarian.
        //   9  — ЕИК на фирма
        //   10 — ЕГН (физическо лице)
        //   13 — ЕИК на клон / поделение
        public static readonly int[] BulgarianDigitLengths = { 9, 10, 13 };

        // `vat` is the ДДС №, which is what actually lands in Row 1 and what
        // Счетоводство+ keys partners on, so it decides. `eik` is consulted only
        // when the ДДС № is blank.
        public static bool IsBulgarian(string vat, string eik = null)
        {
            string subject = Normalize(vat) ?? Normalize(eik);

            // Nothing to judge → do NOT call it foreign. See "Failure direction".
            if (subject == null) return true;

            if (subject.StartsWith(BgPrefix, StringComparison.Ordinal))
                subject = subject.Substring(BgPrefix.Length);

            return IsBulgarianDigitRun(subject);
        }

        // The inverse, named for the thing callers actually branch on, so a call
        // site never has to spell out the double negative.
        public static bool IsForeign(string vat, string eik = null)
        {
            return !IsBulgarian(vat, eik);
        }

        private static bool IsBulgarianDigitRun(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;

            foreach (char ch in s)
                if (!char.IsDigit(ch)) return false;

            foreach (int len in BulgarianDigitLengths)
                if (s.Length == len) return true;

            return false;
        }

        // Upper-case, letters and digits only. Same shape as
        // PurchaseSupplierTreatment.Normalize, so "US EIN 12-3456789" and
        // "USEIN123456789" are judged identically and a stray space or dash
        // cannot flip a partner's origin.
        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToUpperInvariant(c));

            return sb.Length == 0 ? null : sb.ToString();
        }
    }
}
