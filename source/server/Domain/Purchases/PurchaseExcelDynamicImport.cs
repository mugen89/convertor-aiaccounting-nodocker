using ExcelDataReader;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor.Purchases
{
    // Replays a user-built ImportTemplate against a chosen Excel file, producing
    // PurchaseRows. Purchases counterpart of ExcelDynamicImport.
    //
    // Column-matching strategy is identical: header text first (case-insensitive
    // trim), column index as fallback — that survives mild column reordering AND
    // mild header renaming, without the user having to pick which failure mode
    // to guard against when they save the template.
    //
    // Optional-field fallbacks:
    //   CounterpartyVAT   unmapped, or mapped-but-blank on a row → copy from
    //                     CounterpartyEIK and raise VatFromEikFallback so the
    //                     caller can warn + tint. A blank ДДС № must never reach
    //                     the grid: Счетоводство+ keys partners on it.
    //   RawAmountNet      unmapped → Общо − ДДС (invariant culture).
    //
    // The Дт/Кт accounts, the analytic sub-account and the ДДС третиране are
    // not importable at all — RecalculatePayment seeds them from the client's
    // settings and the file has no say. See PurchaseDynamicTargetFields.
    //
    // Dates go through CoreParser.SecureDate with the template's DateOrder and
    // are canonicalised to "dd.MM.yyyy" before landing in RawDocDate, so the
    // PurchaseRow getter (which parses DMY) reads them cleanly. Never
    // DateTime.Parse / decimal.Parse directly — see CLAUDE.md.
    public class PurchaseExcelDynamicImport
    {
        private readonly ImportTemplate _template;

        public bool VatFromEikFallback { get; private set; }

        public PurchaseExcelDynamicImport(ImportTemplate template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            _template = template;
        }

        public PurchaseRowCollection Import(string filePath)
        {
            var collection = new PurchaseRowCollection();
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

                    bool vatMapped = resolved.ContainsKey(PurchaseDynamicTargetFields.CounterpartyVAT);
                    bool netMapped = resolved.ContainsKey(PurchaseDynamicTargetFields.RawAmountNet);

                    for (int i = titleRow + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        var item = new PurchaseRow
                        {
                            DocTypeStr        = Read(row, resolved, PurchaseDynamicTargetFields.DocTypeStr),
                            DocID             = Read(row, resolved, PurchaseDynamicTargetFields.DocID),
                            TaxPeriod         = Read(row, resolved, PurchaseDynamicTargetFields.TaxPeriod),
                            CounterpartyName  = Read(row, resolved, PurchaseDynamicTargetFields.CounterpartyName),
                            CounterpartyEIK   = Read(row, resolved, PurchaseDynamicTargetFields.CounterpartyEIK),
                            RawAmountTotal    = Read(row, resolved, PurchaseDynamicTargetFields.RawAmountTotal),
                            RawAmountTax      = Read(row, resolved, PurchaseDynamicTargetFields.RawAmountTax),
                            RawQuantity       = Read(row, resolved, PurchaseDynamicTargetFields.RawQuantity),
                            RawPaymentType    = Read(row, resolved, PurchaseDynamicTargetFields.RawPaymentType),
                            Comment           = Read(row, resolved, PurchaseDynamicTargetFields.Comment),
                        };

                        item.RawDocDate = CanonicaliseDate(
                            Read(row, resolved, PurchaseDynamicTargetFields.RawDocDate),
                            _template.ParserDateType);

                        // ДДС № — two fallback paths, both ending in "use ЕИК and
                        // raise the flag": the column is unmapped entirely, or it
                        // is mapped but blank on THIS row.
                        if (vatMapped)
                        {
                            string vatCell = Read(row, resolved, PurchaseDynamicTargetFields.CounterpartyVAT);
                            if (string.IsNullOrWhiteSpace(vatCell))
                            {
                                item.CounterpartyVAT = item.CounterpartyEIK;
                                VatFromEikFallback = true;
                            }
                            else item.CounterpartyVAT = vatCell;
                        }
                        else
                        {
                            item.CounterpartyVAT = item.CounterpartyEIK;
                            VatFromEikFallback = true;
                        }

                        // Без ДДС — unmapped → Общо − ДДС, written invariantly so
                        // it round-trips cleanly back through SecureDecimal.
                        if (netMapped)
                        {
                            item.RawAmountNet = Read(row, resolved, PurchaseDynamicTargetFields.RawAmountNet);
                        }
                        else
                        {
                            decimal total = CoreParser.SecureDecimal(item.RawAmountTotal);
                            decimal tax = CoreParser.SecureDecimal(item.RawAmountTax);
                            item.RawAmountNet = (total - tax).ToString(CultureInfo.InvariantCulture);
                        }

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
                return new PurchaseRowCollection();
            }
            catch (Exception)
            {
                return new PurchaseRowCollection();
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
                : raw; // best-effort — PurchaseRow.DocDate retries with DMY
        }
    }
}
