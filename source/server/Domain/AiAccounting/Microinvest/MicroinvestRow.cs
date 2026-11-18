using System;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // A source row projected into Microinvest terms. Port of
    // `obj_Inv_Row_Microinvest`. Instances are also reused as the aggregated
    // "face" of an AccountGroup.
    public sealed class MicroinvestRow
    {
        /// <summary>The account the VAT half of a split entry is booked against.</summary>
        public const string DefaultDdsAccount = "4531";

        public AiAccountingRow AiData { get; set; }
        /// <summary>Set on a group face only — the representative source row.</summary>
        public AiAccountingRow MiscAiData { get; set; }

        /// <summary>Source document id („№"), used to group rows into invoices.</summary>
        public long InvoiceLink { get; set; }
        public DiaryCase DdsCaseVals { get; set; }

        /// <summary>Debit account with its analytic, e.g. 601/5.</summary>
        public string AccDebitComplex { get; set; }

        public double AmtSellerNet { get; set; }
        public double AmtSellerDds { get; set; }
        public double AmtSellerTotal { get; set; }
        public double AmtQuantity { get; set; }

        public double AmtDiaryNoDds { get; set; }
        public double AmtDiaryFullBase { get; set; }
        public double AmtDiaryFullDds { get; set; }
        public double AmtDiaryPartBase { get; set; }
        public double AmtDiaryPartDds { get; set; }

        public string DebitAccount { get; set; }
        public string CreditAccount { get; set; }
        public string CashAccount { get; set; }
        public bool ExistCash { get; set; }
        public PaymentType InternalPaymentType { get; set; }

        public bool ExistDds { get; set; }
        public bool ZeroDiary { get; set; }

        public string AccountStaticDds { get; set; }

        public string SequenceSums { get; set; }
        public string SequenceDealType { get; set; }
        public string SequenceVies { get; set; }
        public string SequenceAccounts { get; set; }

        /// <summary>Sort key for the printed order of the grouped rows.</summary>
        public double OrderVal { get; set; }

        public double MyDiary { get; set; }

        public bool ExistError { get; set; }
        public string ErrorLog { get; set; }

        public MicroinvestRow()
        {
            AccDebitComplex = string.Empty;
            DebitAccount = string.Empty;
            CreditAccount = string.Empty;
            CashAccount = string.Empty;
            AccountStaticDds = DefaultDdsAccount;
            SequenceSums = string.Empty;
            SequenceDealType = string.Empty;
            SequenceVies = string.Empty;
            SequenceAccounts = string.Empty;
            ErrorLog = string.Empty;
        }

        public static MicroinvestRow FromSource(AiAccountingRow source)
        {
            var row = new MicroinvestRow { AiData = source };
            row.SetDefaults();
            return row;
        }

        public void SetDefaults()
        {
            ExtractFromAiRow();
            OrderVal = Math.Abs(AmtSellerTotal);
        }

        /// <summary>Total that lands in the VAT diary for this row.</summary>
        public double DiaryTotal()
        {
            MyDiary = AmtDiaryNoDds + AmtDiaryFullBase + AmtDiaryFullDds + AmtDiaryPartBase + AmtDiaryPartDds;
            return MyDiary;
        }

        private void ExtractFromAiRow()
        {
            AiAccountingRow ai = AiData;
            if (ai == null) throw new InvalidOperationException("AiData must be assigned before SetDefaults.");

            InvoiceLink = ai.Id;
            DdsCaseVals = ai.DiaryCaseVals;

            AccDebitComplex = ai.MainAnaliticDebitCode.Length > 0
                ? ai.MainAccountDebitCode + "/" + ai.MainAnaliticDebitCode
                : ai.MainAccountDebitCode;

            AmtSellerNet = ai.AmtInvoiceItemNeto;
            AmtSellerDds = ai.AmtInvoiceItemDds;
            AmtSellerTotal = ai.AmtInvoiceItemTotal;
            AmtQuantity = ai.InvoiceItemQuantity;

            AmtDiaryNoDds = ai.AmtDiaryNoDds;
            AmtDiaryFullBase = ai.AmtDiaryFullBase;
            AmtDiaryFullDds = ai.AmtDiaryFullDds;
            AmtDiaryPartBase = ai.AmtDiaryPartialBase;
            AmtDiaryPartDds = ai.AmtDiaryPartialDds;

            CreditAccount = ai.MainAccountCreditCode;
            CashAccount = ai.CashAccountCreditCode;

            InternalPaymentType = ai.PayRawValue;
            ExistCash = ai.ExistReverse;
        }

        // Builds the three parallel ";"-separated sequences Microinvest expects:
        // amounts, deal types and accounts. Port of `BuildSequences`.
        public void BuildSequences()
        {
            switch (DdsCaseVals)
            {
                case DiaryCase.FullDdsCredit:
                case DiaryCase.PartialDdsCredit:
                {
                    ExistDds = true;
                    ZeroDiary = false;

                    if (DdsCaseVals == DiaryCase.FullDdsCredit)
                    {
                        SequenceDealType = "2;2";
                        SequenceSums = VbaValues.CastMicroFormat(AmtDiaryFullBase) + ";" +
                                       VbaValues.CastMicroFormat(AmtDiaryFullDds);
                    }
                    else
                    {
                        SequenceDealType = "4;4";
                        SequenceSums = VbaValues.CastMicroFormat(AmtDiaryPartBase) + ";" +
                                       VbaValues.CastMicroFormat(AmtDiaryPartDds);
                    }

                    SequenceAccounts = AccDebitComplex + ";" + AccountStaticDds;
                    break;
                }

                case DiaryCase.NoDdsCredit:
                {
                    ExistDds = false;
                    ZeroDiary = false;
                    SequenceDealType = "3";
                    SequenceSums = VbaValues.CastMicroFormat(AmtDiaryNoDds);
                    SequenceAccounts = AccDebitComplex;
                    break;
                }

                case DiaryCase.Empty:
                {
                    ZeroDiary = true;

                    BuyerDdsTreatment treatment = MiscAiData != null
                        ? MiscAiData.DdsEnumerable
                        : BuyerDdsTreatment.NotRecognized;

                    if (treatment == BuyerDdsTreatment.FullDdsCredit)
                    {
                        SequenceDealType = "2;2";
                        SequenceSums = "0.0;0.0";
                        SequenceAccounts = AccDebitComplex + ";" + AccountStaticDds;
                    }
                    else if (treatment == BuyerDdsTreatment.PartialDdsCredit)
                    {
                        SequenceDealType = "4;4";
                        SequenceSums = "0.0;0.0";
                        SequenceAccounts = AccDebitComplex + ";" + AccountStaticDds;
                    }
                    else
                    {
                        SequenceDealType = "3";
                        SequenceSums = "0.0";
                        SequenceAccounts = AccDebitComplex;
                    }

                    break;
                }

                default:
                {
                    // Mixed: the row carries values in more than one diary block,
                    // so it cannot be resolved without splitting it first.
                    ExistDds = false;
                    ZeroDiary = false;
                    ExistError = true;
                    ErrorLog += "|Ред с повече от един случай в ДДС дневника";
                    break;
                }
            }
        }
    }
}
