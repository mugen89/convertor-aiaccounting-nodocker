using ExcelDataReader;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // Replays a user-built ImportTemplate against a chosen Excel file.
    //
    // Column-matching strategy: header text first (case-insensitive trim),
    // column index as fallback. This survives mild column reordering AND
    // mild header renaming — whichever way the source diverges, the other
    // anchor catches it.
    //
    // Optional-field fallbacks:
    //   CounterpartyVAT  unmapped → copy from CounterpartyEIK for every row,
    //                                  set VatFromEikFallback = true. The
    //                                  caller is expected to show the
    //                                  Bulgarian warning and tint the VAT
    //                                  column amber.
    //   CounterpartyVAT  mapped-but-cell-empty → per-row fallback: copy from
    //                                  CounterpartyEIK for THAT row only,
    //                                  set VatFromEikFallback = true so the
    //                                  same warning + tint fires. We never
    //                                  allow a blank VAT to land in the grid
    //                                  — Счетоводство+ keys partners on VAT
    //                                  and an empty value is unrecoverable
    //                                  downstream. Same behaviour applies
    //                                  whether the template is the active
    //                                  in-form mapping or a previously-saved
    //                                  template replayed via ExcelImportForm.
    //   RawAmountNet     unmapped → compute Total − Tax (invariant culture).
    //
    // Date parsing uses the template's DateOrder (Day-Month-Year /
    // Year-Month-Day / Month-Day-Year) so RawDocDate becomes a canonical
    // "dd.MM.yyyy" string before it hits the SourceContainer getter
    // (which uses DateFormatType.Default = DMY).
    public class ExcelDynamicImport : IImportStrategy
    {
        private readonly ImportTemplate _template;

        public bool VatFromEikFallback { get; private set; }

        public ExcelDynamicImport(ImportTemplate template)
        {
            _template = template ?? throw new ArgumentNullException(nameof(template));
        }

        public SourceContainerCollection Import(string filePath)
        {
            var collection = new SourceContainerCollection();
            VatFromEikFallback = false;

            try
            {
                using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var result = reader.AsDataSet();
                    var table = result.Tables[0];

                    int titleRow = _template.TitleRowIndex;
                    if (titleRow < 0 || titleRow >= table.Rows.Count)
                        return collection;

                    // Build {header text → column index} from the title row.
                    var headerLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var headerRow = table.Rows[titleRow];
                    int columnCount = headerRow.ItemArray.Length;
                    for (int c = 0; c < columnCount; c++)
                    {
                        var raw = CellText.Of(headerRow[c]);
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        var key = raw.Trim();
                        if (!headerLookup.ContainsKey(key))
                            headerLookup[key] = c;
                    }

                    // Resolve every TargetField → column index using the
                    // header-first / index-fallback rule, once up front.
                    var resolved = new Dictionary<string, int>();
                    foreach (var m in _template.Mappings)
                    {
                        if (string.IsNullOrWhiteSpace(m.TargetField)) continue;

                        int idx = -1;
                        if (!string.IsNullOrWhiteSpace(m.SourceHeader)
                            && headerLookup.TryGetValue(m.SourceHeader.Trim(), out int byHeader))
                        {
                            idx = byHeader;
                        }
                        else if (m.SourceColumnIndex >= 0 && m.SourceColumnIndex < columnCount)
                        {
                            idx = m.SourceColumnIndex;
                        }

                        if (idx >= 0)
                            resolved[m.TargetField] = idx;
                    }

                    bool vatMapped = resolved.ContainsKey(DynamicImportTargetFields.CounterpartyVAT);
                    bool netMapped = resolved.ContainsKey(DynamicImportTargetFields.RawAmountNet);

                    for (int i = titleRow + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        var item = new SourceContainer
                        {
                            DocTypeStr          = ReadString(row, resolved, DynamicImportTargetFields.DocTypeStr),
                            DocID               = ReadString(row, resolved, DynamicImportTargetFields.DocID),
                            CounterpartyName    = ReadString(row, resolved, DynamicImportTargetFields.CounterpartyName),
                            CounterpartyEIK     = ReadString(row, resolved, DynamicImportTargetFields.CounterpartyEIK),
                            RawAmountTotal      = ReadString(row, resolved, DynamicImportTargetFields.RawAmountTotal),
                            RawAmountTax        = ReadString(row, resolved, DynamicImportTargetFields.RawAmountTax),
                            RawPaymentType      = ReadString(row, resolved, DynamicImportTargetFields.RawPaymentType),
                            Comment             = ReadString(row, resolved, DynamicImportTargetFields.Comment),
                            MiscRelatedDocument = ReadString(row, resolved, DynamicImportTargetFields.MiscRelatedDocument),
                            Subject_Location    = ReadString(row, resolved, DynamicImportTargetFields.Subject_Location),
                            IBAN                = ReadString(row, resolved, DynamicImportTargetFields.IBAN),
                        };

                        // Dates — parse with the template's order, then canonicalise to
                        // dd.MM.yyyy so the SourceContainer getter (DMY) reads them cleanly.
                        // AccountingDate is no longer mapped (it now always mirrors DocDate);
                        // legacy templates that still carry a RawAccountingDate mapping are
                        // ignored harmlessly here.
                        string rawDocDate = ReadString(row, resolved, DynamicImportTargetFields.RawDocDate);
                        item.RawDocDate = CanonicaliseDate(rawDocDate, _template.ParserDateType);

                        // VAT — two fallback paths, both end in "use EIK,
                        // raise the flag". Empty VAT must NEVER reach the
                        // grid because Счетоводство+ keys partners on it.
                        //   (a) VAT column unmapped entirely → blanket fallback.
                        //   (b) VAT column mapped but THIS cell is blank
                        //       → per-row fallback. The flag is still set
                        //       because at least one row in the import is
                        //       carrying an EIK-as-VAT value and the user
                        //       must verify it.
                        if (vatMapped)
                        {
                            string vatCell = ReadString(row, resolved, DynamicImportTargetFields.CounterpartyVAT);
                            if (string.IsNullOrWhiteSpace(vatCell))
                            {
                                item.CounterpartyVAT = item.CounterpartyEIK;
                                VatFromEikFallback = true;
                            }
                            else
                            {
                                item.CounterpartyVAT = vatCell;
                            }
                        }
                        else
                        {
                            item.CounterpartyVAT = item.CounterpartyEIK;
                            VatFromEikFallback = true;
                        }

                        // Net — unmapped → compute Total − Tax (invariant) so
                        // RawAmountNet round-trips cleanly through SecureDecimal.
                        if (netMapped)
                        {
                            item.RawAmountNet = ReadString(row, resolved, DynamicImportTargetFields.RawAmountNet);
                        }
                        else
                        {
                            decimal total = CoreParser.SecureDecimal(item.RawAmountTotal);
                            decimal tax   = CoreParser.SecureDecimal(item.RawAmountTax);
                            item.RawAmountNet = (total - tax).ToString(CultureInfo.InvariantCulture);
                        }

                        collection.Add(item);
                    }
                }
            }
            catch (IOException)
            {
                MessageBox.Show(
                    "The selected file is currently in use and cannot be accessed.\n\n" +
                    "Please close it and try again.",
                    "File Access Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return new SourceContainerCollection();
            }
            catch (Exception)
            {
                return new SourceContainerCollection();
            }

            return collection;
        }

        private static string ReadString(DataRow row, Dictionary<string, int> resolved, string targetField)
        {
            if (!resolved.TryGetValue(targetField, out int idx)) return null;
            if (idx < 0 || idx >= row.ItemArray.Length) return null;
            return CellText.Of(row[idx]);
        }

        private static string CanonicaliseDate(string raw, DateFormatType type)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var parsed = CoreParser.SecureDate(raw, type);
            return parsed.HasValue
                ? parsed.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : raw; // best-effort: SourceContainer.DocDate will retry with DMY
        }
    }
}
