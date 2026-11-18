using System;

namespace SchetiSalesConvertor.Protocols
{
    // The протоколи grid's typed / validated columns, for GridClipboard.
    //
    // Mirrors SalesCellWriter. What is special here is different from the
    // sales grid — there is no начин на плащане to re-seed and no ДДС дневник
    // combo — so the rules are the ones this lane actually has: a decimal
    // Счетоводна папка, the boolean flags, and the данъчен-кредит enum.
    //
    // Anything not claimed here falls through to GridClipboard's plain-string
    // path, which covers the bulk of the catalog.
    public sealed class ProtocolCellWriter : GridClipboard.IGridCellWriter
    {
        public bool TryWrite(object rowObj, string prop, string value,
                             GridClipboard.EditResult result)
        {
            var row = rowObj as ProtocolRow;
            if (row == null) return false;

            switch (prop)
            {
                // Same 0..99 decimal rule and the same parser as every other
                // Счетоводна папка in the app, so the lanes cannot disagree.
                case "FolderId":
                {
                    if (value.Trim().Length == 0) { result.SkippedInvalid++; return true; }
                    decimal folder;
                    if (!CoreParser.TryParseFolder(value, out folder))
                    {
                        result.SkippedInvalid++;
                        return true;
                    }
                    row.FolderId = folder;
                    result.Written++;
                    return true;
                }

                case "DifferentBase":       return Flag(value, result, v => row.DifferentBase = v);
                case "IncludedInFile":      return Flag(value, result, v => row.IncludedInFile = v);
                // GroundVerified is COMPUTED (it reports whether a ground
                // resolved), so it is read-only and the column-level gate
                // already refuses it. Nothing to do here.

                // Данъчният кредит drives which POK columns the amounts land
                // in (к.9 vs к.10/11 vs к.12/13), so a value that does not
                // resolve to a real member must be refused, never coerced to
                // the default — that would silently re-book the row.
                case "CreditRight":
                {
                    ProtocolCreditRight parsed;
                    if (!TryParseCreditRight(value, out parsed))
                    {
                        result.SkippedInvalid++;
                        return true;
                    }
                    row.CreditRight = parsed;
                    result.Written++;
                    return true;
                }
            }

            return false;   // not ours — plain string path
        }

        private static bool Flag(string value, GridClipboard.EditResult result,
                                 Action<bool> set)
        {
            bool b;
            if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
            set(b);
            result.Written++;
            return true;
        }

        // Accepts the member name, the numeric value, and the Bulgarian
        // captions the grid displays — a user pasting a column back in is
        // pasting what they SAW, not the enum's identifier.
        private static bool TryParseCreditRight(string raw, out ProtocolCreditRight value)
        {
            value = ProtocolCreditRight.Full;
            string s = (raw ?? string.Empty).Trim();
            if (s.Length == 0) return false;

            if (Enum.IsDefined(typeof(ProtocolCreditRight), s))
            {
                value = (ProtocolCreditRight)Enum.Parse(typeof(ProtocolCreditRight), s, true);
                return true;
            }

            int n;
            if (int.TryParse(s, out n) && Enum.IsDefined(typeof(ProtocolCreditRight), n))
            {
                value = (ProtocolCreditRight)n;
                return true;
            }

            string lower = s.ToLowerInvariant();
            if (lower.Contains("без")) { value = ProtocolCreditRight.NoCredit; return true; }
            if (lower.Contains("частич")) { value = ProtocolCreditRight.Partial; return true; }
            if (lower.Contains("пълен") || lower.Contains("пълн")) { value = ProtocolCreditRight.Full; return true; }

            return false;
        }
    }
}
