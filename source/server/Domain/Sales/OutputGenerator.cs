using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SchetiSalesConvertor
{
    public static class OutputGenerator
    {
        // Row 3 (Prod) layout — column index → meaning. Indices match the 1-based
        // pipe-separated field positions in the emitted line.
        //   1: seq            2: "1"           3: "Prod"      4: VidStock
        //   5: DDSVidParam    6: T/F (DiffBase)
        //   7: ZVOP_50 (always empty)
        //   8: 8a       (чл.163а marker "01"/"02"; empty on a normal row)
        //   9: DO_All   (= AmountNet — subtotal; EMPTY for diaries 22..25)
        //  10: DDS_All  (= AmountTax — subtotal; EMPTY for diaries 22..25)
        //  11..25: named DDS amount slots (DO_20, DDS_20, DO_VOP, ..., DO_3D)
        //
        // Per diary, AmountNet also streams into column AmtBaseCol and AmountTax
        // into column AmtTaxCol. A value of 0 means "do not write".
        private const int ProdSlotStartCol = 8;
        private const int ProdSlotEndCol = 25;
        private const int ProdSlotCount = ProdSlotEndCol - ProdSlotStartCol + 1; // 18

        private static readonly CultureInfo BG = new CultureInfo("bg-BG");

        // Row-2 credit equalization — same mechanism as AI Accounting
        // (see Row2_Equalization.md). Flip to false to revert to plain per-field
        // rounding.
        private const bool EqualizeRow2Enabled = true;
        private const decimal EqualizeToleranceLeva = 0.05m;

        public static string Generate(SourceContainerCollection data, Client client, bool noDiary = false)
        {
            var sb = new StringBuilder();

            sb.AppendCrlf("Text Export To BMScety V3.0");
            // BULSTAT must be numeric only — strip any "BG" prefix / separators
            // that may still be stored on the client (older records, manual edits).
            sb.AppendCrlf("BULSTAT=" + PipeSafe(CoreParser.ExtractDigits(client.Bulstat)));

            // The 8a (чл.163а) override is honoured ONLY for a client that has
            // the treatment switched on in ClientSettingsForm. Belt-and-braces:
            // the marker can only be set through UI that this same flag reveals,
            // but a user who marks rows and then turns the flag back off would
            // otherwise keep shipping the override from a column they can no
            // longer see.
            bool allow8a = client?.Preferences?.Has8aTreatment ?? false;

            int seq = 0;

            foreach (var row in data.Items)
            {
                if (row.DocDate == null)
                    continue;

                seq++;

                // Row 1 — Document header
                sb.AppendCrlf(BuildRow1(seq, row));

                // Row 2 — Accounting entry (debit / credit)
                sb.AppendCrlf(BuildRow2(seq, row));

                // NO_DIARY mode emits only the document header + accounting entry.
                if (noDiary)
                    continue;

                // Row 3 — DDS Diary (Prod)
                sb.AppendCrlf(BuildRow3(seq, row, allow8a));

                // Row 4 — STTV
                sb.AppendCrlf(BuildRow4(seq, row));

                // Row 5 — Second statement (conditional)
                if (row.HasSecondStatement)
                    sb.AppendCrlf(BuildRow5(seq, row));
            }

            sb.Append("0");

            return sb.ToString();
        }

        // {seq}|{DocumentType.SchetiCode}|{DocID}|{DocDate}|{CounterpartyVAT}|{AccountingDate}|{FolderId}|{CounterpartyName}|
        private static string BuildRow1(int seq, SourceContainer row)
        {
            string docCode = row.DocumentType != null ? row.DocumentType.SchetiCode.ToString() : "";
            return $"{seq}|{docCode}|{PipeSafe(row.DocID)}|{FormatDate(row.DocDate)}|{PipeSafe(row.CounterpartyVAT)}|{FormatDate(row.AccountingDate)}|{FormatFolder(row.FolderId)}|{PipeSafe(row.CounterpartyName)}|";
        }

        // {seq}|1|{MainOperationCode}|D{DebitAccount}|{DebitSubAccount}|$|{AmountTotal}||K{CreditAccount}|{CreditSubAccount}||{AmountNet}||
        // If AmountTax != 0, append tax block: K4532|||{AmountTax}||
        // Amounts are sign-normalised via SignedAmount: invoice / debit-note → +ABS,
        // credit-note → -ABS (rule mirrors Row 3 and Row 5).
        private static string BuildRow2(int seq, SourceContainer row)
        {
            string opCode    = PipeSafe(row.MainOperationCode);
            string debitAcc  = "D" + PipeSafe(row.DebitAccount);
            string debitSub  = PipeSafe(row.DebitSubAccount);
            string creditAcc = "K" + PipeSafe(row.CreditAccount);
            string creditSub = PipeSafe(row.CreditSubAccount);
            string subMarker = IsTextSubAccount(debitSub) ? "$" : "";

            // Round + re-balance the credits (net, tax) against the debit (total)
            // so the printed row sums exactly when source amounts carry >2 decimal
            // places (see Row2_Equalization.md).
            decimal? total = SignedAmount(row.AmountTotal, row);
            decimal? net   = SignedAmount(row.AmountNet, row);
            bool hasTax    = row.AmountTax.HasValue && row.AmountTax.Value != 0;
            decimal? tax   = hasTax ? SignedAmount(row.AmountTax, row) : (decimal?)null;
            EqualizeRow2(ref total, ref net, ref tax);

            string netStr   = FormatAmount(net);
            string totalStr = FormatAmount(total);

            string line = $"{seq}|1|{opCode}|{debitAcc}|{debitSub}|{subMarker}|{totalStr}||{creditAcc}|{creditSub}||{netStr}||";

            if (hasTax)
            {
                string taxStr = FormatAmount(tax);
                line += $"K4532|||{taxStr}||";
            }

            return line;
        }

        // ===== Row-2 credit equalization (see Row2_Equalization.md) =====
        //
        // Debit = total, credits = net (+ tax). In full precision total = net + tax,
        // but rounding each to 2 decimals independently can drift by a cent when a
        // source amount has >2 decimals. Anchor on the rounded total and nudge ONLY
        // the credit values that were imprecise (>2 decimals), by ≤0.01 each, until
        // net (+ tax) == total. A gap beyond the tolerance is a real data problem
        // (e.g. total ≠ net + tax) and is left untouched.
        private static decimal Round2(decimal v)
            => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static void EqualizeRow2(ref decimal? total, ref decimal? net, ref decimal? tax)
        {
            if (!EqualizeRow2Enabled || !total.HasValue) return;

            decimal target = Round2(total.Value);
            total = target;

            // Index 0 = net, 1 = tax. Round each present credit and record whether
            // it was imprecise and which way its rounding went.
            var present   = new bool[2];
            var rounded   = new decimal[2];
            var remainder = new decimal[2];
            var imprecise = new bool[2];

            if (net.HasValue)
            {
                decimal o = net.Value; rounded[0] = Round2(o);
                remainder[0] = o - rounded[0]; imprecise[0] = o != rounded[0];
                present[0] = true; net = rounded[0];
            }
            if (tax.HasValue)
            {
                decimal o = tax.Value; rounded[1] = Round2(o);
                remainder[1] = o - rounded[1]; imprecise[1] = o != rounded[1];
                present[1] = true; tax = rounded[1];
            }

            decimal sum = (present[0] ? rounded[0] : 0m) + (present[1] ? rounded[1] : 0m);
            decimal residual = target - sum;
            if (residual == 0m) return;
            if (Math.Abs(residual) > EqualizeToleranceLeva) return; // real imbalance — leave it

            int steps = (int)Math.Round(Math.Abs(residual) * 100m, MidpointRounding.AwayFromZero);
            decimal step = residual > 0m ? 0.01m : -0.01m;
            int dir = Math.Sign(residual);

            // Only imprecise credits may move; prefer the one whose own rounding
            // went the same way we now need, larger remainder first.
            var pool = new List<int>();
            for (int i = 0; i < 2; i++) if (present[i] && imprecise[i]) pool.Add(i);
            pool.Sort((a, b) =>
            {
                int am = Math.Sign(remainder[a]) == dir ? 0 : 1;
                int bm = Math.Sign(remainder[b]) == dir ? 0 : 1;
                if (am != bm) return am - bm;
                return Math.Abs(remainder[b]).CompareTo(Math.Abs(remainder[a]));
            });

            int n = Math.Min(steps, pool.Count);
            for (int i = 0; i < n; i++)
            {
                if (pool[i] == 0) net = net.Value + step;
                else              tax = tax.Value + step;
            }
        }

        // {seq}|1|Prod|{VidStock}|{DDSVidParam}|{T|F}||{18 DDS amount slots}|
        // VidStock on Row 3 mirrors Row 2's main operation, so it pulls from
        // MainOperationName. Row 5's analogous slot (when emitted) pulls from
        // CashOperationStr instead, matching its cash-operation context.
        //
        // Amounts are signed via SignedAmount (see helper below) — the same
        // rule applies to Row 2 and Row 5.
        private static string BuildRow3(int seq, SourceContainer row, bool allow8a)
        {
            var diary = row.DDSDiary;
            string vidStock = PipeSafe(row.MainOperationName);
            string ddsVid   = diary != null ? diary.DDSVidParam.ToString() : "";
            string diffBase = row.Diff_Base_Bool ? "T" : "F";

            decimal? signedNet = SignedAmount(row.AmountNet, row);
            decimal? signedTax = SignedAmount(row.AmountTax, row);

            string marker8a = allow8a ? row.Marker8a : Marker8a.None;
            string cols = BuildProdColumns(diary, signedNet, signedTax, marker8a);

            return $"{seq}|1|Prod|{vidStock}|{ddsVid}|{diffBase}||{cols}|";
        }

        // {seq}|1|STTV|{Row5Index}|{Comment}
        // Comment is forwarded verbatim, with two defensive rewrites: pipes are
        // replaced with spaces (would split the row downstream) and newlines
        // with spaces (would split the file). 255-char cap matches the grid's
        // MaxInputLength + IsCellInvalid in Form1; trim here too in case the
        // row reaches Generate without going through validation (strict mode off).
        private const int CommentOutputMaxLength = 255;

        private static string BuildRow4(int seq, SourceContainer row)
        {
            string r5 = row.DDSDiary != null ? row.DDSDiary.Row5Index.ToString() : "0";
            string comment = SanitizeComment(row.Comment);
            return $"{seq}|1|STTV|{r5}|{comment}";
        }

        private static string SanitizeComment(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";

            // PipeSafe handles '|'; comments additionally need newline scrubbing
            // because they're free-form and the output file is line-delimited.
            var s = PipeSafe(raw).Replace('\r', ' ').Replace('\n', ' ');
            if (s.Length > CommentOutputMaxLength)
                s = s.Substring(0, CommentOutputMaxLength);
            return s;
        }

        // The output format uses '|' as column separator, so any user-supplied
        // string interpolated into a row must have its pipes neutralised first.
        // Applied to every user-string field across Row 1 / 2 / 3 / 5 plus the
        // BULSTAT header line. Numeric / date / amount slots are produced by
        // dedicated formatters and can't carry pipes, so they bypass this.
        //
        // We REMOVE pipes (not replace with space) — the Comment field is
        // free-form and a stray space inserted mid-word reads as awkward
        // (e.g. "Total|Net" → "Total Net" looked like two unrelated tokens).
        // Empty replacement gives "TotalNet" — visually unmistakable as
        // post-sanitisation. Newlines in SanitizeComment still collapse to
        // spaces; that's a different concern (sentence boundaries).
        private static string PipeSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.IndexOf('|') >= 0 ? s.Replace("|", "") : s;
        }

        // {seq}|2|{CashOperationCode}|D{CashAccount}|{CashSubAccount}||{AmountTotal}||K{DebitAccount}|{DebitSubAccount}|$|{AmountTotal}||
        // Amount is sign-normalised via SignedAmount — same rule as Row 2 / Row 3.
        private static string BuildRow5(int seq, SourceContainer row)
        {
            string cashOp   = PipeSafe(row.CashOperationCode);
            string cashAcc  = "D" + PipeSafe(row.CashAccount);
            string cashSub  = PipeSafe(row.CashSubAccount);
            string debitAcc = "K" + PipeSafe(row.DebitAccount);
            string debitSub = PipeSafe(row.DebitSubAccount);
            string total    = FormatAmount(SignedAmount(row.AmountTotal, row));

            return $"{seq}|2|{cashOp}|{cashAcc}|{cashSub}||{total}||{debitAcc}|{debitSub}|$|{total}||";
        }

        // Builds the 18 DDS amount slots (columns 8..25) for the Prod row.
        // Cols 9 (DO_All) and 10 (DDS_All) are subtotal columns carrying
        // AmountNet / AmountTax — EXCEPT for the diaries that stream into ledger
        // columns 22..25, which are legally outside both subtotals and must
        // leave 9/10 empty (see DDSDiaryDefinition.ExcludedFromSubtotals).
        // AmtBaseCol writes AmountNet at that column; AmtTaxCol writes AmountTax;
        // 0 means skip. Indices outside the slot range are ignored.
        //
        // marker8a short-circuits all of the above — see below.
        private static string BuildProdColumns(DDSDiaryDefinition diary, decimal? net, decimal? tax,
                                               string marker8a)
        {
            return string.Join("|", BuildProdSlots(diary, net, tax, marker8a));
        }

        // The slots as an array, before they are joined. Split out so the diary
        // preview (DiaryPreviewBuilder) can read the SAME values the file gets
        // instead of recomputing them — the preview would be worthless if it
        // could disagree with the generator.
        private static string[] BuildProdSlots(DDSDiaryDefinition diary, decimal? net, decimal? tax,
                                               string marker8a)
        {
            var slots = new string[ProdSlotCount];
            for (int i = 0; i < slots.Length; i++)
                slots[i] = "";

            // ===== чл.163а (обратно начисляване) — the 8a override =====
            //
            // A reverse-charge sale is invoiced with NO VAT: the recipient
            // self-charges, so the supplier reports only the base. The row is
            // therefore emitted as exactly three populated slots —
            //
            //   col 8  = the marker ("01" отпадъци/цветни метали,
            //                        "02" зърнени/технически култури)
            //   col 9  = DO_All = net
            //   col 11 = DO_20  = net
            //
            // — and nothing else, whatever diary the user happened to leave on
            // the row. Overriding rather than layering on top of the diary is
            // deliberate: it makes it impossible for a stray ДДС amount in the
            // source file to reach col 10 / col 12 and put tax on a supply that
            // legally carries none. DDSVid (field 5) and the STTV Row5Index
            // still come from the diary — only the amount slots are replaced.
            //
            // Marker8a is empty on every imported row; it is set by hand in the
            // opt-in "8a" grid column (ClientPreferences.Has8aTreatment).
            if (Marker8a.IsSet(marker8a))
            {
                slots[8 - ProdSlotStartCol]  = marker8a;
                slots[9 - ProdSlotStartCol]  = FormatAmount(net);
                slots[11 - ProdSlotStartCol] = FormatAmount(net);
                return slots;
            }

            // Everything below the 8a override is the plain column-streaming
            // rule, which the PROTOCOLS lane needs too — see ProdSlots.
            return ProdSlots(diary != null ? diary.AmtBaseCol : 0,
                             diary != null ? diary.AmtTaxCol : 0,
                             net, tax,
                             Marker8a.None,
                             diary != null && diary.ExcludedFromSubtotals);
        }

        // The Prod row's 18 amount slots built from EXPLICIT ledger columns
        // rather than from a DDSDiaryDefinition — the sales lane reaches it
        // through BuildProdSlots above, the protocols lane
        // (ProtocolFileEmitter) calls it directly with the columns its
        // основание names.
        //
        // Public so that дневник продажби has exactly ONE writer. A протокол за
        // самоначисляване produces the same 25-field Prod line a sale does; the
        // only thing that differs is where the columns come from.
        //
        // marker8a is written into col 8 VERBATIM and does not rewrite the other
        // slots. That is the difference from the sales path, which treats the
        // чл.163а marker as an override because there the client is the SUPPLIER
        // invoicing without VAT. On a protocol the client is the RECIPIENT, who
        // does charge the tax and does report it — so к.8а is a label on a
        // normally-filled row, not a replacement for it.
        //
        // excludeSubtotals mirrors DDSDiaryDefinition.ExcludedFromSubtotals: a
        // supply that streams into к.22..25 is outside к.9 / к.10 by law and
        // must leave them blank.
        public static string[] ProdSlots(int baseCol, int taxCol, decimal? net, decimal? tax,
                                         string marker8a, bool excludeSubtotals)
        {
            var slots = new string[ProdSlotCount];
            for (int i = 0; i < slots.Length; i++)
                slots[i] = "";

            if (!string.IsNullOrEmpty(marker8a))
                slots[8 - ProdSlotStartCol] = marker8a;

            if (!excludeSubtotals)
            {
                slots[9 - ProdSlotStartCol]  = FormatAmount(net);
                slots[10 - ProdSlotStartCol] = FormatAmount(tax);
            }

            if (baseCol >= ProdSlotStartCol && baseCol <= ProdSlotEndCol)
                slots[baseCol - ProdSlotStartCol] = FormatAmount(net);

            if (taxCol >= ProdSlotStartCol && taxCol <= ProdSlotEndCol)
                slots[taxCol - ProdSlotStartCol] = FormatAmount(tax);

            return slots;
        }

        // Ledger columns 22..25 are outside both subtotals. Exposed so the
        // protocols lane applies the same legal rule to the columns its ground
        // names, without restating the constants.
        public static bool IsExcludedFromSubtotals(int baseCol)
        {
            return baseCol >= DDSDiaryDefinition.SubtotalExcludedFirstCol
                && baseCol <= DDSDiaryDefinition.SubtotalExcludedLastCol;
        }

        // ===== Preview surface =====
        //
        // Everything below exists so DiaryPreviewBuilder can render exactly what
        // Generate would write, without duplicating a single formatting rule.
        // Values come back as the STRINGS that land in the file (BG decimal
        // separator, 0 and null both blank) — the preview parses them back to
        // decimal for its totals, so what it sums is provably what ships.

        // First index of the returned array = output column 8 (the 8a marker);
        // the last = column 25.
        public const int PreviewFirstProdColumn = ProdSlotStartCol;
        public const int PreviewLastProdColumn = ProdSlotEndCol;

        // Row 3's 18 amount slots for one row, or all-empty when the row would
        // not get a Prod line at all (NO_DIARY mode). allow8a mirrors Generate's
        // per-client gate on the чл.163а marker.
        public static string[] PreviewProdSlots(SourceContainer row, bool allow8a, bool noDiary)
        {
            var empty = new string[ProdSlotCount];
            for (int i = 0; i < empty.Length; i++) empty[i] = "";
            if (row == null || noDiary) return empty;

            string marker8a = allow8a ? row.Marker8a : Marker8a.None;
            return BuildProdSlots(row.DDSDiary,
                                  SignedAmount(row.AmountNet, row),
                                  SignedAmount(row.AmountTax, row),
                                  marker8a);
        }

        // The document-type code as it appears in Row 1 / дневник продажби к.3.
        // Two digits ("01" фактура, "02" дебитно известие, "03" кредитно
        // известие …) — Row 1 emits the bare int, which for every seeded type is
        // a single digit; the preview pads because Приложение №10 lists the
        // nomenclature two-digit and an unpadded "1" reads as a different code.
        public static string PreviewDocTypeCode(SourceContainer row)
        {
            if (row?.DocumentType == null) return "";
            return row.DocumentType.SchetiCode.ToString("00", BG);
        }

        // Does this row reach the file at all? Generate skips undated rows
        // BEFORE incrementing seq, so the preview must apply the same test to
        // keep к.1 (пореден номер) aligned with the generated file.
        public static bool PreviewIsEmitted(SourceContainer row)
        {
            return row != null && row.DocDate != null;
        }

        // Parses a slot string produced above back into a number, for totals.
        // Exact by construction: FormatAmount wrote it with this same culture.
        public static decimal? PreviewParseAmount(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return null;
            decimal v;
            return decimal.TryParse(slot, NumberStyles.Any, BG, out v) ? v : (decimal?)null;
        }

        private static string FormatDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("dd.MM.yyyy") : "";
        }

        private static string FormatAmount(decimal? v)
        {
            if (!v.HasValue || v.Value == 0) return "";
            return v.Value.ToString("0.##", BG);
        }

        // Счетоводна папка, Row 1 column 7. Whole values emit as plain integers
        // ("5") — which is what every existing client's file already contains,
        // so this is byte-identical to the previous int interpolation for them.
        // A fractional folder emits with the BG decimal separator, matching how
        // FormatAmount writes every other number in the file. Zero is a real
        // folder code here (unlike an amount), so it is NOT blanked out.
        private static string FormatFolder(decimal v)
        {
            return CoreParser.FormatFolder(v, BG);
        }

        // Normalises a raw amount against the document type:
        //   a type marked „отрицателни суми" in the account's „Номенклатура
        //   документи" (3 кредитно известие; 13 and 23 by default) → -ABS
        //   every other type (1 фактура, 2 дебитно известие …)     → +ABS
        // Unknown / unmatched doc types fall through to +ABS. Applied uniformly
        // to every amount slot in Row 2 (net / tax / total), Row 3 (DDS diary
        // amounts), and Row 5 (cash total) so the file's sign is driven by the
        // document type rather than whatever the source spreadsheet contained.
        // (Before the list this was `code == 3`; with the defaults the two agree.)
        private static decimal? SignedAmount(decimal? amount, SourceContainer row)
        {
            if (!amount.HasValue) return null;
            decimal sign = row.DocumentType != null && row.DocumentType.Negative ? -1m : 1m;
            return sign * Math.Abs(amount.Value);
        }

        // "$" marker means the sub-account field is a text identifier rather than a numeric code.
        private static bool IsTextSubAccount(string sub)
        {
            if (string.IsNullOrEmpty(sub)) return false;
            foreach (char c in sub)
                if (!char.IsDigit(c)) return true;
            return false;
        }
    }
}
