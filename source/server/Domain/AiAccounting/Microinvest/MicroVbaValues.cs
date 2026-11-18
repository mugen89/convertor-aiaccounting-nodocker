using System;
using System.Globalization;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // Casing rules used for the Cyrillic lookups. Pinned so the enum mapping
    // behaves the same on a machine that is not set to a BG locale.
    internal static class Localisation
    {
        public static readonly CultureInfo Bulgarian = CultureInfo.GetCultureInfo("bg-BG");
    }

    // Port of the reusable helpers from the VBA `Utils` module of
    // MicroinvestBuild.xlsm. Behaviour is kept deliberately close to the
    // original so a converted file can be diffed against the old workbook.
    //
    // NOTE: this lane deliberately does NOT use CoreParser — the Microinvest
    // pipeline has to reproduce the VBA's own SecureDate/SecureDbl quirks
    // (including which rows FAIL to parse, which is how the header/spacer rows
    // drop out). See Output_types.md.
    public static class VbaValues
    {
        // VBA `GetMonthBoundary`.
        public static DateTime GetMonthBoundary(DateTime input, bool returnFirstDay)
        {
            return returnFirstDay
                ? new DateTime(input.Year, input.Month, 1)
                : new DateTime(input.Year, input.Month, DateTime.DaysInMonth(input.Year, input.Month));
        }

        // VBA `SecureDate` with DateType_Default (dd-mm-yyyy). Returns null
        // where the original returned Null; the callers that assigned into a
        // Date field raised error 94 there — see RequireDate.
        public static DateTime? SecureDate(object value)
        {
            if (value == null) return null;

            // A real date/serial coming straight out of the sheet needs no parsing.
            if (value is DateTime) return (DateTime)value;

            if (IsNumeric(value))
                return FromExcelSerial(Convert.ToDouble(value, CultureInfo.InvariantCulture));

            string str = value.ToString() ?? string.Empty;

            // The VBA original also treated a numeric-looking *string* as an
            // Excel serial. That is what let the column-number row of the source
            // sheet parse as a document ("01." & 7 -> "01.7" -> serial 1.7), so
            // only real numeric cells take the serial path here.

            // Strip any time portion — keep the first token before a space.
            string dateOnly = str.Trim().Split(' ')[0];

            char delimiter;
            if (dateOnly.IndexOf('/') >= 0) delimiter = '/';
            else if (dateOnly.IndexOf('-') >= 0) delimiter = '-';
            else if (dateOnly.IndexOf('.') >= 0) delimiter = '.';
            else return null;

            string[] parts = dateOnly.Split(delimiter);
            if (parts.Length < 3) return null;

            bool fullYear = parts[0].Length > 2 || parts[1].Length > 2 || parts[2].Length > 2;

            int day, month, year;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out day) ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out month) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out year))
            {
                return null;
            }

            if (!fullYear) year += 2000;

            try
            {
                return new DateTime(year, month, day);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        private static DateTime? FromExcelSerial(double serial)
        {
            // The original guarded the usable Excel range as 1 <= d < 60000.
            if (serial < 1 || serial >= 60000) return null;
            try
            {
                return DateTime.FromOADate(serial);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // SecureDate that throws where the VBA original raised a runtime error
        // by assigning Null into a Date field. This is what makes the header /
        // spacer rows of the source sheet fall out of the parse.
        public static DateTime RequireDate(object value)
        {
            DateTime? parsed = SecureDate(value);
            if (parsed == null)
                throw new VbaConversionException("Невалидна дата — стойността «" + value + "» не е дата.");
            return parsed.Value;
        }

        // VBA `SecureDbl`.
        public static double SecureDbl(object value)
        {
            if (value == null) return 0d;

            // Numeric cells never needed the string round-trip; going direct
            // also avoids the original's mangling of scientific notation.
            if (value is double) return Normalise((double)value);
            if (IsNumeric(value)) return Normalise(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            if (value is bool) return ((bool)value) ? -1d : 0d;

            bool negative;
            string text = CleanNumericString(value.ToString() ?? string.Empty, out negative);
            text = text.Replace(" ", string.Empty).Replace("'", string.Empty);

            int posDot = text.LastIndexOf('.');
            int posComma = text.LastIndexOf(',');

            if (posDot >= 0 && posComma >= 0)
            {
                // The right-most of the two is the decimal mark; the other groups thousands.
                if (posDot > posComma)
                    text = text.Replace(",", string.Empty);
                else
                    text = text.Replace(".", string.Empty).Replace(',', '.');
            }
            else if (posComma >= 0)
            {
                text = text.Replace(',', '.');
            }

            double result;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
            {
                // VBA fell back to Val(), which reads the longest valid numeric
                // prefix and ignores whatever follows. "4.79 лв." leaves "4.79."
                // after the character filter, and Val() still yields 4.79.
                result = ValPrefix(text);
            }

            if (negative) result = -result;
            return Normalise(result);
        }

        // VBA `Val` — the leading numeric run, or 0.
        private static double ValPrefix(string text)
        {
            int length = 0;
            bool seenDot = false;

            while (length < text.Length)
            {
                char ch = text[length];

                if (ch >= '0' && ch <= '9')
                {
                    length++;
                }
                else if (ch == '.' && !seenDot)
                {
                    seenDot = true;
                    length++;
                }
                else
                {
                    break;
                }
            }

            double v;
            if (length > 0 && double.TryParse(text.Substring(0, length), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out v))
                return v;

            return 0d;
        }

        private static double Normalise(double v) { return v == 0d ? 0d : v; } // collapses -0

        private static bool IsNumeric(object value)
        {
            return value is double || value is float || value is int || value is long ||
                   value is decimal || value is short || value is byte;
        }

        // VBA `CleanNumericString`.
        private static string CleanNumericString(string s, out bool isNegative)
        {
            s = s.Trim();
            s = s.Replace('−', '-')  // Unicode minus
                 .Replace('’', '\'') // right single quote
                 .Replace(' ', ' ')  // NBSP
                 .Replace(' ', ' ')  // narrow NBSP
                 .Replace(' ', ' '); // figure space

            var kept = new StringBuilder(s.Length);
            bool hasOpenParen = false;
            bool hasCloseParen = false;

            foreach (char ch in s)
            {
                if ((ch >= '0' && ch <= '9') || ch == '.' || ch == ',' || ch == '\'' ||
                    ch == ' ' || ch == '+' || ch == '-')
                {
                    kept.Append(ch);
                }
                else if (ch == '(') hasOpenParen = true;
                else if (ch == ')') hasCloseParen = true;
                // letters, currency symbols and the like are dropped
            }

            string o = kept.ToString();
            isNegative = hasOpenParen && hasCloseParen;
            if (o.IndexOf('-') >= 0) isNegative = true;

            return o.Replace("-", string.Empty).Replace("+", string.Empty);
        }

        // VBA `CLng` — banker's rounding, and a hard failure on non-numeric
        // input (which is what dropped the title rows during parsing).
        public static long RequireLong(object value)
        {
            if (value == null)
                throw new VbaConversionException("Несъвместим тип — празна клетка не е число.");

            if (value is double)
                return (long)Math.Round((double)value, MidpointRounding.ToEven);

            if (IsNumeric(value))
                return (long)Math.Round(Convert.ToDouble(value, CultureInfo.InvariantCulture),
                    MidpointRounding.ToEven);

            string text = (value.ToString() ?? string.Empty).Trim();
            if (text.Length == 0)
                throw new VbaConversionException("Несъвместим тип — празна клетка не е число.");

            double parsed;
            if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed) ||
                double.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out parsed))
                return (long)Math.Round(parsed, MidpointRounding.ToEven);

            throw new VbaConversionException("Несъвместим тип — «" + text + "» не е число.");
        }

        // VBA `CStr` over a cell value, trimmed of the trailing ".0" that Excel
        // numerics would otherwise pick up.
        public static string CellText(object value)
        {
            if (value == null) return string.Empty;
            if (value is string) return (string)value;
            if (value is bool) return ((bool)value) ? "True" : "False";
            if (value is DateTime) return ((DateTime)value).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            if (IsNumeric(value))
                return Convert.ToDouble(value, CultureInfo.InvariantCulture)
                    .ToString("0.##############", CultureInfo.InvariantCulture);
            return value.ToString() ?? string.Empty;
        }

        // VBA `Cast_Micro_Format` — CStr of a Double with the decimal mark
        // forced to a dot, whatever the machine locale is.
        public static string CastMicroFormat(double v)
        {
            return v.ToString("0.##############", CultureInfo.InvariantCulture);
        }

        // VBA `MicroDate`.
        public static string MicroDate(DateTime v)
        {
            return v.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    // Raised where the VBA original relied on `On Error GoTo` to skip a row.
    public sealed class VbaConversionException : Exception
    {
        public VbaConversionException(string message) : base(message) { }
    }
}
