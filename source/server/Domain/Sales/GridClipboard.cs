using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Excel-style cell editing for the main grid: Ctrl+C / Ctrl+V / Ctrl+X,
    // Ctrl+D fill-down, Ctrl+R fill-right, Delete to clear.
    //
    // WHY NOT cell.Value
    // ------------------
    // Assigning through DataGridView cells would route every write through the
    // control's own type conversion and DataError machinery: a bad Счетоводна
    // папка becomes a modal error per cell, an unknown ДДС дневник key is
    // swallowed, and RawPaymentType lands without the RecalculatePayment that
    // has to follow it. So writes go straight to the bound SourceContainer via
    // DataPropertyName, through WriteCell below, which owns the parsing and the
    // side effects.
    //
    // WHAT IS PROTECTED — two independent gates
    // -----------------------------------------
    // 1. column.ReadOnly — can NEVER be written. Covers the computed columns
    //    for free (AmountNet/Tax/Total, AccountingDate, PaymentKey and the two
    //    *Matched flags are get-only properties, which DataGridView marks
    //    read-only when it binds them), the deliberately locked ones
    //    (AccountingDate, Diff_Base_Bool under DiffBaseLocked) and the unbound
    //    "N" index column.
    // 2. the LockPredicate the caller passes in — CAN be written, but only
    //    once the user consciously unlocks it. This is what keeps the ЕИК and
    //    начин-на-плащане padlocks meaningful: those toggles exist so a stray
    //    click cannot rewrite every row's identity or payment fields, and a
    //    stray Ctrl+V is the same hazard with a bigger blast radius.
    //
    // A paste never writes either kind and never fails because of them — it
    // shrinks to fit and reports each category separately, so "nothing
    // happened" always comes with a reason.
    public static class GridClipboard
    {
        // Columns the caller has locked behind a padlock toggle, keyed by
        // DataPropertyName. Supplied per call so this class stays UI-agnostic:
        // GridClipboard knows a property is off limits, Form1 owns WHY.
        //
        // Read-only columns are a different thing and handled separately —
        // those can never be written at all. These CAN be, once the user
        // consciously unlocks them, which is why the refusal is reported with
        // its own wording and its own counter.
        public delegate bool LockPredicate(string propertyName);

        // Per-column write rules that belong to the MODULE, not to the
        // clipboard. Счетоводна папка parses through CoreParser, a ДДС дневник
        // key must resolve, a начин на плащане has to re-seed the row — none of
        // which GridClipboard can know, and all of which differ between the
        // sales, purchases and протоколи grids.
        //
        // Return true when the property was yours: report the outcome on
        // `result` (Written++ or SkippedInvalid++) before returning. Return
        // false and the plain-string fallback handles it.
        public interface IGridCellWriter
        {
            bool TryWrite(object row, string property, string value, EditResult result);
        }

        // Everything a bulk edit needs to know about the host grid. Passed as
        // one object because every entry point needs all of it, and three
        // loose parameters threaded through six methods is how they drift.
        public sealed class EditPolicy
        {
            public LockPredicate IsLocked;
            public IGridCellWriter Writer;

            // Properties whose text must not exceed a cap. Truncating would be
            // a silent data change, so an over-long paste is rejected instead.
            public Dictionary<string, int> MaxLengths;

            public static readonly EditPolicy None = new EditPolicy();
        }

        // One cell's previous value, as a string the same write path can take
        // back in. Undo is therefore "replay the write with the old value"
        // rather than a second, parallel set of assignment rules — which
        // matters for a column like RawPaymentType, where writing re-seeds ten
        // other fields and only a replay puts them all back.
        public sealed class UndoEntry
        {
            public object Row;
            public string Property;
            public string OldValue;
        }

        public sealed class EditResult
        {
            public int Written;          // cells actually changed
            public int SkippedLocked;    // landed on a read-only column
            public int SkippedToggle;    // landed on a column behind a 🔒 toggle
            public int SkippedInvalid;   // value rejected by the target's rules
            public bool TouchedPayment;  // a RecalculatePayment ran; caller must rebind harder

            // Everything this edit overwrote, in the order it was written.
            public readonly List<UndoEntry> Undo = new List<UndoEntry>();

            public bool AnythingHappened { get { return Written > 0; } }

            // One Bulgarian line for the status bar. Deliberately always
            // mentions the skips: a paste that silently drops a third of its
            // cells is the failure mode worth shouting about.
            public string Describe()
            {
                var sb = new StringBuilder();
                sb.Append("Записани ").Append(Written).Append(" клетки");
                if (SkippedLocked > 0)
                    sb.Append("  ·  пропуснати ").Append(SkippedLocked).Append(" (заключени колони)");
                if (SkippedToggle > 0)
                    sb.Append("  ·  пропуснати ").Append(SkippedToggle)
                      .Append(" (ЕИК / плащане — отключете с 🔒 в лентата)");
                if (SkippedInvalid > 0)
                    sb.Append("  ·  отхвърлени ").Append(SkippedInvalid).Append(" (невалидна стойност)");
                sb.Append('.');
                return sb.ToString();
            }
        }

        // ===== the write path (web) =====
        //
        // The desktop Apply() resolved a grid cell to (row, property) itself.
        // In the web build the browser owns the selection geometry — bounds,
        // tiling, fill-mode, fill-down/right — and sends the resulting list of
        // (row, property, value) writes; this is Apply() minus the geometry,
        // with the same gates in the same order.
        //
        // columnReadOnly is the grid column's ReadOnly state as the module
        // defines it (computed get-only properties, deliberately locked columns).
        public static void ApplyCell(object row, string prop, string value, bool columnReadOnly,
                                     EditResult result, EditPolicy policy)
        {
            if (row == null) return;
            if (string.IsNullOrEmpty(prop)) { result.SkippedLocked++; return; } // the "N" column

            // The padlock is tested BEFORE column.ReadOnly, even though a
            // locked column is now also read-only. Both would refuse the
            // write, but only one of them has an answer: "отключете с 🔒" is
            // actionable, "заключена колона" is a dead end. The more useful
            // message has to win the race.
            if (policy != null && policy.IsLocked != null && policy.IsLocked(prop))
            { result.SkippedToggle++; return; }

            if (columnReadOnly)
            {
                result.SkippedLocked++;
                return;
            }

            string before = ReadAsString(row, prop);
            int writtenBefore = result.Written;

            WriteCell(row, prop, value, result, policy);

            if (result.Written > writtenBefore)
                result.Undo.Add(new UndoEntry { Row = row, Property = prop, OldValue = before });
        }

        // The current value of a property, formatted so the write path can
        // parse it straight back. Invariant on purpose: this string is never
        // shown to anyone, it only has to round-trip.
        public static string ReadAsString(object row, string prop)
        {
            var pi = row.GetType().GetProperty(prop);
            if (pi == null) return string.Empty;

            object v;
            try { v = pi.GetValue(row, null); }
            catch { return string.Empty; }

            if (v == null) return string.Empty;
            if (v is bool) return ((bool)v) ? "1" : "0";
            if (v is decimal) return ((decimal)v).ToString(CultureInfo.InvariantCulture);
            if (v is double) return ((double)v).ToString(CultureInfo.InvariantCulture);
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        // Replays a previous edit's old values, newest first.
        //
        // Deliberately goes back through WriteCell: a column whose write has
        // side effects (RawPaymentType re-seeds the accounting fields) is only
        // correctly undone by writing the old value, not by poking the field.
        //
        // A cell whose old value its own validator refuses — a Счетоводна
        // папка that was blank, say — cannot be restored and is counted as
        // rejected rather than silently skipped.
        //
        // THE PADLOCKS ARE DELIBERATELY NOT CONSULTED HERE.
        // They exist to stop an accidental write of something NEW. An undo
        // only ever restores a value the row already had, and honouring the
        // lock would mean that closing a padlock after a mistaken paste makes
        // that mistake permanent — the protection would cause the damage it
        // is there to prevent. (Column-level ReadOnly is different and still
        // applies: those values were never written in the first place, so
        // they never enter the journal.)
        public static EditResult ApplyUndo(List<UndoEntry> undo, EditPolicy policy)
        {
            var result = new EditResult();
            if (undo == null) return result;

            for (int i = undo.Count - 1; i >= 0; i--)
            {
                var e = undo[i];
                if (e == null || e.Row == null) continue;
                WriteCell(e.Row, e.Property, e.OldValue ?? string.Empty, result, policy);
            }
            return result;
        }

        // Writes ONE property on ONE row.
        //
        // The module gets first refusal through policy.Writer — that is where
        // every typed or validated column lives. What is left here is the case
        // every grid shares: a plain settable string.
        public static void WriteCell(object row, string prop, string value,
                                      EditResult result, EditPolicy policy)
        {
            string v = value ?? string.Empty;

            if (policy != null && policy.Writer != null &&
                policy.Writer.TryWrite(row, prop, v, result))
                return;

            var pi = row.GetType().GetProperty(prop);
            if (pi == null || !pi.CanWrite || pi.PropertyType != typeof(string))
            {
                result.SkippedLocked++;
                return;
            }

            // Truncating would be a silent data change, so an over-long paste
            // is rejected and counted instead.
            int cap;
            if (policy != null && policy.MaxLengths != null &&
                policy.MaxLengths.TryGetValue(prop, out cap) && v.Length > cap)
            {
                result.SkippedInvalid++;
                return;
            }

            pi.SetValue(row, v, null);
            result.Written++;
        }

        // Forgiving on input, like the rest of this codebase: a checkbox column
        // copied out of Excel can come back as "True", "1", "да" or "✓".
        public static bool TryParseBool(string raw, out bool value)
        {
            value = false;
            string s = (raw ?? string.Empty).Trim();

            if (s.Length == 0) return true; // clearing a checkbox = false

            switch (s.ToLowerInvariant())
            {
                case "1": case "true": case "t": case "y": case "yes":
                case "да": case "истина": case "✓": case "x":
                    value = true; return true;
                case "0": case "false": case "f": case "n": case "no":
                case "не": case "лъжа":
                    value = false; return true;
            }
            return false;
        }

        // ===== clipboard parsing =====

        // Excel-flavoured TSV: fields may be double-quoted, a doubled quote is
        // a literal one, and a quoted field may span lines. Anything simpler
        // corrupts a pasted Коментар the moment it contains a line break.
        public static List<string[]> ParseClipboard(string text)
        {
            var rows = new List<string[]>();
            var cur = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else quoted = false;
                    }
                    else field.Append(c);
                    continue;
                }

                if (c == '"' && field.Length == 0) { quoted = true; continue; }

                if (c == '\t') { cur.Add(field.ToString()); field.Length = 0; continue; }

                if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    cur.Add(field.ToString());
                    field.Length = 0;
                    rows.Add(cur.ToArray());
                    cur = new List<string>();
                    continue;
                }

                field.Append(c);
            }

            if (field.Length > 0 || cur.Count > 0)
            {
                cur.Add(field.ToString());
                rows.Add(cur.ToArray());
            }

            // Excel terminates the last row with CRLF, which leaves a trailing
            // empty line. Dropping it stops a paste writing a blank row at the
            // bottom of the target block.
            while (rows.Count > 0)
            {
                var last = rows[rows.Count - 1];
                if (last.Length == 1 && last[0].Length == 0) rows.RemoveAt(rows.Count - 1);
                else break;
            }

            return rows;
        }
    }
}
