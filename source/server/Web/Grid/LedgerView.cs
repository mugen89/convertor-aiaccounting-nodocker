using System.Collections.Generic;
using System.Globalization;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Grid
{
    // The read-only ДДС-дневник preview window (desktop DiaryLedgerFormBase) as
    // data: column specs with their official wording, the rows, the pinned
    // totals row, the control lines and the batch warnings. The browser renders
    // and sorts it; every amount still comes from the emitter that writes the
    // file — a preview never computes its own.
    public sealed class LedgerColumn
    {
        public string Number { get; set; }
        public string Header { get; set; }
        public string Note { get; set; }
        public bool IsAmount { get; set; }
        public bool StartsGroup { get; set; }
        public int Width { get; set; }
    }

    public sealed class LedgerRow
    {
        public Dictionary<string, string> Cells { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, double?> Amounts { get; set; } = new Dictionary<string, double?>();
        public int Seq { get; set; }
        public List<string> Failed { get; set; }
        public bool Struck { get; set; }       // row shown but excluded (purchases ledger)
        public bool Muted { get; set; }
        public string Note { get; set; }
    }

    public sealed class LedgerControl
    {
        public string Text { get; set; }
        public bool Ok { get; set; }
    }

    public sealed class LedgerViewDto
    {
        public string Title { get; set; }
        public string HeaderStrip { get; set; }
        public string Hint { get; set; }
        public List<LedgerColumn> Columns { get; set; } = new List<LedgerColumn>();
        public List<LedgerRow> Rows { get; set; } = new List<LedgerRow>();
        public Dictionary<string, string> Totals { get; set; } = new Dictionary<string, string>();
        public List<LedgerControl> Controls { get; set; } = new List<LedgerControl>();
        public List<string> Warnings { get; set; } = new List<string>();
        public Dictionary<string, object> Extra { get; set; }
    }

    public static class Ledger
    {
        public static int WidthFor(DiaryColumnSpec spec)
        {
            switch (spec.Number)
            {
                case "1": return 74;
                case "2": return 50;
                case "3": return 60;
                case "4": return 110;
                case "5": return 92;
                case "6": return 110;
                case "7": return 190;
                case "8": return 150;
                case "8а": return 44;
                default: return 96;
            }
        }

        public static List<LedgerColumn> Columns(List<DiaryColumnSpec> specs)
        {
            var list = new List<LedgerColumn>();
            foreach (var s in specs)
                list.Add(new LedgerColumn
                {
                    Number = s.Number,
                    Header = s.Header,
                    Note = "к." + s.Number + " — " + s.Note,
                    IsAmount = s.IsAmount,
                    StartsGroup = s.StartsGroup,
                    Width = WidthFor(s),
                });
            return list;
        }

        // Amount cells use the ledger's "N2" bg-BG format; a null amount is a
        // blank cell, which is NOT the same as zero.
        public static string Amount(decimal? v)
        {
            return v.HasValue ? v.Value.ToString("N2", Formats.BG) : "";
        }

        public static LedgerRow Row(DiaryRowIdentity r, List<DiaryColumnSpec> specs)
        {
            var row = new LedgerRow { Seq = r.Seq };
            foreach (var spec in specs)
            {
                if (spec.IsAmount)
                {
                    int col = int.Parse(spec.Number, CultureInfo.InvariantCulture);
                    var v = r.Amount(col);
                    row.Cells[spec.Number] = Amount(v);
                    row.Amounts[spec.Number] = v.HasValue ? (double?)(double)v.Value : null;
                    continue;
                }
                string cell;
                switch (spec.Number)
                {
                    case "1": cell = r.Seq.ToString(CultureInfo.InvariantCulture); break;
                    case "2": cell = r.Branch; break;
                    case "3": cell = r.DocTypeCode; break;
                    case "4": cell = r.DocNumber; break;
                    case "5": cell = r.DocDate; break;
                    case "6": cell = r.CounterpartyId; break;
                    case "7": cell = r.CounterpartyName; break;
                    case "8": cell = r.GoodsKind; break;
                    case "8а": cell = r.Marker8a; break;
                    default: cell = ""; break;
                }
                row.Cells[spec.Number] = cell ?? "";
            }
            return row;
        }

        // One control line, as the desktop's RenderComparison wrote it: the
        // formula, the sum of its components, the value in the subtotal column
        // and whether they agree — plus the per-row tally.
        public static LedgerControl Comparison(string name, string formula, decimal expected, decimal actual,
                                               int rowsOk, int rowsTotal)
        {
            bool ok = expected == actual;
            string text =
                name + " = " + formula.PadRight(30)
                + "сбор: " + Formats.Money(expected).PadLeft(14)
                + "   ·   в дневника: " + Formats.Money(actual).PadLeft(14)
                + "   " + (ok ? "✔ съвпада" : "✘ разлика " + Formats.Money(actual - expected));
            if (rowsTotal > 0)
                text += "   ·   редове с разлика: " + (rowsTotal - rowsOk) + " от " + rowsTotal;
            return new LedgerControl { Text = text, Ok = ok && rowsOk == rowsTotal };
        }

        public static string Dash(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? "—" : s;
        }
    }
}
