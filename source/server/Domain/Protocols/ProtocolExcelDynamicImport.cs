using ExcelDataReader;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace SchetiSalesConvertor.Protocols
{
    // Replays a user-built ImportTemplate against a chosen Excel file, producing
    // ProtocolRows. Protocols counterpart of ExcelDynamicImport /
    // PurchaseExcelDynamicImport.
    //
    // Column-matching strategy is identical to both: header text first
    // (case-insensitive trim), column index as fallback — that survives mild
    // column reordering AND mild header renaming, without the user having to
    // pick which failure mode to guard against when they save the template.
    //
    // The file lists the SOURCE DOCUMENTS, not protocols: it supplies the
    // document's date and number, and the protocol's own date and number are
    // produced afterwards from the client's settings. See
    // ProtocolDynamicTargetFields.
    //
    // Amount handling is the one real difference. The other two lanes need a
    // specific pair of columns; here ANY ONE of (основа, данък, брутно) is
    // enough, because a протокол is a single 20% (or 9%) calculation and
    // ProtocolRow.ResolveAmounts derives the rest. The raw cells are carried
    // through untouched and resolved later, once the client's ставка is known —
    // the importer must not bake in a rate the client may have changed.
    //
    // Dates go through CoreParser.SecureDate with the template's DateOrder and
    // are canonicalised to "dd.MM.yyyy" before landing in the Raw* fields, so
    // the ProtocolRow getters (which parse DMY) read them cleanly. Never
    // DateTime.Parse / decimal.Parse directly — see CLAUDE.md.
    public class ProtocolExcelDynamicImport
    {
        private readonly ImportTemplate _template;

        // True when at least one row's ДДС № had to be taken from its ЕИК.
        // Drives the amber tint + post-import warning, exactly as on the other
        // two lanes — with more weight here, because a protocol's counterparty
        // is foreign and an ЕИК in the ДДС № column is almost always wrong.
        public bool VatFromEikFallback { get; private set; }

        public ProtocolExcelDynamicImport(ImportTemplate template)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            _template = template;
        }

        public ProtocolRowCollection Import(string filePath)
        {
            var collection = new ProtocolRowCollection();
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

                    bool vatMapped = resolved.ContainsKey(ProtocolDynamicTargetFields.SupplierVat);
                    bool commentMapped = resolved.ContainsKey(ProtocolDynamicTargetFields.Comment);

                    for (int i = titleRow + 1; i < table.Rows.Count; i++)
                    {
                        var row = table.Rows[i];
                        if (row == null) continue;

                        var item = new ProtocolRow
                        {
                            SupplierName   = Read(row, resolved, ProtocolDynamicTargetFields.SupplierName),
                            SupplierEik    = Read(row, resolved, ProtocolDynamicTargetFields.SupplierEik),
                            DocumentNo     = Read(row, resolved, ProtocolDynamicTargetFields.DocumentNo),
                            DocTypeStr     = Read(row, resolved, ProtocolDynamicTargetFields.DocTypeStr),
                            RawAmountNet   = Read(row, resolved, ProtocolDynamicTargetFields.RawAmountNet),
                            RawAmountTax   = Read(row, resolved, ProtocolDynamicTargetFields.RawAmountTax),
                            RawAmountGross = Read(row, resolved, ProtocolDynamicTargetFields.RawAmountGross),
                        };

                        // The DOCUMENT's date — the only date the file supplies.
                        // The protocol's own date is seeded from it afterwards,
                        // by ProtocolRowCollection; the importer has no client
                        // reference and so no batch-date setting to consult.
                        item.RawDocumentDate = CanonicaliseDate(
                            Read(row, resolved, ProtocolDynamicTargetFields.RawDocumentDate),
                            _template.ParserDateType);

                        // ДДС № — same two fallback paths as the other lanes,
                        // both ending in „use ЕИК and raise the flag": the column
                        // is unmapped entirely, or it is mapped but blank on THIS
                        // row.
                        if (vatMapped)
                        {
                            string vatCell = Read(row, resolved, ProtocolDynamicTargetFields.SupplierVat);
                            if (string.IsNullOrWhiteSpace(vatCell))
                            {
                                item.SupplierVat = CleanIdentifier(item.SupplierEik);
                                VatFromEikFallback = true;
                            }
                            else item.SupplierVat = vatCell;
                        }
                        else
                        {
                            item.SupplierVat = CleanIdentifier(item.SupplierEik);
                            VatFromEikFallback = true;
                        }

                        // Основание as free text. Left on the row for
                        // RecalculateAll to resolve against the CLIENT's labels —
                        // the importer has no client reference and must not
                        // reach for the static seed behind the client's back.
                        item.GroundLabelFromFile = Read(row, resolved, ProtocolDynamicTargetFields.GroundLabel);
                        item.Marker = Read(row, resolved, ProtocolDynamicTargetFields.Marker);

                        // A mapped comment column is the user's own text and
                        // wins over the auto-built „ф. …" for good.
                        if (commentMapped)
                        {
                            string c = Read(row, resolved, ProtocolDynamicTargetFields.Comment);
                            if (!string.IsNullOrWhiteSpace(c)) item.SetCustomComment(c);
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
                return new ProtocolRowCollection();
            }
            catch (Exception)
            {
                return new ProtocolRowCollection();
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

        // Cleans an identifier that is being COPIED from the ЕИК into the
        // ДДС №, which is the fallback path the module now relies on: keeps
        // letters and digits, drops everything else — spaces (including the
        // non-breaking space Excel likes to leave behind), dots, dashes,
        // slashes, and the pipe that would otherwise split the output row.
        //
        // Letters SURVIVE because a ДДС № carries a country prefix
        // („BG", „DE", „SK") and stripping to digits would destroy it.
        //
        // Applied ONLY to the copied value. A ДДС № the file supplied in its
        // own column passes through untouched — that is the supplier's own
        // identifier, and silently rewriting it is not this importer's call.
        internal static string CleanIdentifier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return raw;

            var sb = new System.Text.StringBuilder(raw.Length);
            foreach (char ch in raw)
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);

            return sb.ToString();
        }

        private static string CanonicaliseDate(string raw, DateFormatType type)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var parsed = CoreParser.SecureDate(raw, type);
            return parsed.HasValue
                ? parsed.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : raw; // best-effort — the ProtocolRow getter retries with DMY
        }
    }
}
