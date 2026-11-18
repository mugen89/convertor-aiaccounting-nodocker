using System;

namespace SchetiSalesConvertor
{
    // The sales grid's typed / validated columns, for GridClipboard.
    //
    // These used to live inside GridClipboard. They moved out when the
    // покупки and протоколи grids needed the same clipboard: the mechanics of
    // a paste are identical everywhere, but what a column MEANS is not, and
    // baking `SourceContainer` into the shared code would have forced a copy
    // of the whole thing per module.
    //
    // Anything not claimed here falls through to GridClipboard's plain-string
    // path, which is the majority of the catalog.
    public sealed class SalesCellWriter : GridClipboard.IGridCellWriter
    {
        public bool TryWrite(object rowObj, string prop, string value,
                             GridClipboard.EditResult result)
        {
            var row = rowObj as SourceContainer;
            if (row == null) return false;

            switch (prop)
            {
                // Счетоводна папка is a decimal with a 0..99 range and comma or
                // dot as the separator. Same validation as btnApplyFolder, so
                // the two entry points cannot disagree.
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

                // The combo columns validate rather than accept: an unknown
                // диариен ключ must not reach the output.
                case "DDSKeyDisplay":
                {
                    string want = value.Trim();
                    if (want.Length == 0) { result.SkippedInvalid++; return true; }

                    string before = row.DDSKeyDisplay;
                    row.DDSKeyDisplay = want;   // setter no-ops on an unknown key
                    if (row.DDSKeyDisplay == before && before != want)
                    {
                        result.SkippedInvalid++;
                        return true;
                    }
                    result.Written++;
                    return true;
                }

                case "Marker8a":
                {
                    string normalized = Marker8a.Normalize(value);
                    // Normalize maps anything unrecognised to "", so a typo
                    // would silently CLEAR the marker. Only accept a blank
                    // result when the input was actually blank or the "—"
                    // caption; otherwise reject and say so.
                    if (normalized.Length == 0 && value.Trim().Length > 0 &&
                        value.Trim() != Marker8a.NoneCaption)
                    {
                        result.SkippedInvalid++;
                        return true;
                    }
                    row.Marker8a = normalized;
                    result.Written++;
                    return true;
                }

                // Setting the начин на плащане re-seeds every accounting field
                // from the matched definition — that is what "set the payment
                // type" means. FolderId is carried across because
                // RecalculatePayment resets it to the client default and would
                // otherwise silently undo a folder set moments earlier. Same
                // rule as btnApplyPaymentType_Click.
                case "RawPaymentType":
                {
                    decimal keepFolder = row.FolderId;
                    row.RawPaymentType = value;
                    row.RecalculatePayment();
                    row.FolderId = keepFolder;
                    result.Written++;
                    result.TouchedPayment = true;
                    return true;
                }

                case "Diff_Base_Bool":
                {
                    bool b;
                    if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
                    row.Diff_Base_Bool = b;
                    result.Written++;
                    return true;
                }

                // Goes through the PROPERTY on purpose (unlike the checkpoint
                // restore): a user ticking 2-ра статия here does want the Каса
                // side pulled in from the client's cash-capable definition.
                case "HasSecondStatement":
                {
                    bool b;
                    if (!GridClipboard.TryParseBool(value, out b)) { result.SkippedInvalid++; return true; }
                    row.HasSecondStatement = b;
                    result.Written++;
                    return true;
                }
            }

            return false;   // not ours — plain string path
        }
    }
}
