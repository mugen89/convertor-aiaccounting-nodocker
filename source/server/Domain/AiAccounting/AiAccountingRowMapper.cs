using System.Data;

namespace SchetiSalesConvertor.AiAccounting
{
    // Shared column-mapping for both AI Accounting parsers (synthetic = one row
    // per document, analytic = many rows per document). Reads strictly by
    // POSITION (AiAccountingColumns) — never by header text, which drifts in the
    // AI..AR region (see Ai_Accounting.md).
    internal static class AiAccountingRowMapper
    {
        // Map one worksheet DataRow to a fully-populated line.
        public static AiAccountingLine BuildLine(DataRow row, int sourceRow)
        {
            var line = new AiAccountingLine
            {
                SourceRow           = sourceRow,
                GroupIndex          = Cell(row, AiAccountingColumns.GroupIndex),
                DocType             = Cell(row, AiAccountingColumns.DocType),
                DocCode             = Cell(row, AiAccountingColumns.DocCode),
                RawDocDate          = Cell(row, AiAccountingColumns.DocDate),
                RawUploadDate       = Cell(row, AiAccountingColumns.UploadDate),
                RawFirstExportDate  = Cell(row, AiAccountingColumns.FirstExportDate),
                TaxPeriod           = Cell(row, AiAccountingColumns.TaxPeriod),
                CounterpartyName    = Cell(row, AiAccountingColumns.CounterpartyName),
                CounterpartyVat     = Cell(row, AiAccountingColumns.CounterpartyVat),
                RevenueAcctCode     = Cell(row, AiAccountingColumns.RevenueAcctCode),
                RevenueAcctName     = Cell(row, AiAccountingColumns.RevenueAcctName),
                AnalyticCode        = Cell(row, AiAccountingColumns.AnalyticCode),
                AnalyticName        = Cell(row, AiAccountingColumns.AnalyticName),
                RawPostingDate      = Cell(row, AiAccountingColumns.PostingDate),
                Kind                = Cell(row, AiAccountingColumns.Kind),
                Article             = Cell(row, AiAccountingColumns.Article),
                RawQuantity         = Cell(row, AiAccountingColumns.Quantity),
                Currency            = Cell(row, AiAccountingColumns.Currency),
                RawUnitPrice        = Cell(row, AiAccountingColumns.UnitPrice),
                RawSellerBase       = Cell(row, AiAccountingColumns.SellerBase),
                RawSellerVatPercent = Cell(row, AiAccountingColumns.SellerVatPercent),
                RawSellerVat        = Cell(row, AiAccountingColumns.SellerVat),
                RawSellerTotal      = Cell(row, AiAccountingColumns.SellerTotal),
                VatKind             = Cell(row, AiAccountingColumns.VatKind),
                JournalCell         = Cell(row, AiAccountingColumns.JournalCell),
                RawBase20           = Cell(row, AiAccountingColumns.Base20),
                RawVat20            = Cell(row, AiAccountingColumns.Vat20),
                RawBase9            = Cell(row, AiAccountingColumns.Base9),
                RawVat9             = Cell(row, AiAccountingColumns.Vat9),
                RawBaseICS          = Cell(row, AiAccountingColumns.BaseICS),
                RawBase0            = Cell(row, AiAccountingColumns.Base0),
                RawBaseIntlTransport= Cell(row, AiAccountingColumns.BaseIntlTransport),
                RawBaseUntaxedEU    = Cell(row, AiAccountingColumns.BaseUntaxedEU),
                RawBaseUntaxedNonEU = Cell(row, AiAccountingColumns.BaseUntaxedNonEU),
                RawBaseExempt       = Cell(row, AiAccountingColumns.BaseExempt),
                PaymentMethod       = Cell(row, AiAccountingColumns.PaymentMethod),
                DebitAccount        = Cell(row, AiAccountingColumns.DebitAccount),
                CashAccount         = Cell(row, AiAccountingColumns.CashAccount),
                CreditOpCode        = Cell(row, AiAccountingColumns.CreditOpCode),
                CreditOpName        = Cell(row, AiAccountingColumns.CreditOpName),
                CashOpCode          = Cell(row, AiAccountingColumns.CashOpCode),
                CashOpName          = Cell(row, AiAccountingColumns.CashOpName),
                Comment             = Cell(row, AiAccountingColumns.Comment),
                FolderCode          = Cell(row, AiAccountingColumns.FolderCode),
                OperationName       = Cell(row, AiAccountingColumns.OperationName),
            };
            // D — Greek letters in Latin (web, 2026-12-03), before the grouping.
            line.SetDocNumber(Cell(row, AiAccountingColumns.DocNumber));
            return line;
        }

        // Stamp the document's header (repeated across lines) from one line.
        public static void ApplyDocHeader(AiAccountingDocument doc, AiAccountingLine line)
        {
            doc.DocumentIndex    = AiAccParse.Norm(line.GroupIndex);
            doc.DocType          = line.DocType;
            doc.DocCode          = line.DocCode;
            doc.DocNumber        = line.DocNumber;
            doc.DocNumberGreek   = line.DocNumberGreek;   // web, 2026-12-03
            doc.RawDocDate       = line.RawDocDate;
            doc.TaxPeriod        = line.TaxPeriod;
            doc.CounterpartyName = line.CounterpartyName;
            doc.CounterpartyVat  = line.CounterpartyVat;
            doc.PaymentMethod    = line.PaymentMethod;
            doc.DebitAccount     = line.DebitAccount;
            doc.FolderCode       = line.FolderCode;
        }

        // Add a line to the document and fold it into its credit account.
        public static void FoldLine(AiAccountingDocument doc, AiAccountingLine line)
        {
            doc.Lines.Add(line);
            FoldInto(doc, line);
        }

        // Fold an already-added line into its credit account WITHOUT adding it to
        // doc.Lines. Used both by FoldLine and by Document.Recompute (which
        // re-folds existing lines after the user edits values in the fix form).
        // Account identity = credit GL account (col K) + analytic (col M); the
        // statement operation comes from col AO / AP (first occurrence wins).
        public static void FoldInto(AiAccountingDocument doc, AiAccountingLine line)
        {
            doc.UpsertAccount(
                mainCode:      AiAccParse.Norm(line.RevenueAcctCode), // K
                mainName:      AiAccParse.Norm(line.RevenueAcctName), // L
                subCode:       AiAccParse.Norm(line.AnalyticCode),    // M
                subName:       AiAccParse.Norm(line.AnalyticName),    // N
                operationCode: AiAccParse.Norm(line.CreditOpCode),    // AO
                operationName: AiAccParse.Norm(line.CreditOpName),    // AP
                baseAmt:       line.SellerBase,                       // V
                vat:           line.SellerVat,                        // X
                total:         line.SellerTotal,                      // Y
                quantity:      line.Quantity);                        // S
        }

        // A blank separator row carries neither a document index nor a number.
        public static bool IsBlankRow(DataRow row)
        {
            return AiAccParse.Norm(Cell(row, AiAccountingColumns.GroupIndex)) == null
                && AiAccParse.Norm(Cell(row, AiAccountingColumns.DocNumber)) == null;
        }

        // Client identity from the OCR header: A1 = name, B1 = EIK.
        public static void ReadClientHeader(AiAccountingBatch batch, DataTable table)
        {
            if (table.Rows.Count == 0) return;
            var hdr = table.Rows[0];
            batch.ClientName = AiAccParse.Norm(Cell(hdr, AiAccountingColumns.GroupIndex)); // A1
            batch.ClientEik = AiAccParse.Norm(Cell(hdr, AiAccountingColumns.DocType));      // B1
        }

        public static string Cell(DataRow row, int index)
        {
            if (row == null || index < 0 || index >= row.ItemArray.Length) return null;
            return CellText.Of(row[index]);
        }
    }
}
