using System;
using System.Data;
using System.Globalization;

namespace SchetiSalesConvertor
{
    // Shared cell helpers for the three "Други формати" parsers (Matra,
    // Беикъри, Елимар). The older importers each carry their own private
    // SafeCell copy; these three additionally need numeric-id normalisation,
    // which is worth sharing rather than triplicating.
    internal static class OthersImportCommon
    {
        // Placeholder identifier the three sources emit for private individuals
        // who are not company representatives. It is NOT a data error — those
        // rows are valid and must be imported (see ExcelElimarImport's header).
        public const string PrivatePersonEik = "999999999999999";

        // Every such row is the same "partner" as far as Счетоводство+ is
        // concerned, so the per-row personal name is replaced with one collective
        // label. Applied at import time, not at output — the user still sees (and
        // can edit) the substituted name in the grid.
        public const string PrivatePersonName = "Физически лица";

        public static bool IsPrivatePersonEik(string eik)
        {
            return eik != null && eik.Trim() == PrivatePersonEik;
        }

        // Counterparty name with the private-individual substitution applied,
        // then de-quoted. Substitution is unconditional when the EIK matches —
        // the source name is a personal name, and collapsing them keeps one
        // partner in Счетоводство+.
        public static string ResolveCounterpartyName(string name, string eik)
        {
            return IsPrivatePersonEik(eik) ? PrivatePersonName : StripQuotes(name);
        }

        // Every double-quote character that shows up in a Bulgarian trade name.
        // The three "Други формати" sources all quote the distinctive part of
        // the name — „Примерна Фирма“ ЕООД, "Друга Фирма" ООД — and the quotes have
        // to come off before the name reaches Счетоводство+.
        //
        // Both the ASCII pair and the typographic ones are listed because the
        // same source file mixes them: Excel's autocorrect rewrites a typed "
        // into „ “, so a name edited by hand and one pasted from an invoice
        // template arrive differently quoted and would otherwise register as
        // two separate partners.
        //
        // SINGLE quotes are deliberately NOT stripped: an apostrophe can be
        // part of a real name (D'Артанян) and removing it would corrupt it.
        private static readonly char[] QuoteChars =
        {
            '"',  // "  QUOTATION MARK
            '“',  // “  LEFT DOUBLE QUOTATION MARK
            '”',  // ”  RIGHT DOUBLE QUOTATION MARK
            '„',  // „  DOUBLE LOW-9 — the Bulgarian opening quote
            '‟',  // ‟  DOUBLE HIGH-REVERSED-9
            '«',  // «  LEFT-POINTING DOUBLE ANGLE
            '»',  // »  RIGHT-POINTING DOUBLE ANGLE
            '″',  // ″  DOUBLE PRIME
            '＂',  // ＂  FULLWIDTH QUOTATION MARK
        };

        // Drops the quote characters and tidies the whitespace they leave
        // behind, so „Примерна Фирма“ ЕООД becomes Примерна Фирма ЕООД.
        //
        // Falls back to the original when stripping would empty the field — a
        // name that is nothing but quotes is a source problem the user should
        // see in the grid, not something to silently blank.
        public static string StripQuotes(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (name.IndexOfAny(QuoteChars) < 0) return name;

            var sb = new System.Text.StringBuilder(name.Length);
            bool lastWasSpace = false;

            foreach (char c in name)
            {
                bool isQuote = false;
                foreach (char q in QuoteChars)
                    if (c == q) { isQuote = true; break; }
                if (isQuote) continue;

                // Removing a quote can leave a double space ("A" "B" -> A  B).
                if (char.IsWhiteSpace(c))
                {
                    if (lastWasSpace) continue;
                    lastWasSpace = true;
                    sb.Append(' ');
                    continue;
                }

                lastWasSpace = false;
                sb.Append(c);
            }

            string result = sb.ToString().Trim();
            return result.Length == 0 ? name : result;
        }

        // A date cell read WITHOUT going through the machine's locale.
        //
        // ExcelDataReader hands back a real DateTime for a formatted date cell,
        // and .ToString() on it would render "7/1/2026" on an en-US machine and
        // "1.07.2026 г." on a bg-BG one. CoreParser.SecureDate can cope with
        // the second but has to GUESS day-vs-month order on the first, so the
        // same file would import differently on two machines. Formatting to an
        // explicit dd.MM.yyyy here removes the guess.
        //
        // Non-date cells (text dates, Excel serials) pass through untouched —
        // SecureDate already handles both.
        public static string NormalizeDate(DataRow row, int index)
        {
            object raw = (row == null || index < 0 || index >= row.ItemArray.Length)
                ? null
                : row[index];

            if (raw == null || raw == DBNull.Value) return null;
            if (raw is DateTime dt) return dt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return CellText.Of(raw);
        }

        // Bounds-guarded cell read. These files have ragged trailing columns,
        // so row[idx] on a short row would throw. Same idiom as
        // ExcelPlusMinus.cs:129.
        public static string SafeCell(DataRow row, int index)
        {
            if (row == null) return null;
            if (index < 0 || index >= row.ItemArray.Length) return null;
            return CellText.Of(row[index]);
        }

        // ExcelDataReader boxes numeric cells as double, so a document number
        // like 100000123 comes back as "100000123" or "100000123.0" depending
        // on the current culture's decimal separator. Both would be wrong in
        // the output file, and the ".0" variant also breaks DocID matching.
        //
        // Only strips a trailing all-zero fraction — a genuinely non-integer
        // value is left alone rather than silently truncated, so a surprise in
        // the source shows up in the grid instead of being hidden.
        public static string NormalizeNumericId(DataRow row, int index)
        {
            object raw = (row == null || index < 0 || index >= row.ItemArray.Length)
                ? null
                : row[index];

            if (raw == null) return null;

            if (raw is double d)
            {
                if (d == System.Math.Floor(d) && !double.IsInfinity(d))
                    return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("G15", CultureInfo.InvariantCulture);
            }

            if (raw is decimal m)
            {
                if (m == decimal.Truncate(m))
                    return ((long)m).ToString(CultureInfo.InvariantCulture);
                return m.ToString(CultureInfo.InvariantCulture);
            }

            string s = CellText.Of(raw)?.Trim();
            if (string.IsNullOrEmpty(s)) return s;

            // A string cell that still looks like "201234567.0" / "201234567,0"
            // (the reader occasionally hands these over pre-stringified).
            int dot = s.LastIndexOfAny(new[] { '.', ',' });
            if (dot > 0 && dot < s.Length - 1)
            {
                string head = s.Substring(0, dot);
                string tail = s.Substring(dot + 1);
                if (IsAllDigits(head) && IsAllZeros(tail))
                    return head;
            }

            return s;
        }

        private static bool IsAllDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }

        private static bool IsAllZeros(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s) if (c != '0') return false;
            return true;
        }
    }
}
