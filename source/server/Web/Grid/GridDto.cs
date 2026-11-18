using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Grid
{
    // ===== What the browser grid receives =====
    //
    // Columns come from the module's column catalog (ColumnSpec), resolved for
    // the current client and import exactly as the desktop's RebuildGridColumns
    // resolved them. Rows carry, per visible column, the DISPLAY value (text,
    // or a bool for a checkbox) — the same text the desktop grid painted, so
    // the browser's filters and search work on what the user sees — plus a
    // numeric sort key for typed columns, the reflective search blob, and the
    // invalid-cell list the strict validation computed on the server.

    public sealed class GridColumnDto
    {
        public string Key { get; set; }
        public string Header { get; set; }
        public string Kind { get; set; }            // text | check | combo
        public string Align { get; set; }           // left | right | center
        public int Width { get; set; }
        public bool ReadOnly { get; set; }
        public string Lock { get; set; }            // padlock group guarding the column, if any
        public string ToolTip { get; set; }
        public List<string> Options { get; set; }
        public List<string> OptionCaptions { get; set; }
        public int MaxLength { get; set; }
        public bool Calc { get; set; }              // computed for display (ColumnSpec.Calculated)
    }

    public sealed class GridRowDto
    {
        public int Id { get; set; }
        public Dictionary<string, object> V { get; set; }     // display values
        public Dictionary<string, double?> K { get; set; }    // numeric sort keys (typed columns only)
        public string S { get; set; }                         // lower-cased search blob
        public List<string> Inv { get; set; }                 // invalid columns (strict validation)
        public string Tint { get; set; }                      // row tint for the diary band (#rrggbb)
        public Dictionary<string, string> CellTint { get; set; } // per-cell tint overrides
        public Dictionary<string, object> X { get; set; }     // module-specific extras
    }

    public static class GridValues
    {
        private static readonly ConcurrentDictionary<string, PropertyInfo> Props =
            new ConcurrentDictionary<string, PropertyInfo>(StringComparer.Ordinal);

        public static PropertyInfo Prop(Type t, string name)
        {
            return Props.GetOrAdd(t.FullName + "|" + name, _ => t.GetProperty(name));
        }

        public static object Read(object row, string prop)
        {
            if (row == null || string.IsNullOrEmpty(prop)) return null;
            var pi = Prop(row.GetType(), prop);
            if (pi == null) return null;
            try { return pi.GetValue(row, null); }
            catch { return null; }
        }

        // A property the grid can never write: get-only, or no public setter.
        // DataGridView marked such columns read-only when it bound them, and
        // GridClipboard's first gate rests on exactly that.
        public static bool IsComputed(Type t, string prop)
        {
            var pi = Prop(t, prop);
            if (pi == null) return true;
            return !pi.CanWrite || pi.GetSetMethod() == null;
        }

        public static bool IsNumericType(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            return t == typeof(decimal) || t == typeof(double) || t == typeof(float)
                || t == typeof(int) || t == typeof(long) || t == typeof(short);
        }

        public static bool IsDateType(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            return t == typeof(DateTime);
        }

        // Display value + sort key of one cell.
        public static void Cell(object row, ColumnSpec spec, out object display, out double? key, out bool hasKey)
        {
            key = null;
            hasKey = false;
            object raw = Read(row, spec.Key);

            if (spec.Kind == ColumnKind.Check)
            {
                display = raw is bool b && b;
                return;
            }

            if (raw == null)
            {
                display = "";
                var pi = Prop(row.GetType(), spec.Key);
                if (pi != null && (IsNumericType(pi.PropertyType) || IsDateType(pi.PropertyType)))
                    hasKey = true;
                return;
            }

            switch (raw)
            {
                case string s:
                    display = s;
                    return;
                case DateTime dt:
                    display = Formats.Date(dt);
                    key = Formats.DateKey(dt);
                    hasKey = true;
                    return;
                case decimal m:
                    display = string.IsNullOrEmpty(spec.Format) ? m.ToString(Formats.BG) : m.ToString(spec.Format, Formats.BG);
                    key = (double)m;
                    hasKey = true;
                    return;
                case double d:
                    display = string.IsNullOrEmpty(spec.Format) ? d.ToString(Formats.BG) : d.ToString(spec.Format, Formats.BG);
                    key = d;
                    hasKey = true;
                    return;
                case int i:
                    display = i.ToString(CultureInfo.InvariantCulture);
                    key = i;
                    hasKey = true;
                    return;
                case long l:
                    display = l.ToString(CultureInfo.InvariantCulture);
                    key = l;
                    hasKey = true;
                    return;
                case bool bb:
                    display = bb;
                    return;
                default:
                    display = Convert.ToString(raw, Formats.BG) ?? "";
                    return;
            }
        }

        public static string Align(object sampleRow, ColumnSpec spec)
        {
            if (spec.Kind == ColumnKind.Check) return "center";
            if (sampleRow == null) return "left";
            var pi = Prop(sampleRow.GetType(), spec.Key);
            if (pi == null) return "left";
            if (IsNumericType(pi.PropertyType)) return "right";
            if (IsDateType(pi.PropertyType)) return "center";
            return "left";
        }

        // The search box sweeps every public string property of the row type,
        // not just the visible columns — the desktop's SearchableStringProps.
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> StringProps =
            new ConcurrentDictionary<Type, PropertyInfo[]>();

        public static string SearchBlob(object row)
        {
            if (row == null) return "";
            var props = StringProps.GetOrAdd(row.GetType(), t =>
                t.GetProperties().Where(p => p.PropertyType == typeof(string) && p.CanRead
                                             && p.GetIndexParameters().Length == 0).ToArray());
            var sb = new StringBuilder();
            foreach (var p in props)
            {
                string v;
                try { v = p.GetValue(row, null) as string; }
                catch { v = null; }
                if (string.IsNullOrEmpty(v)) continue;
                sb.Append(v.ToLowerInvariant()).Append('\u0001');
            }
            return sb.ToString();
        }

        public static GridColumnDto Column(ColumnSpec spec, object sampleRow, Type rowType)
        {
            var dto = new GridColumnDto
            {
                Key = spec.Key,
                Header = spec.HeaderText,
                Kind = spec.Kind == ColumnKind.Check ? "check" : spec.Kind == ColumnKind.Combo ? "combo" : "text",
                Width = spec.Width,
                ToolTip = spec.ToolTip,
                ReadOnly = IsComputed(rowType, spec.Key),
                Calc = spec.Calculated,
            };

            var pi = Prop(rowType, spec.Key);
            if (spec.Kind == ColumnKind.Check) dto.Align = "center";
            else if (pi != null && IsNumericType(pi.PropertyType)) dto.Align = "right";
            else if (pi != null && IsDateType(pi.PropertyType)) dto.Align = "center";
            else dto.Align = "left";

            if (spec.Kind == ColumnKind.Combo && spec.Options != null)
            {
                dto.Options = spec.Options() ?? new List<string>();
                if (spec.OptionCaptions != null) dto.OptionCaptions = spec.OptionCaptions();
            }
            return dto;
        }
    }
}
