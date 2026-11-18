using System.Collections.Generic;
using System.IO;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting
{
    // Parses "AI Acc Analitic.xlsx" into an AiAccountingBatch.
    //
    // Analytic = MANY ROWS PER DOCUMENT (line items), grouped by column A
    // (document index), with blank separator rows between documents. Same column
    // contract as the synthetic file (shared via AiAccountingRowMapper); the only
    // difference is the grouping. Each document's lines fold into one credit
    // account per distinct (col K + col M); ResolveMainOperation then picks the
    // biggest-sum account's operation for the statement.
    public static class AiAccountingAnaliticParser
    {
        public static AiAccountingBatch Parse(string filePath)
        {
            var batch = new AiAccountingBatch { SourcePath = filePath };

            using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();
                if (ds.Tables.Count == 0) return batch;
                var table = ds.Tables[0];

                AiAccountingRowMapper.ReadClientHeader(batch, table);

                // Group consecutive non-blank rows by their column-A index.
                var byIndex = new Dictionary<string, AiAccountingDocument>();

                for (int i = AiAccountingColumns.FirstDataRowIndex; i < table.Rows.Count; i++)
                {
                    var row = table.Rows[i];
                    if (row == null || AiAccountingRowMapper.IsBlankRow(row)) continue;

                    var line = AiAccountingRowMapper.BuildLine(row, i + 1);
                    string key = AiAccParse.Norm(line.GroupIndex) ?? AiAccParse.Norm(line.DocNumber) ?? ("row" + (i + 1));

                    AiAccountingDocument doc;
                    if (!byIndex.TryGetValue(key, out doc))
                    {
                        doc = new AiAccountingDocument();
                        AiAccountingRowMapper.ApplyDocHeader(doc, line); // header from the first line of the group
                        byIndex[key] = doc;
                        batch.Documents.Add(doc); // preserve first-seen order
                    }

                    AiAccountingRowMapper.FoldLine(doc, line);
                }

                foreach (var doc in batch.Documents)
                    doc.ResolveMainOperation();
            }

            AiAccountingValidator.Validate(batch);
            return batch;
        }
    }
}
