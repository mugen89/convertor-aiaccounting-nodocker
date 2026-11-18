using System.Collections.Generic;
using System.Data;
using System.IO;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting
{
    // Splits the ORIGINAL OCR .xlsx into two new spreadsheets next to it:
    //   • OK_{name}     — documents with no validation issues;
    //   • Issues_{name} — documents that have issues.
    //
    // The point is to keep the EXACT same file structure so either half can be
    // fed straight back into this importer:
    //   - the header block (everything above the first data row — A1/B1 client,
    //     theme, header and OCR-index rows) is copied verbatim into BOTH files;
    //   - each document's source rows are copied into its file, followed by ONE
    //     blank separator row (mirroring the original layout).
    //
    // Row classification comes from the already-parsed+validated batch: every
    // AiAccountingLine carries its 1-based SourceRow, so a document maps straight
    // back to its rows in the re-read table.
    public static class AiAccountingSplitter
    {
        public sealed class Result
        {
            public string OkPath;
            public string IssuesPath;
            public int OkDocs;
            public int IssueDocs;
        }

        public static Result Split(string originalPath, AiAccountingBatch batch)
        {
            DataTable table = ReadTable(originalPath);
            int cols = table.Columns.Count;
            int headerRows = AiAccountingColumns.FirstDataRowIndex; // rows above first data row

            var ok = new List<string[]>();
            var issues = new List<string[]>();

            // Header block → both files, verbatim.
            for (int i = 0; i < headerRows && i < table.Rows.Count; i++)
            {
                ok.Add(RowToArray(table.Rows[i], cols));
                issues.Add(RowToArray(table.Rows[i], cols));
            }

            int okDocs = 0, issueDocs = 0;
            foreach (var doc in batch.Documents)
            {
                var target = doc.HasIssues ? issues : ok;
                if (doc.HasIssues) issueDocs++; else okDocs++;

                // Copy the document's rows in source order.
                var rowIdx = new List<int>();
                foreach (var line in doc.Lines) rowIdx.Add(line.SourceRow - 1); // → 0-based
                rowIdx.Sort();
                foreach (int idx in rowIdx)
                    if (idx >= 0 && idx < table.Rows.Count)
                        target.Add(RowToArray(table.Rows[idx], cols));

                target.Add(null); // one blank separator after each document
            }

            string dir = Path.GetDirectoryName(originalPath) ?? "";
            string name = Path.GetFileName(originalPath);
            string okPath = Path.Combine(dir, "OK_" + name);
            string issuesPath = Path.Combine(dir, "Issues_" + name);

            AiAccountingXlsxWriter.Write(okPath, ok);
            AiAccountingXlsxWriter.Write(issuesPath, issues);

            return new Result { OkPath = okPath, IssuesPath = issuesPath, OkDocs = okDocs, IssueDocs = issueDocs };
        }

        private static string[] RowToArray(DataRow row, int cols)
        {
            var arr = new string[cols];
            for (int c = 0; c < cols; c++)
            {
                object v = row[c];
                arr[c] = (v == null || v == System.DBNull.Value) ? null : CellText.Of(v);
            }
            return arr;
        }

        private static DataTable ReadTable(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();
                return ds.Tables.Count > 0 ? ds.Tables[0] : new DataTable();
            }
        }
    }
}
