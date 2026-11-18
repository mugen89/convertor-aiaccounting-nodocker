namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // One raw row of the AI Accounting export sheet. Port of `obj_AIAcc_Row`:
    // values are type-converted and secured here, nothing is interpreted yet.
    public sealed class AiAccountingRow
    {
        public int RowId { get; set; }
        public bool ValidItem { get; set; }

        public long Id { get; set; }
        public string DocType { get; set; }
        public long DocTypeId { get; set; }
        public string DocId { get; set; }

        public System.DateTime DateDoc { get; set; }
        public System.DateTime DateUpload { get; set; }
        public System.DateTime DateFirstExport { get; set; }
        /// <summary>First day of the tax period from „Данъчен Период на Експорта".</summary>
        public System.DateTime DateAccountingPeriod { get; set; }

        public string CounterPartyName { get; set; }
        public string CounterPartyVat { get; set; }

        public string MainAccountDebitCode { get; set; }
        public string MainAccountDebitName { get; set; }
        public string MainAnaliticDebitCode { get; set; }
        public string MainAnaliticDebitName { get; set; }
        public string MainAnaliticControlName { get; set; }

        /// <summary>„Дата на Счетоводен запис".</summary>
        public System.DateTime DateAccounting { get; set; }

        public string InvoiceItemType { get; set; }
        public string InvoiceItemName { get; set; }
        public double InvoiceItemQuantity { get; set; }
        public string InvoiceCurrency { get; set; }
        public double InvoiceSinglePrice { get; set; }

        public double AmtInvoiceItemNeto { get; set; }
        public string InvoiceTaxPercent { get; set; }
        public double AmtInvoiceItemDds { get; set; }
        public double AmtInvoiceItemTotal { get; set; }

        public string InvoiceItemDdsType { get; set; }
        public string InvoiceItemBuyerTaxCreditPercent { get; set; }

        public double AmtDiaryNoDds { get; set; }
        public double AmtDiaryFullBase { get; set; }
        public double AmtDiaryFullDds { get; set; }
        public double AmtDiaryPartialBase { get; set; }
        public double AmtDiaryPartialDds { get; set; }
        public string MarkNoDiary { get; set; }

        public string InvoiceItemPaymentType { get; set; }

        public string MainAccountCreditCode { get; set; }
        public string CashAccountCreditCode { get; set; }

        public string AccountingOperationCode { get; set; }
        public string AccountingOperationName { get; set; }
        public string CashAccountingOperationCode { get; set; }
        public string CashAccountingOperationName { get; set; }

        public string CommentSection { get; set; }
        public string MiscFolderCode { get; set; }
        public string MiscFolderName { get; set; }

        // ---- derived ------------------------------------------------------

        public DiaryCase DiaryCaseVals { get; set; }
        public BuyerDdsTreatment DdsEnumerable { get; set; }
        public PaymentType PayRawValue { get; set; }
        public bool ExistReverse { get; set; }

        public AiAccountingRow()
        {
            DocType = string.Empty;
            DocId = string.Empty;
            CounterPartyName = string.Empty;
            CounterPartyVat = string.Empty;
            MainAccountDebitCode = string.Empty;
            MainAccountDebitName = string.Empty;
            MainAnaliticDebitCode = string.Empty;
            MainAnaliticDebitName = string.Empty;
            MainAnaliticControlName = string.Empty;
            InvoiceItemType = string.Empty;
            InvoiceItemName = string.Empty;
            InvoiceCurrency = string.Empty;
            InvoiceTaxPercent = string.Empty;
            InvoiceItemDdsType = string.Empty;
            InvoiceItemBuyerTaxCreditPercent = string.Empty;
            MarkNoDiary = string.Empty;
            InvoiceItemPaymentType = string.Empty;
            MainAccountCreditCode = string.Empty;
            CashAccountCreditCode = string.Empty;
            AccountingOperationCode = string.Empty;
            AccountingOperationName = string.Empty;
            CashAccountingOperationCode = string.Empty;
            CashAccountingOperationName = string.Empty;
            CommentSection = string.Empty;
            MiscFolderCode = string.Empty;
            MiscFolderName = string.Empty;
        }

        // Port of `SetRelevantValues`.
        public void SetRelevantValues()
        {
            SetRowDiaryTypeByValues();
            AccountsQualityControl();

            DdsEnumerable = EnumMapper.ToBuyerDdsTreatment(InvoiceItemDdsType);
            PayRawValue = EnumMapper.ToPaymentType(InvoiceItemPaymentType);

            // Assigned rather than latched, so re-running this after a
            // correction cannot leave a stale cash flag behind.
            ExistReverse = PayRawValue == PaymentType.Cash;
        }

        private void AccountsQualityControl()
        {
            MainAccountDebitCode = QualityAccountString(MainAccountDebitCode);
            MainAnaliticDebitCode = QualityAccountString(MainAnaliticDebitCode);
            MainAccountCreditCode = QualityAccountString(MainAccountCreditCode);
            CashAccountCreditCode = QualityAccountString(CashAccountCreditCode);
            AccountingOperationCode = QualityAccountString(AccountingOperationCode);
            CashAccountingOperationCode = QualityAccountString(CashAccountingOperationCode);
        }

        // A lone "-" in the source means "no account".
        private static string QualityAccountString(string v)
        {
            string temp = (v ?? string.Empty).Trim();
            return temp == "-" ? string.Empty : temp;
        }

        private void SetRowDiaryTypeByValues()
        {
            bool noCredit = AmtDiaryNoDds != 0;
            bool full = (AmtDiaryFullBase + AmtDiaryFullDds) != 0;
            bool partial = (AmtDiaryPartialBase + AmtDiaryPartialDds) != 0;

            if (noCredit && !full && !partial) DiaryCaseVals = DiaryCase.NoDdsCredit;
            else if (!noCredit && full && !partial) DiaryCaseVals = DiaryCase.FullDdsCredit;
            else if (!noCredit && !full && partial) DiaryCaseVals = DiaryCase.PartialDdsCredit;
            else if (!noCredit && !full && !partial) DiaryCaseVals = DiaryCase.Empty;
            else DiaryCaseVals = DiaryCase.Mixed;
        }
    }
}
