using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SchetiSalesConvertor.Purchases;

namespace SchetiSalesConvertor.Protocols
{
    // THE протоколи writer — BMScety V3.0, ANSI Windows-1251, CRLF, no trailing
    // newline after the `0` footer. Byte layout spec: Protocols_Output.md.
    //
    // ===== What makes this document different =====
    // A протокол за самоначисляване на ДДС is the only document in the format
    // that lands in BOTH ДДС дневника at once. Its five lines are:
    //
    //   Row 1  header, док. код 09, contragent = the FOREIGN SUPPLIER
    //   Row 2  Дт 4531 / Кт 4532 for the tax — the tax accounts and nothing
    //          else, because no money moves
    //   Prod   дневник ПРОДАЖБИ — начисленият данък (к.14/к.15, or к.13/к.15
    //          for ВОП), plus the к.9/к.10 subtotals
    //   POK    дневник ПОКУПКИ — the same amounts as a deduction (к.10/к.11 at
    //          full credit), which is what nets the СД to zero
    //   STTV   the comment, carrying the number of the invoice this protocol
    //          replaces — the only surviving link back to it
    //
    // ===== One writer per layout =====
    // Only Row 1, Row 2 and STTV are written here. The two diary rows are
    // produced by the code that already owns those layouts:
    //
    //   Prod → OutputGenerator.ProdSlots        (дневник продажби, 25 fields)
    //   POK  → PurchaseFileEmitter.BuildPokRow  (дневник покупки, 15 fields)
    //
    // That is deliberate and load-bearing. Both ledgers have exactly one writer
    // across the whole application, so a future change to either layout reaches
    // the protocols lane for free, and a protocol can never drift into emitting
    // a diary row shaped differently from the sales/purchases ones.
    public static class ProtocolFileEmitter
    {
        private const int OperationNameMaxLength = 30;   // etalon field cap
        private const int CommentMaxLength = 255;

        private static readonly CultureInfo BG = new CultureInfo("bg-BG");

        public static string Generate(ProtocolClient client, ProtocolRowCollection data)
        {
            var prefsForHeader = client?.Preferences ?? new ProtocolPreferences();
            bool v2 = prefsForHeader.OutputVersion != ProtocolPreferences.OutputVersionV3;

            var sb = new StringBuilder();
            sb.AppendCrlf(v2
                ? "Text Export To BMScety V2.0"
                : "Text Export To BMScety V3.0");
            sb.AppendCrlf("BULSTAT=" + PipeSafe(CoreParser.ExtractDigits(client?.Bulstat)));

            var prefs = client?.Preferences ?? new ProtocolPreferences();

            bool skipBg = ProtocolRowCollection.SkipBulgarian(client);

            if (data != null)
            {
                int seq = 0;

                foreach (var row in data.Items)
                {
                    // Skipped WITHOUT advancing seq, so the sequence in the
                    // file has no holes. Two reasons a row is skipped:
                    //
                    //   * no protocol date — the same rule the other two lanes
                    //     apply to an undated document;
                    //   * a БЪЛГАРСКИ counterparty, when the client's rule is on
                    //     — there is nothing to self-charge if the supplier
                    //     charges ДДС itself.
                    //
                    // Renumber applies the same predicate, so a skipped row
                    // burns no protocol number either.
                    if (row == null || !row.IsIncludedInOutput(skipBg)) continue;

                    seq++;

                    sb.AppendCrlf(BuildRow1(seq, row, client, prefs));
                    sb.AppendCrlf(BuildRow2(seq, row, prefs));
                    sb.AppendCrlf(BuildProdRow(seq, row, v2));

                    // „Лични нужди" and anything else the ground marks
                    // EmitPok=false reaches дневник продажби only — there is no
                    // доставка to deduct, so a POK row would be a false claim.
                    if (row.Ground == null || row.Ground.EmitPok)
                        sb.AppendCrlf(BuildPokRow(seq, row, v2));

                    sb.AppendCrlf(BuildSttv(seq, row));
                }
            }

            sb.Append("0"); // footer — no trailing newline
            return sb.ToString();
        }

        // Row 1: {seq}|{docCode}|{protocolNo}|{protocolDate}|{supplierVat}|{accDate}|{folder}|{supplierName}|
        //
        // Note field 5: the counterparty on a протокол is the foreign supplier,
        // NOT the client's own firm. Getting this wrong is the single most
        // common defect in a hand-made protocol import.
        //
        // Field 6 is genuinely independent of field 4 — unlike the sales lane,
        // where AccountingDate is defined to equal DocDate. A protocol is
        // declared in the period it is issued in, not the invoice's period.
        // A row with no accounting date of its own falls back to its own date
        // rather than emitting a blank, which Счетоводство+ rejects.
        private static string BuildRow1(int seq, ProtocolRow row, ProtocolClient client,
                                        ProtocolPreferences prefs)
        {
            string docCode = IntCode(prefs.DocumentTypeCode);
            string no = PipeSafe(row.ProtocolNo);
            string vat = PipeSafe(row.SupplierVat);
            string name = PipeSafe(row.SupplierName);
            DateTime accDate = row.AccountingDate ?? row.ProtocolDate.Value;

            return seq + "|" + docCode + "|" + no + "|" + FormatDate(row.ProtocolDate) + "|"
                 + vat + "|" + FormatDate(accDate) + "|" + FormatFolder(row.FolderId) + "|"
                 + name + "|";
        }

        // Row 2: {seq}|1|{opCode}|D{taxDebit}|||{tax}||K{taxCredit}|||{tax}||
        //
        // Block wire layout is the usual {side+account}|{sub}|{pnomer}|{amount}|
        // {quantity} — here with no sub-account, no pnomer and no quantity on
        // either side, which is what collapses it to the pipe run above.
        //
        // There is nothing to equalize: the debit and the credit are the SAME
        // rounded number by construction, so the ±0.01 nudging both other lanes
        // need (Row2_Equalization.md) has no work to do here.
        //
        // Без право на данъчен кредит swaps the debit: the tax is then a cost,
        // not a receivable from the budget, so 4531 would overstate the
        // client's ДДС claim. Blank setting → fall back to 4531, which keeps a
        // client who never configured it on the previous behaviour.
        private static string BuildRow2(int seq, ProtocolRow row, ProtocolPreferences prefs)
        {
            string debit = row.CreditRight == ProtocolCreditRight.NoCredit
                        && !string.IsNullOrWhiteSpace(prefs.NoCreditDebitAccount)
                ? prefs.NoCreditDebitAccount
                : prefs.TaxDebitAccount;

            string op = IntCode(row.OperationCode);
            string tax = Amt(row.AmountTax);

            return seq + "|1|" + op + "|D" + PipeSafe(debit) + "|||" + tax + "||"
                 + "K" + PipeSafe(prefs.TaxCreditAccount) + "|||" + tax + "||";
        }

        // Prod (дневник продажби): {seq}|1|Prod|{VidStock}|{DDSVid}|{T/F}||{18 slots}|
        // Field 7 (ZVOP_50) is always empty — hence the doubled pipe.
        private static string BuildProdRow(int seq, ProtocolRow row, bool v2)
        {
            var g = row.Ground;

            // Col 4 takes the ПРОДАЖБИ caption. The POK row below takes its own
            // — the two used to share one string.
            string vidStock = CapOperationName(row.OperationNameSales);
            string ddsVid = g != null ? g.ProdDdsVid.ToString(CultureInfo.InvariantCulture) : "";
            string diffBase = row.DifferentBase ? "T" : "F";
            string cols = string.Join("|", Downgrade(ProdSlots(row), v2));

            return seq + "|1|Prod|" + vidStock + "|" + ddsVid + "|" + diffBase + "||" + cols + "|";
        }

        // V3 → V2 for the дневник-продажби slot array.
        //
        // OutputGenerator.ProdSlots always returns the V3 columns 8..25, whose
        // slot 0 IS the чл.163а marker. V2 has no such column: everything from
        // к.9 on sits one position to the LEFT and the row is padded back to
        // the same width. Dropping the head and appending one blank reproduces
        // the accepted V2.0 reference sample exactly — verified field by field
        // against `Protocol Sample/Protocol sample output.txt`.
        //
        // Done HERE and not in OutputGenerator.ProdSlots on purpose: that
        // method is the single writer for дневник продажби across the sales and
        // protocols lanes and sits under a byte-identical regression gate. A
        // version flag inside it would put every sales export at risk for a
        // protocols-only concern.
        internal static string[] Downgrade(string[] v3Slots, bool v2)
        {
            if (!v2 || v3Slots == null || v3Slots.Length == 0) return v3Slots;

            var outSlots = new string[v3Slots.Length];
            for (int i = 1; i < v3Slots.Length; i++)
                outSlots[i - 1] = v3Slots[i];
            outSlots[outSlots.Length - 1] = "";
            return outSlots;
        }

        // The 18 Prod amount slots, from дневник продажби's own writer.
        private static string[] ProdSlots(ProtocolRow row)
        {
            var g = row.Ground;
            int baseCol = g != null ? g.ProdBaseCol : 0;
            int taxCol = g != null ? g.ProdTaxCol : 0;
            string k8a = g != null ? g.K8a : "";

            return OutputGenerator.ProdSlots(
                baseCol, taxCol, row.AmountNet, row.AmountTax, k8a,
                OutputGenerator.IsExcludedFromSubtotals(baseCol));
        }

        // POK (дневник покупки), from дневник покупки's own writer. The credit
        // right picks which of the three amount pairs receives the document:
        //   NoCredit → к.9 (ДО and данък together, as the ledger defines it)
        //   Full     → к.10 + к.11
        //   Partial  → к.12 + к.13
        private static string BuildPokRow(int seq, ProtocolRow row, bool v2)
        {
            var g = row.Ground;

            decimal net = row.AmountNet ?? 0m;
            decimal tax = row.AmountTax ?? 0m;

            decimal noCredit = 0m, fullNet = 0m, fullVat = 0m, partNet = 0m, partVat = 0m;

            switch (row.CreditRight)
            {
                case ProtocolCreditRight.Full:
                    fullNet = net; fullVat = tax;
                    break;
                case ProtocolCreditRight.Partial:
                    partNet = net; partVat = tax;
                    break;
                default:
                    // к.9 is „данъчна основа И данък без право на данъчен
                    // кредит" — one column carrying both, so they are summed
                    // rather than split.
                    noCredit = net + tax;
                    break;
            }

            string v3 = PurchaseFileEmitter.BuildPokRow(
                seq,
                row.OperationNamePurchases,
                g != null ? g.PokDdsVid.ToString(CultureInfo.InvariantCulture) : "",
                row.DifferentBase,
                g != null ? g.K8a : "",
                noCredit, fullNet, fullVat, partNet, partVat);

            return v2 ? DowngradePok(v3) : v3;
        }

        // V3 → V2 for the дневник-покупки row.
        //
        // Three differences from the V3 row PurchaseFileEmitter builds, all
        // read off the accepted V2.0 reference sample:
        //   * field 7 (0-based index 6) is the чл.163а marker — absent in V2,
        //     so every later field shifts one to the left;
        //   * the V2 row is four fields longer at the tail (19 parts vs 16);
        //   * the tag is „Pok", not „POK".
        //
        // The case difference is almost certainly cosmetic — the V3 purchases
        // reference (`VBA Purchases/*.txt`) says „POK" and is accepted — but V2
        // mode exists precisely to reproduce the one file we KNOW was accepted,
        // so it copies it verbatim rather than improving on it.
        //
        // Same reasoning as Downgrade() for why this is not a flag inside
        // PurchaseFileEmitter.BuildPokRow: that writer is shared with both
        // purchases lanes and is under a byte-identical regression gate.
        private const int PokV2PartCount = 19;

        internal static string DowngradePok(string v3Row)
        {
            if (string.IsNullOrEmpty(v3Row)) return v3Row;

            var parts = new List<string>(v3Row.Split('|'));
            if (parts.Count > 6) parts.RemoveAt(6);          // the K8a field
            while (parts.Count < PokV2PartCount) parts.Add("");
            if (parts.Count > 2) parts[2] = "Pok";
            return string.Join("|", parts);
        }

        // STTV: {seq}|1|STTV|{index}|{comment}
        // One STTV row per document, shared by both diary rows.
        private static string BuildSttv(int seq, ProtocolRow row)
        {
            int index = row.Ground != null ? row.Ground.SttvIndex : 0;
            return seq + "|1|STTV|" + index.ToString(CultureInfo.InvariantCulture) + "|"
                 + SanitizeComment(row.Comment);
        }

        // ===== helpers =====

        // Money: bg-BG „0.##", zero and null both blank — the convention every
        // other row in this file family uses.
        //
        // The sign is passed through rather than normalised through ABS. Both
        // other lanes derive the sign from the document type (кредитно известие
        // → negative); a протокол has one document type, so a correction
        // protocol expresses itself by carrying negative amounts, and forcing
        // them positive would silently turn a reversal into a second charge.
        private static string Amt(decimal? v)
        {
            if (!v.HasValue) return "";
            decimal r = Math.Round(v.Value, 2, MidpointRounding.AwayFromZero);
            return r == 0m ? "" : r.ToString("0.##", BG);
        }

        private static string FormatDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : "";
        }

        private static string FormatFolder(decimal v)
        {
            return CoreParser.FormatFolder(v, BG);
        }

        // Numeric codes (док. тип, операция) print as plain integers; a
        // non-numeric code passes through unchanged.
        private static string IntCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";

            decimal d;
            if (decimal.TryParse(raw.Trim().Replace(",", "."), NumberStyles.Any,
                                 CultureInfo.InvariantCulture, out d)
                && d == Math.Truncate(d))
                return ((long)d).ToString(CultureInfo.InvariantCulture);

            return PipeSafe(raw.Trim());
        }

        // „|" is the field separator, so it is stripped from every string that
        // reaches a row. Removed rather than replaced with a space, matching
        // OutputGenerator.PipeSafe.
        private static string PipeSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.IndexOf('|') >= 0 ? s.Replace("|", "") : s;
        }

        private static string CapOperationName(string s)
        {
            s = PipeSafe(s);
            if (s.Length > OperationNameMaxLength) s = s.Substring(0, OperationNameMaxLength);
            return s;
        }

        // Free-form field: pipes removed, newlines collapsed to spaces (they
        // would split the file), capped at 255.
        private static string SanitizeComment(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";

            string s = PipeSafe(raw).Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length > CommentMaxLength) s = s.Substring(0, CommentMaxLength);
            return s;
        }

        // ===== Preview surface =====
        //
        // Everything below exists so the two ledger previews render exactly what
        // Generate would write, without duplicating a single formatting rule.
        // Values come back as the STRINGS that land in the file; the previews
        // parse them back for their totals, so what they sum is provably what
        // ships. Same contract as OutputGenerator's and PurchaseFileEmitter's
        // preview surfaces.

        // The previews mirror the FILE, so they apply the same rule — a row the
        // generate would drop must not appear in a дневник preview claiming it
        // will be declared.
        public static bool PreviewIsEmitted(ProtocolRow row, ProtocolClient client)
        {
            return row != null && row.IsIncludedInOutput(ProtocolRowCollection.SkipBulgarian(client));
        }

        // Does this protocol reach дневник ПОКУПКИ at all?
        public static bool PreviewEmitsPok(ProtocolRow row)
        {
            return row != null && (row.Ground == null || row.Ground.EmitPok);
        }

        // The 18 Prod slots (output columns 8..25) for one row.
        public static string[] PreviewProdSlots(ProtocolRow row)
        {
            if (row == null)
            {
                var empty = new string[OutputGenerator.PreviewLastProdColumn
                                     - OutputGenerator.PreviewFirstProdColumn + 1];
                for (int i = 0; i < empty.Length; i++) empty[i] = "";
                return empty;
            }

            return ProdSlots(row);
        }

        // The POK row split back into its 15 fields — built THROUGH the emitter
        // so the preview can never drift from what is written.
        public static string[] PreviewPok(ProtocolRow row, int seq)
        {
            if (row == null) return null;

            // Always the V3 row. The preview indexes fields by the named
            // PurchaseFileEmitter.Pok* constants, which are V3 positions, and
            // the V2 downgrade is a wire-format shift with identical CONTENT —
            // re-indexing the preview per version would buy nothing and risk
            // reading the wrong column. The one place the two genuinely differ
            // is the чл.163а marker, which V2 cannot carry at all; the preview
            // builder blanks it, and Generate warns.
            string line = BuildPokRow(seq, row, false);
            return line.Substring(0, line.Length - 1).Split('|');
        }

        // Row 1's document-type code as дневник к.3 shows it. Two digits —
        // Row 1 emits the bare int, and the нoменклатура lists „09", which an
        // unpadded „9" reads as a different code.
        public static string PreviewDocTypeCode(ProtocolClient client)
        {
            string code = IntCode(client?.Preferences?.DocumentTypeCode);
            long n;
            return long.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                ? n.ToString("00", CultureInfo.InvariantCulture)
                : code;
        }

        public static decimal? PreviewParseAmount(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return null;
            decimal v;
            return decimal.TryParse(slot, NumberStyles.Any, BG, out v) ? v : (decimal?)null;
        }
    }
}
