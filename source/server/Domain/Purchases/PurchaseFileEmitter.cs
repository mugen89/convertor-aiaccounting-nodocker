using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SchetiSalesConvertor.AiAccounting;

namespace SchetiSalesConvertor.Purchases
{
    // THE purchases writer. Single source of truth for the BMScety V3.0
    // purchases byte layout, shared by both producing lanes via
    // IPurchaseEmitDocument (see that file for why).
    //
    // Lifted verbatim out of AiAccounting.Purchases.AiPurchaseOutput, which now
    // delegates here — the logic below is byte-identical to what shipped, and is
    // regression-tested against VBA Purchases/Refferences.txt.
    //
    // Mirror of the sales generator, INVERTED:
    //   Row 2 = N DEBIT blocks (one per expense/goods account = Σ net, plus a
    //           single D4531 input-VAT block = Σ tax) against ONE credit
    //           K{payable} (= Σ gross) carrying the "PN" + "$" markers.
    //   Row 3 = the PURCHASES diary ("POK"), a distinct 15-field layout.
    //   Cash  = inverted second statement D{payable}/K{cash} when paid "В брой".
    //
    // Layout spec: Scheti_Purchase_Output.md. Domain: Purchase_Specifics.md.
    public static class PurchaseFileEmitter
    {
        private const string TaxAccount = "4531";          // input VAT (debit)
        private const string CreditOperationType = "PN";   // purchase op-type marker
        private const int OperationNameMaxLength = 30;     // etalon field cap
        private const int CommentMaxLength = 255;

        // Beyond this the debits genuinely don't reconcile with the credit and we
        // refuse to fudge — see EqualizeDebits.
        private const decimal EqualizeToleranceLeva = 0.05m;

        public static string Generate(
            string clientEik,
            IEnumerable<IPurchaseEmitDocument> documents,
            PurchaseEmitOptions options)
        {
            var opt = options ?? new PurchaseEmitOptions();

            var sb = new StringBuilder();
            sb.AppendCrlf("Text Export To BMScety V3.0");
            sb.AppendCrlf("BULSTAT=" + PipeSafe(AiAccParse.Norm(clientEik)));

            if (documents != null)
            {
                int seq = 0;
                foreach (var doc in documents)
                {
                    if (doc == null) continue;

                    DateTime? docDate = AiAccParse.Date(doc.RawDocDate);
                    if (docDate == null) continue; // skip undated docs (no seq advance)

                    seq++;
                    // FOREIGN counterparty. Decided ONCE: it changes Row 2's
                    // shape as well as whether the document continues past it.
                    bool headerOnly = IsHeaderOnly(doc, opt);

                    sb.AppendCrlf(BuildRow1(seq, doc, docDate.Value, opt.AccountingDateEqualsDocDate));
                    sb.AppendCrlf(BuildRow2(seq, doc, opt, headerOnly));

                    // FOREIGN counterparty → the document stops here. The VAT is
                    // self-charged through a separate „протокол за
                    // самоначисляване на ДДС" import, so neither the diary rows
                    // nor the cash settlement belong to this document.
                    if (headerOnly) continue;

                    // A document outside the ДДС дневник ("без ДДС дневник" on the
                    // OCR lane, "Не влиза в дневник покупки" on the licensed one)
                    // omits the POK diary row — dropped, not blanked.
                    //
                    // The STTV row survives. VBA OBJ_Invoice.Row_Builder builds
                    // Scheti_Comment_Row unconditionally and Printable omits only
                    // Scheti_Row_3:
                    //
                    //     If Not Me.Exception_NO_DDS Then
                    //         ... Row_1 & Row_2 & Row_3 & Comment_Row
                    //     Else
                    //         ... Row_1 & Row_2 &          Comment_Row
                    //
                    // Row 1 / Row 2 / cash are unaffected either way.
                    //
                    // Exception: the AI purchases lane drops STTV as well for a
                    // "без ДДС дневник" document (doc.EmitSttv = false,
                    // 2026-11-11). The licensed lanes keep it.
                    if (doc.EmitRow3) sb.AppendCrlf(BuildRow3(seq, doc));
                    if (doc.EmitSttv) sb.AppendCrlf(BuildSttv(seq, doc));

                    if (doc.IsCash)
                        sb.AppendCrlf(BuildCashStatement(seq, doc, opt.IncludeQuantities));
                }
            }

            sb.Append("0"); // footer — no trailing newline
            return sb.ToString();
        }

        // Emit Row 1 + Row 2 only? True when the switch is on AND the document's
        // ДДС № is not a Bulgarian one. Exposed so the preview can mark exactly
        // the documents the file will truncate, without restating the rule.
        public static bool IsHeaderOnly(IPurchaseEmitDocument doc, PurchaseEmitOptions options)
        {
            if (doc == null) return false;
            var opt = options ?? new PurchaseEmitOptions();
            if (!opt.ForeignHeaderOnly) return false;

            // A per-document override beats the rule — the user looked at this
            // counterparty and said so. null = derive from the ДДС №.
            bool bulgarian = doc.IsBulgarianOverride
                          ?? PurchaseCounterpartyOrigin.IsBulgarian(doc.SupplierVat);

            return !bulgarian;
        }

        // Row 1: {seq}|{docCode}|{docNum}|{docDate}|{VAT}|{accDate}|{folder}|{name}|
        private static string BuildRow1(int seq, IPurchaseEmitDocument doc, DateTime docDate, bool forceDocDate)
        {
            string docCode = IntCode(doc.DocCode);
            string docNum = PipeSafe(AiAccParse.Norm(doc.DocNumber));
            string vat = PipeSafe(AiAccParse.Norm(doc.SupplierVat));
            string name = PipeSafe(AiAccParse.Norm(doc.SupplierName));
            string folder = IntCode(doc.FolderCode);

            // A date the user STAMPED on the row wins over both the client
            // preference and the данъчен-период derivation — it is the whole
            // point of the „Задай сч. дата“ setter. Blank (the OCR lane
            // always, the licensed one until the setter is used) falls straight
            // through to the historical behaviour.
            DateTime? stamped = AiAccParse.Date(doc.RawAccountingDate);

            DateTime accDate = stamped.HasValue
                ? stamped.Value.Date
                : forceDocDate
                    ? docDate
                    : AiAccParse.ResolveAccountingDate(docDate, doc.TaxPeriod).Date;

            return seq + "|" + docCode + "|" + docNum + "|" + FormatDate(docDate) + "|"
                 + vat + "|" + FormatDate(accDate) + "|" + folder + "|" + name + "|";
        }

        // Row 2: {seq}|1|{opCode}| N debit blocks | [D4531] | K{payable} |
        //
        // `headerOnly` — a чужд контрагент — changes the statement's SHAPE,
        // not just how far the document goes:
        //
        //   * NO D4531. There is no deductible входящ ДДС on this invoice. The
        //     ДДС is self-charged, and BOTH its sides are booked by the
        //     протокол за самоначисляване. Booking 4531 here as well would
        //     claim the credit twice.
        //   * The expense debits carry the GROSS, not the net. With the tax
        //     block gone the debits still have to reach the same credit
        //     K{payable} = Σ gross — and on a foreign supply, where no Bulgarian
        //     ДДС is charged on the invoice at all, the gross IS the cost.
        //
        // Together they keep the statement balanced by construction:
        // Σ gross debits == Σ gross credit, leaving EqualizeDebits nothing to
        // reconcile beyond ordinary rounding.
        private static string BuildRow2(int seq, IPurchaseEmitDocument doc, PurchaseEmitOptions opt, bool headerOnly)
        {
            // Gather amounts, round to 2 dp, and equalize the debits against the
            // single credit (the tax block is rounded but not nudged).
            var exp = new List<ExpenseBlock>();
            foreach (var acc in doc.EmitAccounts)
            {
                decimal amount = headerOnly ? acc.Gross : acc.Net;
                exp.Add(new ExpenseBlock { Acc = acc, Rounded = Round2(amount), Remainder = amount - Round2(amount) });
            }

            decimal taxRounded = Round2(doc.SumTax);
            decimal creditRounded = Round2(doc.SumGross);

            // A foreign document books no input VAT, whatever its treatment says.
            bool emitTax = doc.DdsAccountExists && !headerOnly;

            if (opt.EqualizeRow2)
                EqualizeDebits(exp, emitTax ? taxRounded : 0m, creditRounded);

            var blocks = new List<string>();

            // Debit: one block per expense/goods account.
            // Layout per block: {D acct}|{sub}|{pnomer}|{net}|{qty}
            foreach (var e in exp)
            {
                string sub = PipeSafe(e.Acc.SubAccount);
                string qty = opt.IncludeQuantities ? Qty(e.Acc.Quantity) : "";
                blocks.Add("D" + PipeSafe(e.Acc.AccountCode) + "|" + sub + "||" + Amt(e.Rounded) + "|" + qty);
            }

            // Input-VAT: a single D4531 block for the document's Σ tax (no sub /
            // pnomer / quantity). Rounded normally, never nudged.
            if (emitTax)
                blocks.Add("D" + TaxAccount + "|||" + Amt(taxRounded) + "|");

            // Credit: the single payable account, Σ gross, its marker + "$". The
            // credit total carries an explicit "0" when it nets to zero (a
            // balancing total must not be blank), unlike the debit/tax blocks.
            //
            // The marker is the payable's „Дефиниране на подсметка" code: "PN"
            // unless the run sets CreditMarker. With CurrencyOperations (the
            // OCR lanes with „Вид Доставчик" on — the foreign one, either choice
            // since 2026-12-06; the ordinary one since 2026-12-15) a document in
            // a currency other than EUR carries its
            // amount in that currency in the quantity slot (the rate is
            // Счетоводство Плюс's: EUR amount ÷ currency amount), under
            // CurrencyCreditMarker — PV for „Доставчик - количество", PN for
            // „Доставчик неколичествен - валута" by default. Every other
            // document and lane keeps "PN" and an empty slot.
            string marker = MarkerOrPn(opt.CreditMarker);
            string creditQty = "";
            decimal? currencyAmount = opt.CurrencyOperations ? doc.CurrencyAmount : null;
            if (currencyAmount.HasValue)
            {
                marker = MarkerOrPn(opt.CurrencyCreditMarker);
                creditQty = Amt(currencyAmount.Value);
            }
            blocks.Add("K" + PipeSafe(AiAccParse.Norm(doc.PayableAccount)) + "|"
                       + marker + "|$|" + Amt0(creditRounded) + "|" + creditQty);

            string op = IntCode(doc.MainOperationCode);
            return seq + "|1|" + op + "|" + string.Join("|", blocks) + "|";
        }

        // One expense debit block during equalization.
        private sealed class ExpenseBlock
        {
            public IPurchaseEmitAccount Acc;
            public decimal Rounded;      // 2-dp amount (may be nudged ±0.01)
            public decimal Remainder;    // orig − rounded (sign = rounding direction)
            public bool Imprecise { get { return Remainder != 0m; } }
        }

        // Nudge the EXPENSE debits so Σ(debits) + tax == credit exactly. Anchor =
        // credit; tax is fixed. Only imprecise expenses move, ≤0.01 each, preferring
        // the direction their own rounding went, largest remainder first. A gap
        // beyond the tolerance is a real data problem and is left untouched.
        private static void EqualizeDebits(List<ExpenseBlock> exp, decimal taxRounded, decimal creditTarget)
        {
            if (exp == null || exp.Count == 0) return;

            decimal sum = taxRounded;
            foreach (var e in exp) sum += e.Rounded;

            decimal residual = creditTarget - sum;
            if (residual == 0m) return;
            if (Math.Abs(residual) > EqualizeToleranceLeva) return; // real imbalance

            int steps = (int)Math.Round(Math.Abs(residual) * 100m, MidpointRounding.AwayFromZero);
            decimal step = residual > 0m ? 0.01m : -0.01m;
            int dir = Math.Sign(residual);

            var pool = exp.FindAll(e => e.Imprecise);
            pool.Sort((x, y) =>
            {
                int xm = Math.Sign(x.Remainder) == dir ? 0 : 1;
                int ym = Math.Sign(y.Remainder) == dir ? 0 : 1;
                if (xm != ym) return xm - ym;
                return Math.Abs(y.Remainder).CompareTo(Math.Abs(x.Remainder));
            });

            int n = Math.Min(steps, pool.Count);
            for (int i = 0; i < n; i++) pool[i].Rounded += step;
        }

        // Row 3 — purchases diary (POK), 15 fields:
        //   {seq}|1|POK|{VidStock}|{DDSVid}|{DiffDO}|{K8a}|{AllSum}|
        //   {NoCredit}|{FullNet}|{FullVat}|{PartNet}|{PartVat}|{YearKK}|{DO3D}|
        private static string BuildRow3(int seq, IPurchaseEmitDocument doc)
        {
            return BuildPokRow(seq,
                               doc.MainOperationName,
                               doc.DdsVid,
                               doc.DifferentBase,
                               doc.K8a,
                               doc.AggrNoCredit,
                               doc.AggrFullNet,
                               doc.AggrFullVat,
                               doc.AggrPartNet,
                               doc.AggrPartVat);
        }

        // THE дневник-покупки row. Public and taking plain values rather than an
        // IPurchaseEmitDocument, because a third producer needs it: a протокол
        // за самоначисляване lands in дневник покупки exactly like a purchase
        // does, but it has no expense lines, no payable account and no supplier
        // document to implement that interface with.
        //
        // Keeping this the ONE writer of the 15-field POK layout is the same
        // rule that made PurchaseFileEmitter shared between the OCR and the
        // licensed lane — change it here and all three lanes move together.
        // Callers hand over raw decimals; every formatting, capping and
        // pipe-scrubbing rule stays inside.
        public static string BuildPokRow(
            int seq,
            string vidStock,
            string ddsVid,
            bool differentBase,
            string k8a,
            decimal noCredit,
            decimal fullNet,
            decimal fullVat,
            decimal partNet,
            decimal partVat)
        {
            var f = new string[15];
            f[0] = seq.ToString(CultureInfo.InvariantCulture);
            f[1] = "1";
            f[2] = "POK";
            f[3] = CapOperationName(AiAccParse.Norm(vidStock)); // VidStock
            f[4] = ddsVid ?? "";
            f[5] = differentBase ? "T" : "";
            f[6] = PipeSafe(k8a);            // K8a — reverse charge (163а 01/02)
            f[7] = "";                       // AllSum (determined by Scheti)
            f[8] = Amt(noCredit);
            f[9] = Amt(fullNet);
            f[10] = Amt(fullVat);
            f[11] = Amt(partNet);
            f[12] = Amt(partVat);
            f[13] = "";                      // Year_KK (annual correction, чл.73)
            f[14] = "";                      // DO_3D (triangular ops)
            return string.Join("|", f) + "|";
        }

        // STTV: {seq}|1|STTV|{diaryIndex}|{comment}
        private static string BuildSttv(int seq, IPurchaseEmitDocument doc)
        {
            string comment = SanitizeComment(doc.Comment);
            return seq + "|1|STTV|" + doc.DiaryIndex.ToString(CultureInfo.InvariantCulture) + "|" + comment;
        }

        // Cash settlement (|2|), only when paid "В брой": D{payable}/K{cash}.
        //   {seq}|2|{cashOp}|D{payable}|PN|$|{gross}|{qty}|K{cash}|||{gross}||
        private static string BuildCashStatement(int seq, IPurchaseEmitDocument doc, bool includeQuantities)
        {
            string cashOp = IntCode(doc.CashOpCode);
            string payable = PipeSafe(AiAccParse.Norm(doc.PayableAccount));
            string cash = PipeSafe(AiAccParse.Norm(doc.CashAccount));
            string gross = Amt(doc.SumGross);
            string qty = includeQuantities ? Qty(doc.SumQty) : "";

            return seq + "|2|" + cashOp + "|D" + payable + "|" + CreditOperationType + "|$|"
                 + gross + "|" + qty + "|K" + cash + "|||" + gross + "||";
        }

        // ===== helpers =====

        private static decimal Round2(decimal v)
        {
            return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }

        // Money: 2 dp, comma decimal, trailing zeros trimmed, zero → empty
        // (matches the sales generator's "0.##" convention).
        private static string Amt(decimal v)
        {
            v = Round2(v);
            if (v == 0m) return "";
            return v.ToString("0.##", CultureInfo.InvariantCulture).Replace(".", ",");
        }

        // Quantity: up to 3 dp, comma decimal, zero → empty.
        private static string Qty(decimal v)
        {
            if (v == 0m) return "";
            return v.ToString("0.###", CultureInfo.InvariantCulture).Replace(".", ",");
        }

        // Like Amt but emits an explicit "0" for a zero value — for the Row-2
        // credit total, which must never be blank.
        private static string Amt0(decimal v)
        {
            string s = Amt(v);
            return s.Length == 0 ? "0" : s;
        }

        // Numeric codes (doctype, folder, operation) print as plain integers
        // ("1", not "1.0"); a non-numeric code passes through unchanged.
        private static string IntCode(string raw)
        {
            decimal? d = AiAccParse.Dec(raw);
            if (d.HasValue && d.Value == Math.Truncate(d.Value))
                return ((long)d.Value).ToString(CultureInfo.InvariantCulture);
            return PipeSafe(AiAccParse.Norm(raw));
        }

        private static string FormatDate(DateTime d)
        {
            return d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }

        private static string PipeSafe(string s)
        {
            return s == null ? "" : s.Replace("|", "");
        }

        // The payable's marker as the file carries it: what the caller passed
        // (CreditMarker / CurrencyCreditMarker), trimmed and pipe-free; "PN"
        // when that is blank.
        private static string MarkerOrPn(string raw)
        {
            string m = AiAccParse.Norm(raw);
            return m ?? CreditOperationType;
        }

        private static string CapOperationName(string s)
        {
            s = PipeSafe(s);
            if (s.Length > OperationNameMaxLength) s = s.Substring(0, OperationNameMaxLength);
            return s;
        }

        private static string SanitizeComment(string raw)
        {
            string s = AiAccParse.Norm(raw);
            if (s == null) return "";
            s = s.Replace("|", "").Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length > CommentMaxLength) s = s.Substring(0, CommentMaxLength);
            return s;
        }

        // ===== Preview surface =====
        //
        // Everything below exists so PurchaseDiaryPreviewBuilder can render
        // exactly what Generate would write, without duplicating a single
        // formatting rule. Values come back as the STRINGS that land in the file
        // (BG decimal separator, 0 and null both blank); the preview parses them
        // back to decimal for its totals, so what it sums is provably what ships.

        // Field indices into the 15-field POK row — the mapping from Row 3 to
        // Приложение № 11 column numbers. Field 0/1/2 are seq / "1" / "POK" and
        // field 7 (AllSum) is left to Счетоводство+, so they have no column.
        public const int PokVidStock = 3;   // → к.8  вид на стоката/услугата
        public const int PokDdsVid   = 4;   // (not a ledger column — вид на ДО)
        public const int PokDiffDo   = 5;   // (not a ledger column — различна основа)
        public const int PokK8a      = 6;   // → к.8а чл.163а / чл.167а
        public const int PokNoCredit = 8;   // → к.9
        public const int PokFullNet  = 9;   // → к.10
        public const int PokFullVat  = 10;  // → к.11
        public const int PokPartNet  = 11;  // → к.12
        public const int PokPartVat  = 12;  // → к.13
        public const int PokYearKk   = 13;  // → к.14
        public const int PokDo3D     = 14;  // → к.15

        // Does this document reach the file at all? Generate skips undated
        // documents BEFORE incrementing seq, so the preview must apply the same
        // test to keep к.1 aligned with the generated file.
        public static bool PreviewIsEmitted(IPurchaseEmitDocument doc)
        {
            return doc != null && AiAccParse.Date(doc.RawDocDate) != null;
        }

        // The document's POK row exactly as BuildRow3 would write it, split back
        // into its 15 fields.
        //
        // Returned for EVERY document, including one whose Row 3 is not written
        // ("не влиза в дневник покупки" / "без ДДС дневник"). The preview shows
        // those documents struck through rather than hiding them, so the ledger's
        // row count matches the document count and a user can verify at a glance
        // that nothing was silently lost — ask `doc.EmitRow3` for whether the
        // line actually reaches the file.
        //
        // An out-of-diary document always has zero in every bucket (its treatment
        // is bucket None, or the mixed y==0 branch put it there), so the amount
        // fields come back blank on their own.
        public static string[] PreviewPok(IPurchaseEmitDocument doc, int seq)
        {
            if (doc == null) return null;

            // Built through BuildRow3 rather than beside it, so the preview can
            // never drift from the emitted layout.
            string row = BuildRow3(seq, doc);
            return row.Substring(0, row.Length - 1).Split('|');
        }

        // The Row-2 credit as the file carries it: Σ gross, rounded the way the
        // emitter rounds it. The ledger reconciles its amount columns against
        // this, so both sides come from the same arithmetic.
        public static decimal PreviewDocumentGross(IPurchaseEmitDocument doc)
        {
            return doc == null ? 0m : Round2(doc.SumGross);
        }

        // Row 1's document-type code as it appears in дневник покупки к.3. Two
        // digits — Row 1 emits the bare int, which for every seeded type is a
        // single digit; the preview pads because Приложение № 11 lists the
        // nomenclature two-digit and an unpadded "1" reads as a different code.
        public static string PreviewDocTypeCode(IPurchaseEmitDocument doc)
        {
            if (doc == null) return "";
            string code = IntCode(doc.DocCode);
            long n;
            return long.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                ? n.ToString("00", CultureInfo.InvariantCulture)
                : code;
        }

        // Parses a slot string produced above back into a number, for totals.
        // Exact by construction: Amt wrote it with this same convention.
        public static decimal? PreviewParseAmount(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return null;
            decimal v;
            return decimal.TryParse(slot.Replace(",", "."), NumberStyles.Any,
                                    CultureInfo.InvariantCulture, out v)
                ? v : (decimal?)null;
        }
    }
}
