using System;
using System.Globalization;

namespace SchetiSalesConvertor.AiAccounting
{
    // Result of deriving a document's accounting (posting) date from its tax
    // period (col H). See AiAccParse.ResolveAccountingDate for the rules.
    internal sealed class AccountingDate
    {
        public DateTime Date;         // the date to emit
        public bool HasPeriod;        // col H parsed to a real mm.yyyy period
        public bool MonthViolation;   // doc month is later than the period → cannot honour
    }

    // Shared normalization/parsing helpers for the AI Accounting import.
    //
    // The OCR uses "-" as its empty/not-applicable sentinel, so every raw
    // value passes through Norm() before it is treated as data. All numeric
    // and date parsing goes through CoreParser (Excel serial dates,
    // parenthesized negatives, multi-locale, BG month names) — never
    // decimal.Parse / DateTime.Parse directly.
    internal static class AiAccParse
    {
        // "-" and whitespace collapse to null; everything else trims through.
        //
        // The pipe "|" is the BMScety field separator and must NEVER reach a value
        // that could be emitted to the .txt. Norm is the single gate every output
        // and display string passes through — directly in AiAccountingOutput, or at
        // AiAccountingRowMapper.FoldInto for the account / operation fields — so
        // stripping "|" here makes a stray pipe (from source data OR a fix-form
        // edit) structurally unable to reach the file. (The splitter copies the
        // source xlsx, not via Norm, so its output is unaffected.) Per-field
        // PipeSafe in the generator stays as a second layer.
        public static string Norm(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string t = raw.Trim();
            if (t == "-") return null;
            if (t.IndexOf('|') >= 0) t = t.Replace("|", "");
            return t.Length == 0 ? null : t;
        }

        public static decimal? Dec(string raw)
        {
            string t = Norm(raw);
            if (t == null) return null;
            return CoreParser.SecureDecimal(t);
        }

        public static DateTime? Date(string raw)
        {
            string t = Norm(raw);
            if (t == null) return null;
            return CoreParser.SecureDate(t);
        }

        // Parse a tax period "mm.yyyy" (col H, Данъчен Период на Експорта) into
        // the FIRST day of that month. This deliberately does NOT go through
        // CoreParser.SecureDate: "06.2026" would be misread as an Excel serial
        // number (double 6.2026 → Jan 1900). The OCR emits mm.yyyy, so we parse
        // that shape explicitly; a full dd.mm.yyyy value (3 parts) falls back to
        // Date(). Returns null when the value is missing or not a recognisable
        // period.
        public static DateTime? TaxPeriodStart(string raw)
        {
            string t = Norm(raw);
            if (t == null) return null;

            string[] parts = t.Split('.', '/', '-');
            if (parts.Length == 3) return Date(t); // already a full date

            if (parts.Length != 2) return null;

            int m, y;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return null;
            if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y)) return null;
            if (m < 1 || m > 12) return null;
            if (y < 100) y += 2000;
            if (y < 1900 || y > 9999) return null;

            try { return new DateTime(y, m, 1); }
            catch { return null; }
        }

        // Derive the accounting (posting) date from the document date and the tax
        // period (col H). Business rules (see Ai_Accounting.md):
        //   • The accounting date defaults to the FIRST day of the tax-period
        //     month (01.mm.yyyy).
        //   • It may never be BEFORE the document date, but its MONTH must stay
        //     the tax-period month:
        //       – doc on/before the 1st of the period month → 01.mm.yyyy;
        //       – doc later in the SAME month → bump the day up to the doc date
        //         (month unchanged);
        //       – doc in a LATER month/year than the period → MonthViolation: the
        //         date cannot be made >= the doc date without leaving the period
        //         month, so we emit the doc date defensively and flag it.
        //   • If col H is missing/unparseable, fall back to the document date.
        public static AccountingDate ResolveAccountingDate(DateTime docDate, string taxPeriod)
        {
            DateTime? start = TaxPeriodStart(taxPeriod);
            if (start == null)
                return new AccountingDate { Date = docDate, HasPeriod = false };

            DateTime s = start.Value;
            if (docDate <= s)
                return new AccountingDate { Date = s, HasPeriod = true };

            if (docDate.Year == s.Year && docDate.Month == s.Month)
                return new AccountingDate { Date = docDate, HasPeriod = true };

            return new AccountingDate { Date = docDate, HasPeriod = true, MonthViolation = true };
        }
    }
}
