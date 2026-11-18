using ExcelDataReader;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor.Foreign
{
    // Replays a user-built ImportTemplate against a chosen Excel file, producing
    // ForeignRows. Sibling of PurchaseExcelDynamicImport / ProtocolExcel-
    // DynamicImport, with the same column-matching strategy: header text first
    // (case-insensitive trim), column index as fallback — which survives mild
    // column reordering AND mild header renaming without the user having to pick
    // which failure mode to guard against when they save the template.
    //
    // ===== One read feeds both outputs =====
    // Each source line becomes ONE ForeignRow, which is one document, which is
    // one покупка and (unless the counterparty is български) one протокол. The
    // shared setters on ForeignRow write both projections, so there is no second
    // pass and no chance of the two halves reading different amounts.
    //
    // Optional-field fallbacks:
    //   SupplierVAT     unmapped, or mapped-but-blank on a row → copy from the
    //                   ЕИК and raise VatFromEikFallback so the caller can warn
    //                   and tint. See the ⚠ on ForeignDynamicTargetFields
    //                   .SupplierVAT — on this module that fallback can silence
    //                   the протоколи output entirely.
    //   RawAmountNet    unmapped → Общо − ДДС (invariant culture).
    //
    // Dates go through CoreParser.SecureDate with the template's DateOrder and
    // are canonicalised to "dd.MM.yyyy". Never DateTime.Parse / decimal.Parse
    // directly — see CLAUDE.md.
    public class ForeignExcelDynamicImport
    {
        private readonly ImportTemplate _template;

        public bool VatFromEikFallback { get; private set; }

        public ForeignExcelDynamicImport(ImportTemplate template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            _template = template;
        }

        public ForeignRowCollection Import(string filePath)
        {
            var collection = new ForeignRowCollection();
            VatFromEikFallback = false;

            try
            {
                using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = ExcelReaderFactory.CreateReader(stream))
                {
                    var table = reader.AsDataSet().Tables[0];

                    int titleRow = _template.TitleRowIndex;
                    if (titleRow < 0 || titleRow >= table.Rows.Count)
                        return collection;

                    // {header text → column index} from the title row.
                    var headerLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var headerRow = table.Rows[titleRow];
                    int columnCount = headerRow.ItemArray.Length;
                    for (int c = 0; c < columnCount; c++)
                    {
                        var raw = CellText.Of(headerRow[c]);
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        var key = raw.Trim();
                        if (!headerLookup.ContainsKey(key)) headerLookup[key] = c;
                    }

                    // Resolve every TargetField → column index once, up front.
                    var resolved = new Dictionary<string, int>();
                    foreach (var m in _template.Mappings)
                    {
                        if (string.IsNullOrWhiteSpace(m.TargetField)) continue;

                        int idx = -1;
                        int byHeader;
                        if (!string.IsNullOrWhiteSpace(m.SourceHeader)
                            && headerLookup.TryGetValue(m.SourceHeader.Trim(), out byHeader))
                        {
                            idx = byHeader;
                        }
                        else if (m.SourceColumnIndex >= 0 && m.SourceColumnIndex < columnCount)
                        {
                            idx = m.SourceColumnIndex;
                        }

                        if (idx >= 0) resolved[m.TargetField] = idx;
                    }

                    bool vatMapped = resolved.ContainsKey(ForeignDynamicTargetFields.SupplierVAT);
                    bool netMapped = resolved.ContainsKey(ForeignDynamicTargetFields.RawAmountNet);

                    for (int i = titleRow + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        var item = new ForeignRow();

                        item.DocTypeStr = Read(row, resolved, ForeignDynamicTargetFields.DocTypeStr);
                        item.DocID = Read(row, resolved, ForeignDynamicTargetFields.DocID);
                        item.TaxPeriod = Read(row, resolved, ForeignDynamicTargetFields.TaxPeriod);
                        item.SupplierName = Read(row, resolved, ForeignDynamicTargetFields.SupplierName);
                        item.SupplierEIK = Read(row, resolved, ForeignDynamicTargetFields.SupplierEIK);
                        item.RawQuantity = Read(row, resolved, ForeignDynamicTargetFields.RawQuantity);
                        item.RawPaymentType = Read(row, resolved, ForeignDynamicTargetFields.RawPaymentType);
                        item.Comment = Read(row, resolved, ForeignDynamicTargetFields.Comment);
                        item.Marker = Read(row, resolved, ForeignDynamicTargetFields.Marker);
                        item.GroundLabelFromFile = Read(row, resolved, ForeignDynamicTargetFields.GroundLabel);

                        item.RawDocDate = CanonicaliseDate(
                            Read(row, resolved, ForeignDynamicTargetFields.RawDocDate),
                            _template.ParserDateType);

                        // ДДС № — two fallback paths, both ending in „use ЕИК and
                        // raise the flag": the column is unmapped entirely, or it
                        // is mapped but blank on THIS row. Assigned AFTER the ЕИК
                        // above, because the fallback reads it.
                        //
                        // Assigning the ДДС № also re-derives the БГ flag, which
                        // is why it is the last identifier written.
                        if (vatMapped)
                        {
                            string vatCell = Read(row, resolved, ForeignDynamicTargetFields.SupplierVAT);
                            if (string.IsNullOrWhiteSpace(vatCell))
                            {
                                item.SupplierVAT = item.SupplierEIK;
                                VatFromEikFallback = true;
                            }
                            else item.SupplierVAT = vatCell;
                        }
                        else
                        {
                            item.SupplierVAT = item.SupplierEIK;
                            VatFromEikFallback = true;
                        }

                        // ===== СУМИ =====
                        // Общо and ДДС first, so the Без-ДДС fallback below has
                        // something to subtract from.
                        item.RawAmountTotal = Read(row, resolved, ForeignDynamicTargetFields.RawAmountTotal);
                        item.RawAmountTax = Read(row, resolved, ForeignDynamicTargetFields.RawAmountTax);

                        if (netMapped)
                        {
                            item.RawAmountNet = Read(row, resolved, ForeignDynamicTargetFields.RawAmountNet);
                        }
                        else
                        {
                            decimal total = CoreParser.SecureDecimal(item.RawAmountTotal);
                            decimal tax = CoreParser.SecureDecimal(item.RawAmountTax);
                            item.RawAmountNet = (total - tax).ToString(CultureInfo.InvariantCulture);
                        }

                        // Коментарът на ПРОТОКОЛА, when the file carries one, is
                        // set through the custom-comment path so the auto-builder
                        // („ф. …") never overwrites it on the next recalculation.
                        string protocolComment = Read(row, resolved, ForeignDynamicTargetFields.ProtocolComment);
                        if (!string.IsNullOrWhiteSpace(protocolComment))
                            item.ProtocolComment = protocolComment;

                        collection.Add(item);
                    }
                }
            }
            catch (IOException)
            {
                MessageBox.Show(
                    "Файлът е отворен в друго приложение. Затворете го и опитайте отново.",
                    "Грешка при достъп до файла",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return new ForeignRowCollection();
            }
            catch (Exception)
            {
                return new ForeignRowCollection();
            }

            return collection;
        }

        private static string Read(DataRow row, Dictionary<string, int> resolved, string targetField)
        {
            int idx;
            if (!resolved.TryGetValue(targetField, out idx)) return null;
            if (idx < 0 || idx >= row.ItemArray.Length) return null;
            var v = row[idx];
            return CellText.Of(v);
        }

        private static string CanonicaliseDate(string raw, DateFormatType type)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var parsed = CoreParser.SecureDate(raw, type);
            return parsed.HasValue
                ? parsed.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : raw; // best-effort — the row getters retry with DMY
        }
    }
}
