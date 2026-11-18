using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;



namespace SchetiSalesConvertor
{

    public enum DateFormatType
    {
        Default,   // dd-mm-yyyy
        US,        // mm-dd-yyyy
        YMD,       // yyyy-mm-dd
        Auto
    }





    public static class CoreParser
    {


        public static DateTime? SecureDate(string input, DateFormatType dateType = DateFormatType.Default)
        {
            if (string.IsNullOrWhiteSpace(input))
                return null;

            input = input.Trim();

            // 1. Excel numeric date support
            if (double.TryParse(input, NumberStyles.Any, CultureInfo.InvariantCulture, out double d))
            {
                if (d >= 1 && d < 60000)
                {
                    return DateTime.FromOADate(d);
                }
            }

            DateFormatType marker = dateType == DateFormatType.Auto
                ? AutoDetectDateFormat()
                : dateType;

            // Remove time part
            string dateOnly = input.Split(' ')[0];

            // Detect delimiter
            char delim;
            if (dateOnly.Contains("/")) delim = '/';
            else if (dateOnly.Contains("-")) delim = '-';
            else if (dateOnly.Contains(".")) delim = '.';
            else return null;

            var parts = dateOnly.Split(delim);
            if (parts.Length < 3) return null;

            // Last-ditch BG month-name fallback (dd.MMM.yyyy / dd.MMMM.yyyy).
            // Resolve before the fullYear length check so an alpha month like
            // "април" doesn't trick the year-length heuristic.
            int monthIdx = (marker == DateFormatType.US) ? 0
                         : (marker == DateFormatType.YMD) ? 1
                         : 1;
            int? bgMonth = TryParseBgMonth(parts[monthIdx]);
            if (bgMonth.HasValue)
                parts[monthIdx] = bgMonth.Value.ToString(CultureInfo.InvariantCulture);

            bool fullYear =
                parts[0].Length > 2 ||
                parts[1].Length > 2 ||
                parts[2].Length > 2;

            try
            {
                int dd = 0, mm = 0, yyyy = 0;

                switch (marker)
                {
                    case DateFormatType.Default:
                        dd = int.Parse(parts[0]);
                        mm = int.Parse(parts[1]);
                        yyyy = int.Parse(parts[2]);
                        break;

                    case DateFormatType.US:
                        mm = int.Parse(parts[0]);
                        dd = int.Parse(parts[1]);
                        yyyy = int.Parse(parts[2]);
                        break;

                    case DateFormatType.YMD:
                        yyyy = int.Parse(parts[0]);
                        mm = int.Parse(parts[1]);
                        dd = int.Parse(parts[2]);
                        break;

                    default:
                        return null;
                }

                if (!fullYear)
                    yyyy = 2000 + yyyy;

                return new DateTime(yyyy, mm, dd);
            }
            catch
            {
                return null;
            }
        }


        public static decimal SecureDecimal(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return 0m;

            bool isNegative;
            string t = CleanNumericString(input, out isNegative);

            t = t.Replace(" ", "").Replace("'", "");

            int posDot = t.LastIndexOf('.');
            int posComma = t.LastIndexOf(',');

            if (posDot > -1 && posComma > -1)
            {
                if (posDot > posComma)
                {
                    t = t.Replace(",", "");
                }
                else
                {
                    t = t.Replace(".", "").Replace(",", ".");
                }
            }
            else if (posComma > -1)
            {
                t = t.Replace(",", ".");
            }

            if (!decimal.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal result))
            {
                result = 0m;
            }

            if (isNegative)
                result = -result;

            if (result == -0m)
                result = 0m;

            return result;
        }



        private static string CleanNumericString(string s, out bool isNegative)
        {
            if (s == null) s = "";

            s = s.Trim();

            // Normalize unicode
            s = s.Replace('\u2212', '-'); // minus
            s = s.Replace('\u2019', '\'');
            s = s.Replace('\u00A0', ' ');
            s = s.Replace('\u202F', ' ');
            s = s.Replace('\u2007', ' ');

            var sb = new StringBuilder();

            bool hasOpen = false;
            bool hasClose = false;

            foreach (char ch in s)
            {
                if (char.IsDigit(ch) || ch == '.' || ch == ',' || ch == '\'' || ch == ' ' || ch == '+' || ch == '-')
                {
                    sb.Append(ch);
                }
                else if (ch == '(') hasOpen = true;
                else if (ch == ')') hasClose = true;
            }

            isNegative = (hasOpen && hasClose) || sb.ToString().Contains("-");

            string result = sb.ToString()
                .Replace("-", "")
                .Replace("+", "")
                .Replace("(", "")
                .Replace(")", "");

            return result;
        }


        private static DateFormatType AutoDetectDateFormat()
        {
            var testDate = new DateTime(2025, 1, 31);
            string s = testDate.ToString();

            char delim = s.Contains("/") ? '/' :
                         s.Contains("-") ? '-' :
                         '.';

            var parts = s.Split(' ')[0].Split(delim);

            int p0 = int.Parse(parts[0]);
            int p1 = int.Parse(parts[1]);
            int p2 = int.Parse(parts[2]);

            if (p0 == 1 && p1 == 31) return DateFormatType.Default;
            if (p1 == 1 && p0 == 31) return DateFormatType.US;
            if (p1 == 1 && p2 == 31) return DateFormatType.YMD;

            return DateFormatType.Default;
        }

        private static int? TryParseBgMonth(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;

            var bg = new CultureInfo("bg-BG");
            string lower = s.Trim().ToLower(bg).TrimEnd('.');

            for (int m = 1; m <= 12; m++)
            {
                string full = bg.DateTimeFormat.GetMonthName(m).ToLower(bg).TrimEnd('.');
                string abbr = bg.DateTimeFormat.GetAbbreviatedMonthName(m).ToLower(bg).TrimEnd('.');
                if (lower == full || lower == abbr)
                    return m;
            }
            return null;
        }

        public static string ExtractDigits(string input)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            return Regex.Replace(input, @"\D", "");
        }

        // ===== СЧЕТОВОДНА ПАПКА (folder) =====
        // The folder code is conceptually an integer and that is what 99% of
        // clients use — but at least one client's chart of accounts numbers its
        // folders with a fractional part (2,5). So the value is carried as a
        // decimal end-to-end and only *rendered* as an integer when it has no
        // fractional part. Nothing here forces a decimal onto a whole number.
        public const decimal FolderMin = 0m;
        public const decimal FolderMax = 99m;
        public const int FolderDecimals = 2;

        // Parses folder text typed by the user. Accepts both '.' and ',' as the
        // decimal separator regardless of the machine's locale (an accountant
        // on a bg-BG box types "2,5"; the same person pasting from an English
        // spreadsheet types "2.5" — both must work). Rejects anything outside
        // FolderMin..FolderMax and anything that isn't a plain number.
        // Rounds to FolderDecimals so a stray "2,4999" can't sneak through.
        public static bool TryParseFolder(string raw, out decimal value)
        {
            value = 0m;
            if (raw == null) return false;

            string s = raw.Trim();
            if (s.Length == 0) return false;

            // Normalise both separators to '.' and parse invariantly, so the
            // result never depends on CurrentCulture.
            s = s.Replace(',', '.');

            decimal parsed;
            if (!decimal.TryParse(
                    s,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out parsed))
                return false;

            parsed = Math.Round(parsed, FolderDecimals, MidpointRounding.AwayFromZero);
            if (parsed < FolderMin || parsed > FolderMax) return false;

            value = parsed;
            return true;
        }

        // Display form for the folder: "5" for a whole number, "2,5" for a
        // fractional one. `culture` decides the separator — pass CurrentCulture
        // for on-screen fields, the BG culture for the output file (which is
        // where OutputGenerator formats it, to stay consistent with the amount
        // columns).
        public static string FormatFolder(decimal value, CultureInfo culture = null)
        {
            return value.ToString("0.##", culture ?? CultureInfo.CurrentCulture);
        }





    }





}

