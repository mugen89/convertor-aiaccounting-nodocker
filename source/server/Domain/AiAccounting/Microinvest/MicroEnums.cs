namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // Port of the VBA `Mod_Enums` module of MicroinvestBuild.xlsm.

    public enum DocType
    {
        NotRecognized = -1,
        Invoice = 1,
        DebitNote = 2,
        CreditNote = 3,
    }

    public enum PaymentType
    {
        NotRecognized = -1,
        Cash = 1,
        Bank = 2,
        CreditCard = 3,
    }

    public enum BuyerDdsTreatment
    {
        NotRecognized = -1,
        ErrorCase = 0,
        /// <summary>пълен Данъчен Кредит</summary>
        FullDdsCredit = 1,
        /// <summary>необлагаема с ДДС</summary>
        Unassigned = 2,
        /// <summary>без Данъчен Кредит</summary>
        NoDdsCredit = 3,
        /// <summary>частичен Данъчен Кредит</summary>
        PartialDdsCredit = 4,
        /// <summary>Обратно начисляване 163а - 01</summary>
        ReverseSignCase01 = 5,
        /// <summary>Обратно начисляване 163а - 02</summary>
        ReverseSignCase02 = 6,
        /// <summary>не влиза в Дневник Покупки</summary>
        NoDiary = 7,
        /// <summary>Смесен</summary>
        MixedDdsCredit = 8,
    }

    // Which of the diary column blocks a source row carries a value in.
    // Mirrors obj_AIAcc_Row.DiaryCase_Vals.
    public enum DiaryCase
    {
        /// <summary>More than one block is populated — not resolvable per row.</summary>
        Mixed = -1,
        /// <summary>Без данъчен кредит only.</summary>
        NoDdsCredit = 0,
        /// <summary>Пълен данъчен кредит only.</summary>
        FullDdsCredit = 1,
        /// <summary>Частичен данъчен кредит only.</summary>
        PartialDdsCredit = 2,
        /// <summary>Every diary block is zero.</summary>
        Empty = 10,
    }

    // Port of the VBA `Assign_Enums_By_String` lookup.
    public static class EnumMapper
    {
        public static DocType ToDocType(string raw)
        {
            switch (Normalise(raw))
            {
                case "фактура": return DocType.Invoice;
                case "ки": return DocType.CreditNote;
                case "ди": return DocType.DebitNote;
                default: return DocType.NotRecognized;
            }
        }

        public static PaymentType ToPaymentType(string raw)
        {
            string s = Normalise(raw);
            if (s.Contains("брой")) return PaymentType.Cash;
            if (s.Contains("карта")) return PaymentType.CreditCard;
            if (s.Contains("налож") || s.Contains("банка") || s.Contains("по сметка"))
                return PaymentType.Bank;
            return PaymentType.NotRecognized;
        }

        public static BuyerDdsTreatment ToBuyerDdsTreatment(string raw)
        {
            switch (Normalise(raw))
            {
                case "необлагаема с ддс":
                    return BuyerDdsTreatment.Unassigned;

                case "пълен данъчен кредит":
                case "пълен дан. кредит":
                case "пълен дан кредит":
                    return BuyerDdsTreatment.FullDdsCredit;

                case "без данъчен кредит":
                case "без дан. кредит":
                case "без дан кредит":
                    return BuyerDdsTreatment.NoDdsCredit;

                case "частичен данъчен кредит":
                case "частичен дан. кредит":
                    return BuyerDdsTreatment.PartialDdsCredit;

                case "обратно начисляване 163а - 01":
                    return BuyerDdsTreatment.ReverseSignCase01;
                case "обратно начисляване 163а - 02":
                    return BuyerDdsTreatment.ReverseSignCase02;
                case "не влиза в дневник покупки":
                    return BuyerDdsTreatment.NoDiary;
                case "смесен":
                    return BuyerDdsTreatment.MixedDdsCredit;

                default:
                    return BuyerDdsTreatment.NotRecognized;
            }
        }

        // VBA LCase$(Trim$(x)), with Bulgarian casing applied explicitly so the
        // result does not depend on the machine locale.
        private static string Normalise(string raw)
        {
            return (raw ?? string.Empty).Trim().ToLower(Localisation.Bulgarian);
        }

        // The document type abbreviation written to the output sheet.
        public static string ToMicroinvestDocType(DocType v)
        {
            switch (v)
            {
                case DocType.Invoice: return "Ф-ра";
                case DocType.DebitNote: return "ДИ";
                case DocType.CreditNote: return "КИ";
                default: return "РКО";
            }
        }
    }
}
