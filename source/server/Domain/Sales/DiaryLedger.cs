using System;
using System.Collections.Generic;
using System.Globalization;

namespace SchetiSalesConvertor
{
    // ===== Shared ДДС-дневник preview machinery =====
    //
    // Both ППЗДДС ledgers are the same document with different amount columns:
    //
    //   Приложение № 10 (чл.113, ал.2) — продажби  → DiaryPreview.cs
    //   Приложение № 11 (чл.113, ал.3) — покупки   → Purchases/PurchaseDiaryPreview.cs
    //
    // Columns 1..8а are identical in LOGIC on both sides (пореден номер, клон,
    // вид/номер/дата на документа, ИН и име на контрагента, вид на стоката,
    // и маркерът по чл.163а) — only the wording of the notes differs, because
    // к.6 is the клиент on one side and the доставчик on the other, and the
    // документна номенклатура is not the same list. So the STRUCTURE is shared
    // here and each ledger supplies its own column list.
    //
    // The invariant that matters, and that this file must never let slip: a
    // preview NEVER computes an amount. Every value comes back from the code
    // that writes the file — OutputGenerator.PreviewProdSlots for sales,
    // PurchaseFileEmitter.PreviewPok for purchases — so a preview that
    // disagrees with the generated .txt is impossible by construction.
    //
    // (Web port: the WinForms ledger window that lived below these two types
    // is replaced by Web/Ledgers/LedgerViews.cs + the React ledger dialog.)

    // One column of a ledger. Header is the short caption painted on the grid;
    // Note is the full official wording, shown on hover.
    public class DiaryColumnSpec
    {
        public string Number { get; set; }     // "1".."25", plus "8а"
        public string Header { get; set; }     // short caption
        public string Note { get; set; }       // long official wording (tooltip)
        public bool IsAmount { get; set; }     // participates in the totals row
        public bool StartsGroup { get; set; }  // draw a divider to the LEFT of it

        // Index into the slot array the emitter hands back, or -1 for the
        // identification columns, which come off the row itself.
        public int SlotIndex { get; set; }

        public DiaryColumnSpec() { SlotIndex = -1; }
    }

    // The identification block — ledger columns 1..8а — plus the amount bag.
    // Shared verbatim by both ledgers; each derives its own row type and adds
    // whatever per-ledger controls it needs on top.
    public class DiaryRowIdentity
    {
        public int Seq { get; set; }                 // к.1 пореден номер
        public string Branch { get; set; }           // к.2 клон
        public string DocTypeCode { get; set; }      // к.3 вид на документа
        public string DocNumber { get; set; }        // к.4
        public string DocDate { get; set; }          // к.5
        public string CounterpartyId { get; set; }   // к.6 ИН на контрагента
        public string CounterpartyName { get; set; } // к.7
        public string GoodsKind { get; set; }        // к.8 вид на стоката/услугата
        public string Marker8a { get; set; }         // к.8а чл.163а / чл.167а

        public DiaryRowIdentity()
        {
            Branch = ""; DocTypeCode = ""; DocNumber = ""; DocDate = "";
            CounterpartyId = ""; CounterpartyName = ""; GoodsKind = ""; Marker8a = "";
        }

        // Keyed by ledger column number. Missing / null = the file leaves the
        // cell blank, which is NOT the same as a zero and must not print as one.
        public Dictionary<int, decimal?> Amounts { get; private set; }
            = new Dictionary<int, decimal?>();

        public decimal? Amount(int column)
        {
            decimal? v;
            return Amounts.TryGetValue(column, out v) ? v : null;
        }

        protected decimal SumOf(int[] cols)
        {
            decimal t = 0m;
            foreach (var c in cols) t += Amount(c) ?? 0m;
            return t;
        }
    }
}
