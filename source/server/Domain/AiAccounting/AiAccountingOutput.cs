using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SchetiSalesConvertor.AiAccounting
{
    // Builds the BMScety V3.0 .txt for the AI Accounting sales imports.
    //
    // Aggregate-based, so the SAME generator serves both shapes:
    //   • synthetic — one line / one account per document;
    //   • analytic  — many lines / many accounts per document.
    // Per-document amounts come from the document aggregates (SumNet/SumTax/
    // SumTotal); credit blocks come from the per-document Accounts list; the
    // statement operation comes from the biggest-sum account (ResolveMainOperation).
    //
    // File shape:
    //   Text Export To BMScety V3.0
    //   BULSTAT={client EIK}
    //   <Row1, Row2, Row3, STTV, [cash]>  per document
    //   0                                  (footer, no trailing newline)
    //
    // The OCR fills empty cells with "-" (NOT null), so every value passes
    // through AiAccParse.Norm first.
    public static class AiAccountingOutput
    {
        private const int ProdSlotStart = 8;
        private const int ProdSlotEnd = 25;
        private const int ProdSlotCount = ProdSlotEnd - ProdSlotStart + 1; // 18

        // Operation-name cap — the government/etalon limit, owned by the domain
        // object so input (operations editor) and output share one source of truth.
        private const int OperationNameMaxLength = AiAccountingDocument.OperationNameMaxLength;
        private const int CommentMaxLength = 255;
        private const string CashPaymentMarker = "В брой";

        // Row-2 credit equalization — see Row2_Equalization.md. Flip to false to
        // revert to plain per-block rounding (no re-balancing).
        private const bool EqualizeRow2Enabled = true;
        private const decimal EqualizeToleranceLeva = 0.05m;

        // Subaccount placeholder for the DEBIT account, which has no subaccount
        // column. It is a text code, so the pnomer "$" marker accompanies it.
        // Mirrors the main module, which seeds only DebitSubAccount = "AN" (and
        // emits "$" with it); credit / cash / 4532 blocks do NOT get it. The
        // debit account carries AN + $ wherever it appears — including the 2nd
        // statement, where it is reused as the credit side.
        private const string NoSubAccountMarker = "AN";

        public static string Generate(AiAccountingBatch batch)
        {
            return Generate(batch, null, true);
        }

        // Quantity toggle — when false, account quantities (col S) are left blank
        // in the output. Some Счетоводство+ account setups divide amounts by the
        // quantity, which corrupts the figures, so the user can opt out.
        public static string Generate(AiAccountingBatch batch, bool includeQuantities)
        {
            return Generate(batch, null, includeQuantities);
        }

        // Filtered overload — emit only the documents matching `include`. Used by
        // the split flow (clean-only / issues-only). A null filter emits all.
        public static string Generate(AiAccountingBatch batch, Func<AiAccountingDocument, bool> include)
        {
            return Generate(batch, include, true);
        }

        public static string Generate(AiAccountingBatch batch, Func<AiAccountingDocument, bool> include, bool includeQuantities)
        {
            return Generate(batch, include, includeQuantities, null);
        }

        // Web, 2026-12-06 — „Клиент във валута" (since 2026-12-07 „Вид
        // Клиент"): with the receivable's code (AV, or AN under „Клиент
        // неколичествен - валута", unless the user typed another), a document
        // in another currency (AiAccountingDocument.Currency.Amount) carries
        // its amount in that currency in the debit block's quantity slot, under
        // that code; the rate is Счетоводство Плюс's (the euro amount ÷ the
        // currency amount). A null code = the file exactly as before. The web
        // lane gives a code with „Вид Клиент" on (until 2026-12-07 only with
        // «Количествени сметки» on too).
        public static string Generate(AiAccountingBatch batch, bool includeQuantities, string clientCurrencyCode)
        {
            return Generate(batch, null, includeQuantities, clientCurrencyCode);
        }

        private static string Generate(AiAccountingBatch batch, Func<AiAccountingDocument, bool> include, bool includeQuantities,
                                       string clientCurrencyCode)
        {
            var sb = new StringBuilder();
            sb.AppendCrlf("Text Export To BMScety V3.0");
            sb.AppendCrlf("BULSTAT=" + PipeSafe(AiAccParse.Norm(batch?.ClientEik)));

            if (batch != null)
            {
                bool forceDocDate = batch.AccountingDateEqualsDocDate;
                int seq = 0;
                foreach (var doc in batch.Documents)
                {
                    if (include != null && !include(doc)) continue;

                    DateTime? docDate = AiAccParse.Date(doc.RawDocDate);
                    if (docDate == null) continue; // skip undated docs (no seq advance)

                    var first = doc.Lines.Count > 0 ? doc.Lines[0] : null;
                    seq++;

                    sb.AppendCrlf(BuildRow1(seq, doc, docDate.Value, forceDocDate));
                    sb.AppendCrlf(BuildRow2(seq, doc, includeQuantities, clientCurrencyCode));

                    // NO-Diary documents (no value in any DDS-journal column on any
                    // line) get NEITHER the Prod (Row 3) NOR the STTV (Row 4) row —
                    // they are omitted entirely, not blanked. Row 1, Row 2 and the
                    // cash second statement still emit.
                    if (HasDiaryValues(doc))
                    {
                        var meta = ResolveDiaryMeta(doc);
                        sb.AppendCrlf(BuildRow3(seq, doc, meta));
                        sb.AppendCrlf(BuildRow4Sttv(seq, first, meta));
                    }

                    string second = BuildSecondStatement(seq, doc, first);
                    if (second != null) sb.AppendCrlf(second);
                }
            }

            sb.Append("0"); // footer — no trailing newline
            return sb.ToString();
        }

        // Row 1 — Document Header:
        //   {seq}|{doctypeCode}|{docId}|{docDate}|{vat}|{accDate}|{folderId}|{name}|
        private static string BuildRow1(int seq, AiAccountingDocument doc, DateTime docDate, bool forceDocDate)
        {
            // Doctype code: OCR supplies the Scheti code directly in col C.
            decimal? dc = AiAccParse.Dec(doc.DocCode);
            string docTypeCode = dc.HasValue
                ? ((int)dc.Value).ToString(CultureInfo.InvariantCulture)
                : PipeSafe(AiAccParse.Norm(doc.DocCode));

            string docId = PipeSafe(AiAccParse.Norm(doc.DocNumber));
            string vat   = PipeSafe(AiAccParse.Norm(doc.CounterpartyVat));
            string name  = PipeSafe(AiAccParse.Norm(doc.CounterpartyName));

            // Accounting date. When the launcher forces it, it is simply the
            // document date. Otherwise it derives from the tax period (col H), NOT
            // col P: default 01.mm.yyyy, clamped up to the document date but keeping
            // the period's month (see AiAccParse.ResolveAccountingDate). A month
            // violation is flagged by the validator; here we still emit a valid,
            // >= docDate date defensively.
            DateTime accDate = forceDocDate
                ? docDate
                : AiAccParse.ResolveAccountingDate(docDate, doc.TaxPeriod).Date;

            decimal? f = AiAccParse.Dec(doc.FolderCode);
            string folderId = f.HasValue ? ((int)f.Value).ToString(CultureInfo.InvariantCulture) : "";

            return seq + "|" + docTypeCode + "|" + docId + "|" + FormatDate(docDate) + "|"
                 + vat + "|" + FormatDate(accDate) + "|" + folderId + "|" + name + "|";
        }

        // Row 2 — Accounting Entry:
        //   {seq}|1|{MainOpCode}|<debit>|<credit per account>...[|<tax>]|
        // Sales: ONE debit (Σ total) against ONE-OR-MORE credits (one K block per
        // account, each = that account's Σ net). If tax exists, ONE K4532 block
        // for the document's Σ tax. MainOpCode = biggest-sum account's operation.
        private static string BuildRow2(int seq, AiAccountingDocument doc, bool includeQuantities, string clientCurrencyCode)
        {
            string docTypeCode = AiAccParse.Norm(doc.DocCode);

            var blocks = new List<StatementMovement>();

            // Debit (col AJ): Σ total. No subaccount column → "AN" + "$" (this
            // placeholder/marker pair is the DEBIT account's treatment only).
            //
            // „Клиент във валута" (web, 2026-12-06; „Вид Клиент" since
            // 2026-12-07): a document with an amount in another currency puts it
            // in the quantity slot under the run's code instead of AN (or under
            // AN itself — „Клиент неколичествен - валута") — Счетоводство Плюс
            // takes another code only with a currency, so a euro document keeps
            // AN and an empty slot. The sign follows the document type, as the
            // euro amount's does.
            string debitCode = NoSubAccountMarker;
            string debitCurrency = "";
            decimal? inCurrency = clientCurrencyCode != null ? doc.Currency?.Amount : null;
            if (inCurrency.HasValue && inCurrency.Value != 0m)
            {
                debitCode = clientCurrencyCode;
                debitCurrency = StatementMovement.FormatAmount(SignedAmount(inCurrency, docTypeCode));
            }
            blocks.Add(new StatementMovement
            {
                Side       = AccountSide.Debit,
                Account    = AiAccParse.Norm(doc.DebitAccount),
                SubAccount = debitCode,
                Pnomer     = "$",
                Amount     = SignedAmount(doc.SumTotal, docTypeCode),
                Quantity   = debitCurrency,
            });

            // Credit: one block per account (col K + col M), amount = Σ net.
            // Subaccount = col M (empty when none); pnomer empty — credit blocks
            // get neither "AN" nor "$". Quantity (Σ col S) rides the revenue/goods
            // block; the debit and 4532 tax blocks carry no quantity.
            foreach (var acc in doc.Accounts)
            {
                blocks.Add(new StatementMovement
                {
                    Side       = AccountSide.Credit,
                    Account    = acc.MainAccountCode,
                    SubAccount = acc.SubAccountCode,
                    Pnomer     = "",
                    Amount     = SignedAmount(acc.TotalBase, docTypeCode),
                    Quantity   = includeQuantities
                                 ? StatementMovement.FormatQuantity(SignedAmount(acc.TotalQuantity, docTypeCode))
                                 : "",
                });
            }

            // Tax: always a single 4532 block for the document's total tax.
            if (doc.SumTax != 0m)
            {
                blocks.Add(new StatementMovement
                {
                    Side       = AccountSide.Credit,
                    Account    = "4532",
                    SubAccount = "",
                    Pnomer     = "",
                    Amount     = SignedAmount(doc.SumTax, docTypeCode),
                });
            }

            // Round to 2 decimals and re-balance the credits against the debit so
            // the printed row sums exactly (see Row2_Equalization.md).
            if (EqualizeRow2Enabled) EqualizeRow2Credits(blocks);

            string mainOpCode = PipeSafe(AiAccParse.Norm(doc.MainOperationCode)); // biggest account's AL

            var sb = new StringBuilder();
            sb.Append(seq).Append("|1|").Append(mainOpCode).Append('|');
            for (int i = 0; i < blocks.Count; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(blocks[i].Render());
            }
            sb.Append('|');
            return sb.ToString();
        }

        // Row 3 — DDS Diary (Prod). REVERSED: scatter the OCR's per-category
        // split (summed across the document's lines) into the 18 slots and infer
        // DDSVid / subtotals. VidStock = biggest account's operation name.
        private static string BuildRow3(int seq, AiAccountingDocument doc, DiaryMeta meta)
        {
            string docTypeCode = AiAccParse.Norm(doc.DocCode);

            var slots = new string[ProdSlotCount];
            for (int i = 0; i < slots.Length; i++) slots[i] = "";

            decimal baseSum = 0m, taxSum = 0m;

            foreach (var c in BaseCats)
            {
                decimal sum = SumOverLines(doc, c.Value);
                if (sum != 0m)
                {
                    slots[c.Slot - ProdSlotStart] = StatementMovement.FormatAmount(SignedAmount(sum, docTypeCode));

                    // к.9 = к.11…к.21. A к.22+ base stays out of it once the
                    // „к.9 / к.10 без к.22–24" action has been applied.
                    if (!(doc.SubtotalExclusionApplied && OutputGenerator.IsExcludedFromSubtotals(c.Slot)))
                        baseSum += sum;
                }
            }

            PlaceTax(slots, SumOverLines(doc, l => l.Vat20), 12, docTypeCode, ref taxSum); // AC
            PlaceTax(slots, SumOverLines(doc, l => l.Vat9), 18, docTypeCode, ref taxSum);  // AE

            slots[9 - ProdSlotStart]  = StatementMovement.FormatAmount(SignedAmount(baseSum, docTypeCode));
            slots[10 - ProdSlotStart] = StatementMovement.FormatAmount(SignedAmount(taxSum, docTypeCode));

            string vidStock = CapOperationName(AiAccParse.Norm(doc.MainOperationName)); // ≤30 chars
            string diffBase = "F";
            string cols = string.Join("|", slots);

            return seq + "|1|Prod|" + vidStock + "|" + meta.DdsVid + "|" + diffBase + "||" + cols + "|";
        }

        private static void PlaceTax(string[] slots, decimal sum, int outCol, string docTypeCode, ref decimal taxSum)
        {
            if (sum != 0m)
            {
                slots[outCol - ProdSlotStart] = StatementMovement.FormatAmount(SignedAmount(sum, docTypeCode));
                taxSum += sum;
            }
        }

        // Row 4 — STTV:  {seq}|1|STTV|{Row5Index}|{Comment}
        private static string BuildRow4Sttv(int seq, AiAccountingLine first, DiaryMeta meta)
        {
            string comment = SanitizeComment(first?.Comment);
            return seq + "|1|STTV|" + meta.Row5Index.ToString(CultureInfo.InvariantCulture) + "|" + comment;
        }

        // Second statement — cash settlement (BMScety "Row 5", |2|), only for
        // cash payments (col AI contains "В брой"). Amount = Σ total.
        //   {seq}|2|{CashOpCode}|D{CashAccount}|{CashSub}||{Total}||K{Debit}|{DebitSub}|$|{Total}||
        private static string BuildSecondStatement(int seq, AiAccountingDocument doc, AiAccountingLine first)
        {
            string payment = AiAccParse.Norm(first?.PaymentMethod); // col AI
            if (payment == null ||
                payment.IndexOf(CashPaymentMarker, StringComparison.OrdinalIgnoreCase) < 0)
                return null;

            string docTypeCode = AiAccParse.Norm(doc.DocCode);

            string cashOp   = PipeSafe(AiAccParse.Norm(first?.CashOpCode));        // col AN
            string cashAcc  = "D" + PipeSafe(AiAccParse.Norm(first?.CashAccount)); // col AK
            string cashSub  = "";                                                 // no cash subaccount
            string debitAcc = "K" + PipeSafe(AiAccParse.Norm(doc.DebitAccount));   // col AJ (the debit, reused)
            string debitSub = NoSubAccountMarker;                                 // debit carries "AN" + "$"
            string total    = StatementMovement.FormatAmount(SignedAmount(doc.SumTotal, docTypeCode));

            return seq + "|2|" + cashOp + "|" + cashAcc + "|" + cashSub + "||" + total
                 + "||" + debitAcc + "|" + debitSub + "|$|" + total + "||";
        }

        // ===== reverse-derived diary metadata =====

        private sealed class DiaryMeta
        {
            public string DdsVid;   // Row 3 col 5; "" when no active category
            public int Row5Index;   // Row 4 STTV
        }

        private sealed class BaseCat
        {
            public readonly Func<AiAccountingLine, decimal?> Value;
            public readonly int Slot;       // output column (8..25)
            public readonly int DdsVid;
            public readonly int Row5Index;
            public BaseCat(Func<AiAccountingLine, decimal?> value, int slot, int ddsVid, int row5)
            { Value = value; Slot = slot; DdsVid = ddsVid; Row5Index = row5; }
        }

        // Source base column → output slot → (DDSVid, Row5Index) from the
        // DDSDiaryDefinitions seed. See Ai_Accounting.md.
        //
        // NOTE (Plan A): each source rate-bucket is hardwired to ONE ledger
        // column. This is correct while a bucket only ever means one thing
        // (AG "0%" = export/гл. трета → к.19 here). It CANNOT disambiguate the
        // 0%-family (к.19/21/22/23/25) if a чл.21/69/140 supply ever arrives in
        // the same bucket — that needs the col-AA-driven placement documented as
        // "Option B — AA-driven column placement" in Ai_Accounting.md. Revisit
        // once we have confirmed mixed-case data.
        private static readonly BaseCat[] BaseCats =
        {
            new BaseCat(l => l.Base20,            11, 0, 0),  // AB 20%
            new BaseCat(l => l.Base9,             17, 5, 0),  // AD 9%
            new BaseCat(l => l.BaseICS,           20, 2, 8),  // AF ВОД → к.20
            new BaseCat(l => l.Base0,             19, 3, 10), // AG износ 0% (гл. трета) → к.19
            // July 2026 template: the former single "0%" bucket was split by the
            // OCR into distinct 0%-family diary columns (slot/DDSVid/Row5Index from
            // the "21/22/23 кол" DDSDiaryDefinitions seed).
            new BaseCat(l => l.BaseIntlTransport, 21, 6, 10), // AH межд. транспорт 0% (чл.140/146/173) → к.21
            new BaseCat(l => l.BaseUntaxedEU,     22, 6, 10), // AI необл. доставки в ЕС (чл.21/22)      → к.22
            new BaseCat(l => l.BaseUntaxedNonEU,  23, 6, 10), // AJ необл. доставки извън ЕС (чл.69)     → к.23
            new BaseCat(l => l.BaseExempt,        24, 1, 0),  // AK освободени → к.24
        };

        // Any line with a non-zero base in a bucket whose ledger column is outside
        // к.9 / к.10 (к.22..25 — OutputGenerator.IsExcludedFromSubtotals). Per
        // line, like the validator, so +/- lines that net to zero still count.
        internal static bool HasSubtotalExcludedBase(AiAccountingDocument doc)
        {
            foreach (var c in BaseCats)
            {
                if (!OutputGenerator.IsExcludedFromSubtotals(c.Slot)) continue;
                foreach (var l in doc.Lines)
                {
                    decimal? v = c.Value(l);
                    if (v.HasValue && v.Value != 0m) return true;
                }
            }
            return false;
        }

        // A document has diary values when ANY DDS-journal column carries a
        // non-zero amount on ANY line: the 8 base rate buckets (BaseCats) plus the
        // two tax columns (AC 20% / AE 9%). None of them → NO-Diary: the generator
        // omits Row 3 (Prod) and Row 4 (STTV) for this document. For a multi-line
        // document ALL lines must be empty (SumOverLines sums the whole document).
        private static bool HasDiaryValues(AiAccountingDocument doc)
        {
            foreach (var c in BaseCats)
                if (SumOverLines(doc, c.Value) != 0m) return true;
            if (SumOverLines(doc, l => l.Vat20) != 0m) return true;
            if (SumOverLines(doc, l => l.Vat9) != 0m) return true;
            return false;
        }

        // Active VAT categories are decided on the SUMMED base columns across the
        // whole document. One active → its DDSVid/Row5Index; mixed → Others
        // (DDSVid 6, Row5Index 10); none → empty / 0.
        private static DiaryMeta ResolveDiaryMeta(AiAccountingDocument doc)
        {
            int count = 0, ddsVid = 0, row5 = 0;
            foreach (var c in BaseCats)
            {
                if (SumOverLines(doc, c.Value) != 0m) { count++; ddsVid = c.DdsVid; row5 = c.Row5Index; }
            }

            if (count == 1) return new DiaryMeta { DdsVid = ddsVid.ToString(CultureInfo.InvariantCulture), Row5Index = row5 };
            if (count > 1)  return new DiaryMeta { DdsVid = "6", Row5Index = 10 }; // mixed → Others
            return new DiaryMeta { DdsVid = "", Row5Index = 0 };
        }

        private static decimal SumOverLines(AiAccountingDocument doc, Func<AiAccountingLine, decimal?> sel)
        {
            decimal s = 0m;
            foreach (var l in doc.Lines)
            {
                decimal? v = sel(l);
                if (v.HasValue) s += v.Value;
            }
            return s;
        }

        // ===== helpers =====

        // ===== Row-2 credit equalization (see Row2_Equalization.md) =====
        //
        // Full-precision amounts balance exactly (debit Σtotal = Σcredit nets +
        // tax). But once each block is independently ROUNDED to 2 decimals for
        // output, source lines with >2 decimal places (e.g. 10.004 / 10.003) can
        // make the printed credits stop summing to the printed debit by a cent or
        // two. We anchor on the debit and nudge ONLY the credit blocks whose value
        // actually had >2 decimals, by at most 0.01 each, until Σcredits == debit.
        // A gap beyond the tolerance is treated as a real data problem (e.g.
        // Total ≠ Net+VAT in the source) and left untouched.
        private sealed class CreditAdjust
        {
            public StatementMovement Block;
            public decimal Remainder;   // orig − rounded (sign = rounding direction)
            public bool Imprecise;      // had >2 decimal places
        }

        private static decimal Round2(decimal v)
            => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static void EqualizeRow2Credits(List<StatementMovement> blocks)
        {
            if (blocks == null || blocks.Count == 0) return;

            // Anchor: round the debit(s) and accumulate the target sum.
            decimal debitTarget = 0m;
            bool anyDebit = false;
            foreach (var b in blocks)
            {
                if (b.Side != AccountSide.Debit || !b.Amount.HasValue) continue;
                b.Amount = Round2(b.Amount.Value);
                debitTarget += b.Amount.Value;
                anyDebit = true;
            }

            // Round the credits; remember which were imprecise and their remainder.
            var credits = new List<CreditAdjust>();
            decimal creditSum = 0m;
            foreach (var b in blocks)
            {
                if (b.Side != AccountSide.Credit || !b.Amount.HasValue) continue;
                decimal orig = b.Amount.Value;
                decimal rounded = Round2(orig);
                b.Amount = rounded;
                creditSum += rounded;
                credits.Add(new CreditAdjust { Block = b, Remainder = orig - rounded, Imprecise = orig != rounded });
            }

            if (!anyDebit || credits.Count == 0) return;

            decimal residual = debitTarget - creditSum;
            if (residual == 0m) return;
            if (Math.Abs(residual) > EqualizeToleranceLeva) return; // real imbalance — leave it

            int steps = (int)Math.Round(Math.Abs(residual) * 100m, MidpointRounding.AwayFromZero);
            decimal step = residual > 0m ? 0.01m : -0.01m;
            int dir = Math.Sign(residual);

            // Only the imprecise credits may move. Prefer those whose own rounding
            // went the SAME way we now need (rounded-down → bump up; rounded-up →
            // trim down), largest remainder first; one cent each.
            var pool = credits.FindAll(c => c.Imprecise);
            pool.Sort((x, y) =>
            {
                int xm = Math.Sign(x.Remainder) == dir ? 0 : 1;
                int ym = Math.Sign(y.Remainder) == dir ? 0 : 1;
                if (xm != ym) return xm - ym;
                return Math.Abs(y.Remainder).CompareTo(Math.Abs(x.Remainder));
            });

            int n = Math.Min(steps, pool.Count);
            for (int i = 0; i < n; i++)
                pool[i].Block.Amount += step;
        }

        private static decimal? SignedAmount(decimal? amount, string docTypeCode)
        {
            if (!amount.HasValue) return null;
            decimal v = Math.Abs(amount.Value);
            int code;
            if (int.TryParse(docTypeCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out code) && code == 3)
                return -v; // Кредитно известие
            return v;
        }

        private static string FormatDate(DateTime d)
            => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

        private static string PipeSafe(string s)
            => s == null ? "" : s.Replace("|", "");

        private static string CapOperationName(string s)
        {
            s = PipeSafe(s);
            if (s.Length > OperationNameMaxLength)
                s = s.Substring(0, OperationNameMaxLength);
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
    }
}
