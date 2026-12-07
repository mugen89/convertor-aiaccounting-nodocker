using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using ExcelDataReader;

namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Parses the FOREIGN purchases OCR export (AiForeignPurchaseColumns) into the
    // ordinary AiPurchaseBatch model, so the rest of the purchases lane runs on it
    // unchanged. Differences from AiPurchaseParser, all at read time:
    //
    //   * positions — J/K split and the AI column (see AiForeignPurchaseColumns);
    //   * supplier identifier — K „VAT", falling back to J „ЕИК";
    //   * amounts — the seller's columns W/Y/Z are in the invoice currency (USD on
    //     most rows). The model's total takes AI „Обща сума евро"; base, ДДС and
    //     the credit-split columns are scaled by the same AI / Z ratio so the
    //     editor shows one currency. Row 2 of a foreign document books only the
    //     total (gross), so AI is the one value that reaches the file;
    //   * every document is marked ForeignLayout → Row 1 + Row 2 only;
    //   * the currency U and the untouched Z are kept on the line as well
    //     (Currency / RawCurrencyTotal) — „Валутни операции" books Σ Z beside
    //     the EUR amount (2026-11-16). Nothing else reads them.
    //
    // A non-EUR line with AI empty gets NO total (no rate is guessed); the
    // validator flags it and the user types the EUR amount in the editor.
    public static class AiForeignPurchaseParser
    {
        public static AiPurchaseBatch Parse(string filePath)
        {
            var batch = new AiPurchaseBatch { SourcePath = filePath, ForeignLayout = true };

            using (var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();
                if (ds.Tables.Count == 0) return batch;
                var table = ds.Tables[0];

                CheckLayout(table);

                if (table.Rows.Count > 0)
                {
                    var hdr = table.Rows[0];
                    batch.ClientName = AiAccParse.Norm(AiPurchaseLine.Cell(hdr, 0)); // A1
                    batch.ClientEik = AiAccParse.Norm(AiPurchaseLine.Cell(hdr, 1));  // B1
                }

                var byIndex = new Dictionary<string, AiPurchaseDocument>();

                for (int i = AiPurchaseColumns.FirstDataRowIndex; i < table.Rows.Count; i++)
                {
                    var row = table.Rows[i];
                    if (row == null || IsBlankRow(row)) continue;

                    var line = BuildLine(row, i + 1);
                    string key = AiAccParse.Norm(line.GroupIndex)
                                 ?? AiAccParse.Norm(line.DocNumber)
                                 ?? ("row" + (i + 1));

                    AiPurchaseDocument doc;
                    if (!byIndex.TryGetValue(key, out doc))
                    {
                        doc = new AiPurchaseDocument { ForeignLayout = true };
                        doc.ApplyHeader(line);
                        byIndex[key] = doc;
                        batch.Documents.Add(doc);
                    }

                    doc.AddLine(line);
                }

                foreach (var doc in batch.Documents)
                    doc.ResolveMainOperation();
            }

            AiPurchaseValidator.Validate(batch);
            return batch;
        }

        // Refuse a file that is not the foreign layout. Reading the ordinary
        // export here would put every account two columns off without a single
        // error, so check the two inserted columns' headers (row 3).
        private static void CheckLayout(DataTable table)
        {
            if (IsForeignLayout(table)) return;

            throw new InvalidDataException(
                "Файлът не е във формата за чуждестранни разходи.\n\n"
                + "Очаква се „VAT Номер на Доставчик“ в кол. K и „Обща сума евро“ в кол. AI (ред 3).\n"
                + "За обикновени разходи използвайте „Счетоводство Плюс - Разходи“.");   // web: AI Accounting is „Счетоводство Плюс" in the interface
        }

        // The foreign layout, told by the two inserted columns' headers on row 3:
        // „VAT" in K and „евро" / „EUR" in AI. The ordinary parser refuses a file
        // by the same test (web, 2026-12-07), so the two lanes cannot disagree on
        // which export is whose.
        internal static bool IsForeignLayout(DataTable table)
        {
            DataRow hdr = table.Rows.Count > AiForeignPurchaseColumns.HeaderRowIndex
                ? table.Rows[AiForeignPurchaseColumns.HeaderRowIndex]
                : null;

            string vat = Header(hdr, AiForeignPurchaseColumns.SupplierVat);
            string eur = Header(hdr, AiForeignPurchaseColumns.TotalEur);

            return vat.IndexOf("VAT", StringComparison.OrdinalIgnoreCase) >= 0
                && (eur.IndexOf("евро", StringComparison.OrdinalIgnoreCase) >= 0
                    || eur.IndexOf("EUR", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string Header(DataRow hdr, int index)
        {
            return (AiPurchaseLine.Cell(hdr, index) ?? "").Replace("\n", " ");
        }

        private static bool IsBlankRow(DataRow row)
        {
            return AiAccParse.Norm(AiPurchaseLine.Cell(row, AiPurchaseColumns.GroupIndex)) == null
                && AiAccParse.Norm(AiPurchaseLine.Cell(row, AiPurchaseColumns.DocNumber)) == null;
        }

        private static AiPurchaseLine BuildLine(DataRow row, int sourceRow)
        {
            Func<int, string> c = i => AiPurchaseLine.Cell(row, i);

            var line = new AiPurchaseLine
            {
                SourceRow      = sourceRow,
                // A..I are where the ordinary export has them.
                GroupIndex     = c(AiPurchaseColumns.GroupIndex),
                DocCode        = c(AiPurchaseColumns.DocCode),
                RawDocDate     = c(AiPurchaseColumns.DocDate),
                TaxPeriod      = c(AiPurchaseColumns.TaxPeriod),
                SupplierName   = c(AiPurchaseColumns.SupplierName),
                SupplierVat    = AiAccParse.Norm(c(AiForeignPurchaseColumns.SupplierVat))
                                 ?? AiAccParse.Norm(c(AiForeignPurchaseColumns.SupplierEik)),

                AcctCode       = c(AiForeignPurchaseColumns.AcctCode),
                AcctName       = c(AiForeignPurchaseColumns.AcctName),
                AnalyticCode   = c(AiForeignPurchaseColumns.AnalyticCode),
                AnalyticName   = c(AiForeignPurchaseColumns.AnalyticName),
                Kind           = c(AiForeignPurchaseColumns.Kind),
                Article        = c(AiForeignPurchaseColumns.Article),
                RawQuantity    = c(AiForeignPurchaseColumns.Quantity),
                Treatment      = c(AiForeignPurchaseColumns.Treatment),
                RawNoDiary     = c(AiForeignPurchaseColumns.NoDiary),

                Payment        = c(AiForeignPurchaseColumns.Payment),
                PayableAccount = c(AiForeignPurchaseColumns.PayableAccount),
                CashAccount    = c(AiForeignPurchaseColumns.CashAccount),
                OperationCode  = c(AiForeignPurchaseColumns.OperationCode),
                OperationName  = c(AiForeignPurchaseColumns.OperationName),
                CashOpCode     = c(AiForeignPurchaseColumns.CashOpCode),
                CashOpName     = c(AiForeignPurchaseColumns.CashOpName),
                Comment        = c(AiForeignPurchaseColumns.Comment),
                FolderCode     = c(AiForeignPurchaseColumns.FolderCode),

                // The invoice's own currency and total, before the EUR conversion.
                Currency         = c(AiForeignPurchaseColumns.Currency),
                RawCurrencyTotal = c(AiForeignPurchaseColumns.SellerTotal),
            };
            // D — Greek letters in Latin (web, 2026-12-03), before the grouping.
            line.SetDocNumber(c(AiPurchaseColumns.DocNumber));

            decimal? factor = ApplyEurAmounts(line,
                c(AiForeignPurchaseColumns.Currency),
                c(AiForeignPurchaseColumns.SellerVat),
                c(AiForeignPurchaseColumns.SellerTotal),
                c(AiForeignPurchaseColumns.TotalEur));

            line.RawNoCredit = Scaled(c(AiForeignPurchaseColumns.NoCredit), factor);
            line.RawFullNet  = Scaled(c(AiForeignPurchaseColumns.FullCreditNet), factor);
            line.RawFullVat  = Scaled(c(AiForeignPurchaseColumns.FullCreditVat), factor);
            line.RawPartNet  = Scaled(c(AiForeignPurchaseColumns.PartialCreditNet), factor);
            line.RawPartVat  = Scaled(c(AiForeignPurchaseColumns.PartialCreditVat), factor);
            return line;
        }

        // total := AI (or Z when the line is already in EUR and AI is empty);
        // ДДС := Y × AI / Z, and base := total − ДДС, so base + ДДС == total to
        // the cent. With no ratio (Z empty or 0) the total is all base. Returns
        // the ratio for the credit-split columns, null when there is none.
        private static decimal? ApplyEurAmounts(AiPurchaseLine line,
            string currency, string rawVat, string rawTotal, string rawEur)
        {
            decimal? total = AiAccParse.Dec(rawTotal);
            decimal? eur = AiAccParse.Dec(rawEur);
            decimal? vat = AiAccParse.Dec(rawVat);

            if (eur == null && IsEuro(currency)) eur = total;

            decimal? factor = (eur != null && total != null && total.Value != 0m)
                ? eur.Value / total.Value
                : (decimal?)null;

            if (eur == null)
            {
                // No EUR amount and no safe way to get one → leave the amounts
                // empty; the validator asks for the total.
                line.RawSellerBase = null;
                line.RawSellerVat = null;
                line.RawSellerTotal = null;
                return null;
            }

            decimal eurVat = factor.HasValue && vat.HasValue ? Round2(vat.Value * factor.Value) : 0m;
            line.RawSellerTotal = Str(eur.Value);
            line.RawSellerVat = Str(eurVat);
            line.RawSellerBase = Str(eur.Value - eurVat);
            return factor;
        }

        private static string Scaled(string raw, decimal? factor)
        {
            decimal? v = AiAccParse.Dec(raw);
            if (v == null) return raw;                 // "-" / blank / text: as-is
            if (factor == null) return raw;
            return Str(Round2(v.Value * factor.Value));
        }

        // Also AiPurchaseDocument's test of a document's currency, so the parse
        // (which amounts are EUR already) and „Валутни операции" (which documents
        // book a currency amount) can never disagree.
        internal static bool IsEuro(string currency)
        {
            string c = AiAccParse.Norm(currency);
            if (c == null) return true; // no currency stated → the amounts are EUR
            return c.Equals("EUR", StringComparison.OrdinalIgnoreCase)
                || c.Equals("ЕВРО", StringComparison.OrdinalIgnoreCase)
                || c == "€";
        }

        private static decimal Round2(decimal v)
        {
            return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }

        private static string Str(decimal v)
        {
            return v.ToString("0.############", CultureInfo.InvariantCulture);
        }
    }
}
