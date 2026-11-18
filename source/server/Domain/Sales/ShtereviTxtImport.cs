using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SchetiSalesConvertor
{
    // ShtereviTxtImport — CSV-style .txt importer for a fuel-station POS export.
    //
    // The file has NO header row. Each line is semicolon-delimited and encoded
    // in Windows-1251 (CP1251), same as the output the app produces. One line =
    // one product line; an invoice with several products spans several lines
    // that share the same document number — these are AGGREGATED into a single
    // SourceContainer (one output block per invoice).
    //
    // Aggregation spans ALL selected files: if the same DocID appears across
    // multiple files, the lines merge into one invoice (see ImportMany). This is
    // why a user who picks two copies of the same file gets one doubled invoice,
    // not two separate ones.
    //
    // Field map (zero-based, ';'-delimited):
    //   0   doc-type code        1 → Фактура, 2 → Дебитно известие, 3 → Кредитно известие
    //   1   DocID                invoice number
    //   2   RawDocDate           dd.MM.yyyy
    //   3   CounterpartyEIK
    //   4   CounterpartyVAT      may be blank → falls back to EIK (flag raised)
    //   5   CounterpartyName
    //   6   (skip — unknown)
    //   7   (skip — address)
    //   8   (skip — representative)
    //   9   (skip — product code)
    //   10  product name         → collected into Comment
    //   11  (skip — measure, e.g. „л.“ / „бр.“)
    //   12  (skip — quantity × 1000)
    //   13  (skip — unit price × 1000, VAT-inclusive pump price)
    //   14  line total           gross (с ДДС): quantity × unit price
    //   15  RawPaymentType
    //
    // Amounts: the file carries only the gross line total (field 14, с ДДС).
    // Per invoice we sum the gross totals first, then split ONCE so rounding is
    // applied a single time:
    //   Total = Σ(line totals)
    //   Net   = round(Total / 1.2, 2)      (20% standard VAT)
    //   Tax   = Total − Net                (derived, so Net + Tax == Total exactly)
    public class ShtereviTxtImport : IImportStrategy
    {
        // Number of fields up to and including the total column (index 14).
        private const int MinFieldCount = 15; // need at least indices 0..14
        private const decimal VatDivisor = 1.2m;

        // Comment hard-caps at 255 chars to match Form1.CommentMaxLength /
        // OutputGenerator.CommentOutputMaxLength. Aggregating many product names
        // can overflow that, so we truncate at import to avoid producing a row
        // the grid would flag invalid (red) and that would block Generate.
        private const int CommentMaxLength = 255;

        // True when at least one aggregated invoice from the most recent
        // Import/ImportMany call had a blank VAT column and fell back to EIK.
        // Mirrors ExcelDynamicImport.VatFromEikFallback; drives the post-import
        // warning + amber VAT tint.
        public bool VatFromEikFallback { get; private set; }

        // IImportStrategy contract — single file. Delegates to ImportMany so the
        // aggregation logic lives in one place.
        public SourceContainerCollection Import(string filePath)
        {
            return ImportMany(new[] { filePath });
        }

        // Multi-file entry point. Reads every file and aggregates invoices by
        // DocID ACROSS all of them, so duplicate documents in different files
        // are merged into a single invoice.
        public SourceContainerCollection ImportMany(IEnumerable<string> filePaths)
        {
            VatFromEikFallback = false;

            // Group lines by DocID, preserving first-appearance order across all
            // files in the order they were supplied.
            var order = new List<string>();
            var groups = new Dictionary<string, InvoiceAggregate>();

            if (filePaths != null)
            {
                foreach (var path in filePaths)
                {
                    var lines = ReadLines(path);
                    if (lines == null) continue;
                    Accumulate(lines, order, groups);
                }
            }

            return BuildCollection(order, groups);
        }

        // Reads a single file as CP1251. Returns null (and warns) on an IO lock
        // or any read error so the caller can keep processing the other files.
        private static string[] ReadLines(string filePath)
        {
            try
            {
                // CP1251 — Cyrillic counterparty / product names arrive as 1251
                // bytes; reading as UTF-8 would mojibake every name.
                return File.ReadAllLines(filePath, Encoding.GetEncoding(1251));
            }
            catch (IOException)
            {
                MessageBox.Show(
                    "Файлът „" + Path.GetFileName(filePath) + "“ е отворен в друга програма и не може да бъде прочетен.\n\n" +
                    "Моля затворете го и опитайте отново.",
                    "Грешка при достъп до файл",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Accumulate(
            string[] lines,
            List<string> order,
            Dictionary<string, InvoiceAggregate> groups)
        {
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;

                var f = raw.Split(';');
                if (f.Length < MinFieldCount) continue;

                string docId = Field(f, 1);
                if (string.IsNullOrWhiteSpace(docId)) continue;

                InvoiceAggregate agg;
                if (!groups.TryGetValue(docId, out agg))
                {
                    agg = new InvoiceAggregate
                    {
                        DocTypeStr = MapDocType(Field(f, 0)),
                        DocID = docId,
                        RawDocDate = Field(f, 2),
                        CounterpartyEIK = Scrub(Field(f, 3)),
                        CounterpartyVAT = Scrub(Field(f, 4)),
                        CounterpartyName = Field(f, 5),
                        RawPaymentType = Field(f, 15),
                    };
                    groups[docId] = agg;
                    order.Add(docId);
                }

                // A later line may carry the VAT the first one lacked.
                if (string.IsNullOrWhiteSpace(agg.CounterpartyVAT))
                    agg.CounterpartyVAT = Scrub(Field(f, 4));

                agg.TotalGross += CoreParser.SecureDecimal(Field(f, 14));

                string product = Field(f, 10);
                if (!string.IsNullOrWhiteSpace(product))
                {
                    product = product.Trim();
                    if (!agg.Products.Contains(product))
                        agg.Products.Add(product);
                }
            }
        }

        private SourceContainerCollection BuildCollection(
            List<string> order,
            Dictionary<string, InvoiceAggregate> groups)
        {
            var collection = new SourceContainerCollection();

            foreach (var key in order)
            {
                var agg = groups[key];

                // VAT fallback: Счетоводство+ keys partners on VAT, so a blank
                // VAT must never reach the grid — use EIK and flag for review.
                string vat = agg.CounterpartyVAT;
                if (string.IsNullOrWhiteSpace(vat))
                {
                    vat = agg.CounterpartyEIK;
                    VatFromEikFallback = true;
                }

                // Split the summed gross once (single rounding point).
                decimal total = agg.TotalGross;
                decimal net = Math.Round(total / VatDivisor, 2, MidpointRounding.AwayFromZero);
                decimal tax = total - net;

                var item = new SourceContainer
                {
                    DocTypeStr = agg.DocTypeStr,
                    DocID = agg.DocID,
                    RawDocDate = agg.RawDocDate,
                    CounterpartyEIK = agg.CounterpartyEIK,
                    CounterpartyVAT = vat,
                    CounterpartyName = agg.CounterpartyName,
                    RawPaymentType = agg.RawPaymentType,
                    RawAmountNet = net.ToString(CultureInfo.InvariantCulture),
                    RawAmountTax = tax.ToString(CultureInfo.InvariantCulture),
                    RawAmountTotal = total.ToString(CultureInfo.InvariantCulture),
                    Comment = ClampComment(string.Join(", ", agg.Products)),
                };

                collection.Add(item);
            }

            return collection;
        }

        // Truncate to the grid/output Comment cap so aggregated product lists
        // never produce an invalid (over-length) Comment cell.
        private static string ClampComment(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length > CommentMaxLength ? s.Substring(0, CommentMaxLength) : s;
        }

        // Field 0 is a numeric document-type code. Only 1 (Фактура) is confirmed
        // in real data; 2/3 are mapped speculatively to debit/credit notes until
        // the true credit-note code is known. Unknown codes default to Фактура.
        private static string MapDocType(string code)
        {
            switch ((code ?? string.Empty).Trim())
            {
                case "1": return "Фактура";
                case "2": return "Дебитно известие";
                case "3": return "Кредитно известие";
                default:  return "Фактура";
            }
        }

        // Strip spaces / apostrophes / dashes / underscores from EIK & VAT so
        // partner matching in Счетоводство+ is robust (matches BlackSeaSoftware).
        private static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace(" ", "").Replace("'", "").Replace("-", "").Replace("_", "").Trim();
        }

        private static string Field(string[] f, int index)
        {
            if (index < 0 || index >= f.Length) return null;
            return f[index];
        }

        // Mutable per-invoice accumulator used only during parse.
        private class InvoiceAggregate
        {
            public string DocTypeStr;
            public string DocID;
            public string RawDocDate;
            public string CounterpartyEIK;
            public string CounterpartyVAT;
            public string CounterpartyName;
            public string RawPaymentType;
            public decimal TotalGross;
            public readonly List<string> Products = new List<string>();
        }
    }
}
