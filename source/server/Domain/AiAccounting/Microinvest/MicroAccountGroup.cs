using System;
using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // The rows of one invoice that share a diary case and a debit account,
    // rolled up into a single printable row. Port of `obj_AccGroup`.
    public sealed class AccountGroup
    {
        public string AccCode { get; set; }
        public DiaryCase DdsCase { get; set; }

        /// <summary>The aggregate that represents this group on the output sheet.</summary>
        public MicroinvestRow GroupFace { get; private set; }

        public List<MicroinvestRow> Rows { get; private set; }

        public bool ExistCash { get; set; }

        public string ExtractOperationCredit { get; set; }
        public string ExtractOperationCash { get; set; }

        public AccountGroup()
        {
            AccCode = string.Empty;
            GroupFace = new MicroinvestRow();
            Rows = new List<MicroinvestRow>();
            ExtractOperationCredit = string.Empty;
            ExtractOperationCash = string.Empty;
        }

        public void CalcGroup() { SetGroupFace(); }

        private void SetGroupFace()
        {
            if (Rows.Count == 0) return;

            MicroinvestRow first = Rows[0];
            ExistCash = false;

            foreach (var item in Rows)
            {
                GroupFace.AmtSellerNet += item.AmtSellerNet;
                GroupFace.AmtSellerDds += item.AmtSellerDds;
                GroupFace.AmtSellerTotal += item.AmtSellerTotal;
                GroupFace.AmtQuantity += item.AmtQuantity;

                GroupFace.AmtDiaryNoDds += item.AmtDiaryNoDds;
                GroupFace.AmtDiaryFullBase += item.AmtDiaryFullBase;
                GroupFace.AmtDiaryFullDds += item.AmtDiaryFullDds;
                GroupFace.AmtDiaryPartBase += item.AmtDiaryPartBase;
                GroupFace.AmtDiaryPartDds += item.AmtDiaryPartDds;

                if (item.ExistCash) GroupFace.ExistCash = true;

                AiAccountingRow ai = item.AiData;
                if (ai == null) continue;

                if (ai.AccountingOperationName.Trim().Length > 2)
                    ExtractOperationCredit = ai.AccountingOperationName.Trim();

                if (ai.CashAccountingOperationName.Trim().Length > 2)
                    ExtractOperationCash = ai.CashAccountingOperationName.Trim();
            }

            GroupFace.AccDebitComplex = AccCode;
            GroupFace.MiscAiData = first.AiData;
            GroupFace.CreditAccount = first.CreditAccount;
            GroupFace.DdsCaseVals = DdsCase;
            GroupFace.OrderVal = Math.Abs(GroupFace.AmtSellerTotal);
        }
    }
}
