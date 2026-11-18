using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // Minimal single-sheet .xlsx writer used by the split feature.
    //
    // We have no spreadsheet-writing library (ExcelDataReader is read-only), so
    // this hand-rolls just enough OOXML — a zip of five XML parts — to round-trip
    // through ExcelDataReader. Every cell is written as an INLINE STRING; that is
    // exactly how the parser already reads the source (cell.ToString() →
    // CoreParser), so re-loading a written file reproduces the original parse.
    //
    // Input is a list of rows; each row is the full array of cell strings (null /
    // empty cells are skipped), and a NULL row emits a blank worksheet row — used
    // as the one-blank-line separator between documents.
    internal static class AiAccountingXlsxWriter
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void Write(string path, IList<string[]> rows)
        {
            using (var fs = File.Create(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                AddEntry(zip, "[Content_Types].xml", ContentTypes);
                AddEntry(zip, "_rels/.rels", RootRels);
                AddEntry(zip, "xl/workbook.xml", Workbook);
                AddEntry(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
                AddEntry(zip, "xl/styles.xml", Styles);
                AddEntry(zip, "xl/worksheets/sheet1.xml", BuildSheet(rows));
            }
        }

        private static void AddEntry(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var s = entry.Open())
            using (var w = new StreamWriter(s, Utf8NoBom))
                w.Write(content);
        }

        private static string BuildSheet(IList<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sb.Append("<sheetData>");

            for (int i = 0; i < rows.Count; i++)
            {
                int rowNum = i + 1;
                string[] row = rows[i];
                if (row == null) { sb.Append("<row r=\"").Append(rowNum).Append("\"/>"); continue; }

                sb.Append("<row r=\"").Append(rowNum).Append("\">");
                for (int c = 0; c < row.Length; c++)
                {
                    string v = row[c];
                    if (string.IsNullOrEmpty(v)) continue;
                    sb.Append("<c r=\"").Append(ColumnLetter(c)).Append(rowNum).Append("\" t=\"inlineStr\">")
                      .Append("<is><t xml:space=\"preserve\">").Append(Escape(v)).Append("</t></is></c>");
                }
                sb.Append("</row>");
            }

            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        // 0 → A, 25 → Z, 26 → AA, … 43 → AR (bijective base-26).
        private static string ColumnLetter(int index)
        {
            var sb = new StringBuilder();
            index++;
            while (index > 0)
            {
                int rem = (index - 1) % 26;
                sb.Insert(0, (char)('A' + rem));
                index = (index - 1) / 26;
            }
            return sb.ToString();
        }

        private static string Escape(string s)
            => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private const string ContentTypes =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
            "</Types>";

        private const string RootRels =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "</Relationships>";

        private const string Workbook =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
            "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            "<sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
            "</workbook>";

        private const string WorkbookRels =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
            "</Relationships>";

        // Excel-safe minimal stylesheet (2 fills incl. gray125, 1 font/border/xf)
        // so the split files open without a "repair" prompt for manual fixing.
        private const string Styles =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>" +
            "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill></fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";
    }
}
