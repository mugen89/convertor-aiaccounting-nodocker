using System.Collections.Generic;
using System.Data;
using System.IO;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Splits the ORIGINAL purchases OCR .xlsx into OK_{name} (issue-free docs) and
    // Issues_{name} (problematic docs), preserving the exact file structure so
    // either half re-imports cleanly. Mirror of AiAccountingSplitter; reuses the
    // generic AiAccountingXlsxWriter.
    public static class AiPurchaseSplitter
    {
        public sealed class Result
        {
            public string OkPath;
            public string IssuesPath;
            public int OkDocs;
            public int IssueDocs;
        }

        public static Result Split(string originalPath, AiPurchaseBatch batch)
        {
            DataTable table = ReadTable(originalPath);
            int cols = table.Columns.Count;
            int headerRows = AiPurchaseColumns.FirstDataRowIndex; // rows above first data row

            var ok = new List<string[]>();
            var issues = new List<string[]>();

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

                var rowIdx = new List<int>();
                foreach (var line in doc.Lines) rowIdx.Add(line.SourceRow - 1); // → 0-based
                rowIdx.Sort();
                foreach (int idx in rowIdx)
                    if (idx >= 0 && idx < table.Rows.Count)
                        target.Add(RowToArray(table.Rows[idx], cols));

                target.Add(null); // blank separator after each document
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
