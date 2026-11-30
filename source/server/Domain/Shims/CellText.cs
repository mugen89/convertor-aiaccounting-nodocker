using System;
using System.Globalization;

namespace SchetiSalesConvertor
{
    // How an Excel cell value becomes text — pinned to the desktop build.
    //
    // The importers turn ExcelDataReader's boxed cell values into strings with
    // object.ToString() and hand those strings to CoreParser. On .NET Framework
    // (the desktop build) a boxed double prints with 15 significant digits
    // ("G" = "G15"); since .NET Core 3.0 it prints the SHORTEST round-trippable
    // form instead. For a cached formula result such as 1304.5800000000002 the
    // desktop read "1304,58" and .NET (Core) would read "1304,5800000000002" — a
    // different raw amount, which the Row 2 equalisation treats differently
    // ("imprecise" credits are the ones it may nudge). Every reader routes its
    // cells through here so the web build sees exactly the text the desktop saw.
    public static class CellText
    {
        public static string Of(object value)
        {
            if (value == null) return null;
            if (value is double d) return d.ToString("G15", CultureInfo.CurrentCulture);
            if (value is float f) return f.ToString("G7", CultureInfo.CurrentCulture);
            return value.ToString();
        }
    }
}
