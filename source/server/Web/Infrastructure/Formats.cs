using System;
using System.Globalization;
using System.Text;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // Display formatting shared by every grid DTO, plus the output-file
    // encoding. The engine formats the FILE itself (bg-BG, "0.##"); these are
    // only what the browser shows in a cell.
    public static class Formats
    {
        public static readonly CultureInfo BG = CultureInfo.GetCultureInfo("bg-BG");

        // BMScety needs ANSI Windows-1251 — UTF-8 turns every Cyrillic name into
        // mojibake on the importing side.
        public static Encoding Cp1251
        {
            get { return Encoding.GetEncoding(1251); }
        }

        public static string Date(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";
        }

        public static string IsoDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        }

        public static DateTime? ParseIsoDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            DateTime d;
            if (DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return d.Date;
            return null;
        }

        // Sort key for a date: yyyymmdd as a number, null for blank.
        public static double? DateKey(DateTime? d)
        {
            if (!d.HasValue) return null;
            return d.Value.Year * 10000 + d.Value.Month * 100 + d.Value.Day;
        }

        public static string Number(decimal? v, string format)
        {
            if (!v.HasValue) return "";
            return string.IsNullOrEmpty(format) ? v.Value.ToString(BG) : v.Value.ToString(format, BG);
        }

        public static string Money(decimal v)
        {
            return v.ToString("N2", BG);
        }

        public static string Hex(int r, int g, int b)
        {
            return "#" + Clamp(r).ToString("x2") + Clamp(g).ToString("x2") + Clamp(b).ToString("x2");
        }

        public static int Clamp(int v)
        {
            return v < 0 ? 0 : (v > 255 ? 255 : v);
        }

        // "file.txt" with any path pieces and characters a browser download
        // would choke on stripped; extension forced when missing.
        public static string DownloadName(string requested, string fallback, string extension)
        {
            string name = string.IsNullOrWhiteSpace(requested) ? fallback : requested.Trim();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Replace('/', '_').Replace('\\', '_');
            if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
            return name;
        }
    }
}
