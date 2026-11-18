using System;
using System.Globalization;
using System.Text;
using SchetiSalesConvertor.Purchases;
using ProtocolEmitter = global::SchetiSalesConvertor.Protocols.ProtocolFileEmitter;
using ProtocolPresets = global::SchetiSalesConvertor.Protocols.ProtocolMarkerPresets;

namespace SchetiSalesConvertor.AiAccounting.Protocols
{
    // Writes the BMScety протоколи file for the AI lane — the SAME five-line
    // document the licensed module emits (Protocols_Module.md), from rows whose
    // ledger cells were chosen by the OCR instead of by a маркер:
    //
    //   Row 1  {seq}|{docCode}|{protocolNo}|{protocolDate}|{id}|{accDate}|{folder}|{name}|
    //   Row 2  {seq}|1|{op}|D{4531}|||{tax}||K{4532}|||{tax}||
    //   Prod   дневник продажби — OutputGenerator.ProdSlots (к.9/к.10 totals included)
    //   POK    дневник покупки  — PurchaseFileEmitter.BuildPokRow
    //   STTV   {seq}|1|STTV|5|ф. {invoice №}
    //
    // No diary layout is written here. Both ledgers keep their ONE writer, and
    // the V2.0 shape comes from ProtocolFileEmitter's own downgrade, so this
    // lane cannot drift from the licensed one. The ДДСВид / STTV constants are
    // the licensed module's too (6 / 5 / 3 in every protocol seen so far).
    internal static class AiProtocolOutput
    {
        private const int OperationNameMaxLength = 30;
        private const int CommentMaxLength = 255;
        private static readonly CultureInfo BG = new CultureInfo("bg-BG");

        public static string Generate(AiProtocolBatch batch, AiProtocolSettings s, out int written)
        {
            written = 0;
            var sb = new StringBuilder();
            sb.AppendCrlf(s.V3 ? "Text Export To BMScety V3.0" : "Text Export To BMScety V2.0");
            sb.AppendCrlf("BULSTAT=" + PipeSafe(CoreParser.ExtractDigits(s.Bulstat)));

            // Excluded rows and rows that still carry an issue are skipped
            // WITHOUT advancing seq or the № — the file has no holes.
            int seq = 0;
            foreach (var row in AiProtocolValidator.OutputOrder(batch, s))
            {
                seq++;
                sb.AppendCrlf(BuildRow1(seq, row, s));
                sb.AppendCrlf(BuildRow2(seq, row, s));
                sb.AppendCrlf(BuildProdRow(seq, row, s));
                if (row.Pok.Present) sb.AppendCrlf(BuildPokRow(seq, row, s));
                sb.AppendCrlf(BuildSttv(seq, row, s));
            }

            written = seq;
            sb.Append("0"); // footer — no trailing newline
            return sb.ToString();
        }

        private static string BuildRow1(int seq, AiProtocolRow row, AiProtocolSettings s)
        {
            string docCode = IntCode(AiAccParse.Norm(row.DocCode) ?? s.DefaultDocCode);
            string no = PipeSafe(row.OutputNo);
            string id = PipeSafe(row.Identifier);
            string name = PipeSafe(AiAccParse.Norm(row.Name));
            DateTime accDate = row.AccountingDate ?? row.ProtocolDate.Value;

            return seq + "|" + docCode + "|" + no + "|" + FormatDate(row.ProtocolDate) + "|"
                 + id + "|" + FormatDate(accDate) + "|" + PipeSafe(AiAccParse.Norm(s.Folder)) + "|"
                 + name + "|";
        }

        // The tax is the one CHARGED — дневник продажби's. Without a right to
        // credit (к.9, or no POK row at all) it is a cost, so the debit moves to
        // the no-credit account when one is set.
        private static string BuildRow2(int seq, AiProtocolRow row, AiProtocolSettings s)
        {
            bool noCredit = row.NoCredit || !row.Pok.Present;
            string debit = noCredit && AiAccParse.Norm(s.NoCreditDebitAccount) != null
                ? s.NoCreditDebitAccount
                : s.TaxDebitAccount;

            string tax = Amt(row.Prod.Tax);
            return seq + "|1|" + IntCode(row.OperationCode) + "|D" + PipeSafe(AiAccParse.Norm(debit)) + "|||" + tax + "||"
                 + "K" + PipeSafe(AiAccParse.Norm(s.TaxCreditAccount)) + "|||" + tax + "||";
        }

        // The V3 Prod amount slots — what BuildProdRow writes before the V2
        // downgrade. Shared with the дневник продажби preview.
        internal static string[] ProdSlotsOf(AiProtocolRow row)
        {
            return OutputGenerator.ProdSlots(
                row.Prod.BaseCell, row.Prod.TaxCell, row.Prod.Base, row.Prod.Tax, "",
                OutputGenerator.IsExcludedFromSubtotals(row.Prod.BaseCell));
        }

        private static string BuildProdRow(int seq, AiProtocolRow row, AiProtocolSettings s)
        {
            var slots = ProdSlotsOf(row);

            string cols = string.Join("|", ProtocolEmitter.Downgrade(slots, !s.V3));
            return seq + "|1|Prod|" + CapOperationName(row.NameSales) + "|"
                 + ProtocolPresets.ProdDdsVidConst.ToString(CultureInfo.InvariantCulture) + "|T||" + cols + "|";
        }

        private static string BuildPokRow(int seq, AiProtocolRow row, AiProtocolSettings s)
        {
            string v3 = PokRowV3(seq, row);
            return s.V3 ? v3 : ProtocolEmitter.DowngradePok(v3);
        }

        // The POK row split into fields, always V3 — the preview indexes it by
        // the PurchaseFileEmitter.Pok* positions (same choice as the licensed
        // ProtocolFileEmitter.PreviewPok; V2 is a wire shift of the same content).
        internal static string[] PreviewPok(int seq, AiProtocolRow row)
        {
            string line = PokRowV3(seq, row);
            return line.Substring(0, line.Length - 1).Split('|');
        }

        private static string PokRowV3(int seq, AiProtocolRow row)
        {
            decimal b = row.Pok.Base ?? 0m;
            decimal t = row.Pok.Tax ?? 0m;
            decimal noCredit = 0m, fullNet = 0m, fullVat = 0m, partNet = 0m, partVat = 0m;

            switch (row.Pok.BaseCell)
            {
                case 9:  noCredit = b + t; break;   // к.9 carries ДО и данък together
                case 10: fullNet = b; fullVat = t; break;
                case 12: partNet = b; partVat = t; break;
            }

            return PurchaseFileEmitter.BuildPokRow(
                seq, row.NamePurchases,
                ProtocolPresets.PokDdsVidConst.ToString(CultureInfo.InvariantCulture),
                true, "", noCredit, fullNet, fullVat, partNet, partVat);
        }

        // Row 1's code as the дневник к.3 shows it — two digits („09").
        internal static string PreviewDocTypeCode(AiProtocolRow row, AiProtocolSettings s)
        {
            string code = IntCode(AiAccParse.Norm(row.DocCode) ?? s.DefaultDocCode);
            long n;
            return long.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                ? n.ToString("00", CultureInfo.InvariantCulture)
                : code;
        }

        private static string BuildSttv(int seq, AiProtocolRow row, AiProtocolSettings s)
        {
            return seq + "|1|STTV|" + ProtocolPresets.SttvIndexConst.ToString(CultureInfo.InvariantCulture) + "|"
                 + SanitizeComment(BuildComment(row, s));
        }

        public static string BuildComment(AiProtocolRow row, AiProtocolSettings s)
        {
            string no = AiAccParse.Norm(row.InvoiceNo);
            if (no == null) return "";
            string c = (s.CommentPrefix ?? "") + no;
            if (s.CommentWithInvoiceDate && row.InvoiceDate.HasValue)
                c += " от " + FormatDate(row.InvoiceDate);
            return c;
        }

        // ===== helpers (same conventions as ProtocolFileEmitter) =====

        private static string Amt(decimal? v)
        {
            if (!v.HasValue) return "";
            decimal r = Math.Round(v.Value, 2, MidpointRounding.AwayFromZero);
            return r == 0m ? "" : r.ToString("0.##", BG);
        }

        private static string FormatDate(DateTime? d)
            => d.HasValue ? d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";

        private static string IntCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            decimal d;
            if (decimal.TryParse(raw.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out d)
                && d == Math.Truncate(d))
                return ((long)d).ToString(CultureInfo.InvariantCulture);
            return PipeSafe(raw.Trim());
        }

        private static string PipeSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.IndexOf('|') >= 0 ? s.Replace("|", "") : s;
        }

        private static string CapOperationName(string s)
        {
            s = PipeSafe(AiAccParse.Norm(s));
            return s.Length > OperationNameMaxLength ? s.Substring(0, OperationNameMaxLength) : s;
        }

        private static string SanitizeComment(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = PipeSafe(raw).Replace('\r', ' ').Replace('\n', ' ');
            return s.Length > CommentMaxLength ? s.Substring(0, CommentMaxLength) : s;
        }
    }
}
