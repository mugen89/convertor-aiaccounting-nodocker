using System;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // Web, 2026-12-03 — Greek letters in a document № („ΤΔΑ Α 0012" on a Greek
    // supplier's invoice). The import file is Windows-1251, which has no Greek
    // letters: Счетоводство Плюс would get "?" for each, and two documents such
    // as „ΤΔΑ 12" and „ΤΠΥ 12" would arrive as the same number. The letters are
    // what tells such documents apart, so they are not dropped but replaced.
    //
    // The owner's table: each letter becomes the Latin key it sits on in the
    // Greek keyboard layout (Θ → U, Ξ → J, Ψ → C, Ω → V …), except ς → S; lower
    // case becomes upper case Latin. Letters with an accent or a dialytika
    // (ά, ϊ, ΐ …) and the letter variants (ϐ, ϑ, ϲ …) become their letter's Latin.
    //
    // Only document numbers go through here: names keep their letters.
    public static class GreekLetters
    {
        // Α..Ω (U+0391..U+03A9, U+03A2 unassigned) and α..ω (U+03B1..U+03C9,
        // where U+03C2 is ς), by position.
        private const string Letters = "ABGDEZHUIKLMNJOPRSSTYFXCV";

        // The value with its Greek letters in Latin. The same string instance
        // when there is nothing to replace (null and "" included).
        public static string ToLatin(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;

            int i = 0;
            while (i < value.Length && !IsGreekBlock(value[i])) i++;
            if (i == value.Length) return value;

            var sb = new StringBuilder(value.Length);
            sb.Append(value, 0, i);
            bool changed = false, afterLetter = false;
            for (; i < value.Length; i++)
            {
                char c = value[i];
                // An accent typed as a separate mark after the letter (α + ́ ).
                if (afterLetter && IsCombiningMark(c)) { changed = true; continue; }

                char latin = LatinOf(c);
                if (latin != '\0')
                {
                    sb.Append(latin);
                    changed = true;
                    afterLetter = true;
                }
                else
                {
                    sb.Append(c);
                    afterLetter = false;
                }
            }
            return changed ? sb.ToString() : value;
        }

        // The same, and the value as given when something was replaced (else null)
        // — what the interface shows as the original.
        public static string ToLatin(string value, out string original)
        {
            string latin = ToLatin(value);
            original = ReferenceEquals(latin, value) ? null : value;
            return latin;
        }

        private static bool IsGreekBlock(char c)
        {
            return (c >= 'Ͱ' && c <= 'Ͽ') || (c >= 'ἀ' && c <= '῿');
        }

        private static bool IsCombiningMark(char c)
        {
            return c >= '̀' && c <= 'ͯ';
        }

        // '\0' = not a Greek letter (left as it is).
        private static char LatinOf(char c)
        {
            if (c >= 'Α' && c <= 'Ω') return c == '΢' ? '\0' : Letters[c - 'Α'];
            if (c >= 'α' && c <= 'ω') return Letters[c - 'α'];
            switch (c)
            {
                // with tonos / dialytika
                case 'Ά': case 'ά': return 'A';                       // Ά ά
                case 'Έ': case 'έ': return 'E';                       // Έ έ
                case 'Ή': case 'ή': return 'H';                       // Ή ή
                case 'Ί': case 'ί': case 'Ϊ': case 'ϊ':
                case 'ΐ': return 'I';                                      // Ί ί Ϊ ϊ ΐ
                case 'Ό': case 'ό': return 'O';                       // Ό ό
                case 'Ύ': case 'ύ': case 'Ϋ': case 'ϋ':
                case 'ΰ': return 'Y';                                      // Ύ ύ Ϋ ϋ ΰ
                case 'Ώ': case 'ώ': return 'V';                       // Ώ ώ
                // letter variants
                case 'ϐ': return 'B';                                      // ϐ
                case 'ϑ': case 'ϴ': return 'U';                       // ϑ ϴ
                case 'ϒ': case 'ϓ': case 'ϔ': return 'Y';        // ϒ ϓ ϔ
                case 'ϕ': return 'F';                                      // ϕ
                case 'ϖ': return 'P';                                      // ϖ
                case 'ϰ': return 'K';                                      // ϰ
                case 'ϱ': return 'R';                                      // ϱ
                case 'ϲ': case 'Ϲ': return 'S';                       // ϲ Ϲ
                case 'ϵ': return 'E';                                      // ϵ
            }
            return c >= 'ἀ' && c <= '῿' ? Polytonic(c) : '\0';
        }

        // Greek Extended (the polytonic letters): the letter under its marks.
        private static char Polytonic(char c)
        {
            try
            {
                string d = c.ToString().Normalize(NormalizationForm.FormD);
                if (d.Length > 0 && d[0] < 'ἀ') return LatinOf(d[0]);
            }
            catch (Exception)
            {
                // no normalisation data on the host: the character stays as it is
            }
            return '\0';
        }
    }
}
