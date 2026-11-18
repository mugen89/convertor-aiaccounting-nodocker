namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Column contract for the AI Accounting FOREIGN purchases export
    // ("New Convert/Foreign Purchases.xlsx", sheet „Експорт Чуждестранни").
    //
    // Same document as the ordinary purchases export (AiPurchaseColumns) with
    // two columns inserted:
    //
    //   * the supplier identifier is split — J „ЕИК", K „VAT" — so every
    //     column from the account code on moves RIGHT by one;
    //   * AI „Обща сума евро Продавач" follows „без ДДС дневник", so every
    //     column from the payment on moves right by two.
    //
    // The parser (AiForeignPurchaseParser) reads these positions and lands the
    // values in the ordinary AiPurchaseLine fields, so the rest of the lane —
    // document folding, validator, editor, splitter, emitter — is the ordinary
    // one. SourceOf maps a model field back to its column here, for the letters
    // shown to the user.
    internal static class AiForeignPurchaseColumns
    {
        public const int SupplierEik      = 9;   // J   ЕИК Номер на Доставчик
        public const int SupplierVat      = 10;  // K   VAT Номер на Доставчик

        public const int AcctCode         = 11;  // L
        public const int AcctName         = 12;  // M
        public const int AnalyticCode     = 13;  // N
        public const int AnalyticName     = 14;  // O
        public const int PostingDate      = 16;  // Q

        public const int Kind             = 17;  // R
        public const int Article          = 18;  // S
        public const int Quantity         = 19;  // T
        public const int Currency         = 20;  // U   Валута (EUR / USD / …)
        public const int UnitPrice        = 21;  // V

        public const int SellerBase       = 22;  // W   in the SELLER's currency
        public const int SellerVatPercent = 23;  // X
        public const int SellerVat        = 24;  // Y   in the SELLER's currency
        public const int SellerTotal      = 25;  // Z   in the SELLER's currency

        public const int Treatment        = 26;  // AA
        public const int CreditPercent    = 27;  // AB
        public const int NoCredit         = 28;  // AC
        public const int FullCreditNet    = 29;  // AD
        public const int FullCreditVat    = 30;  // AE
        public const int PartialCreditNet = 31;  // AF
        public const int PartialCreditVat = 32;  // AG
        public const int NoDiary          = 33;  // AH

        public const int TotalEur         = 34;  // AI  Обща сума евро Продавач — THE amount

        public const int Payment          = 35;  // AJ
        public const int PayableAccount   = 36;  // AK
        public const int CashAccount      = 37;  // AL
        public const int OperationCode    = 38;  // AM
        public const int OperationName    = 39;  // AN
        public const int CashOpCode       = 40;  // AO
        public const int CashOpName       = 41;  // AP
        public const int Comment          = 42;  // AQ
        public const int FolderCode       = 43;  // AR
        public const int FolderName       = 44;  // AS

        // Header row (worksheet row 3) → 0-based index 2. Checked by the parser
        // so an ordinary purchases file is refused instead of read two columns off.
        public const int HeaderRowIndex = 2;

        // The foreign column that feeds an AiPurchaseColumns field. SellerTotal
        // maps to AI, not Z: the model's total holds the EUR amount on this lane.
        // Z itself is the pseudo field CurrencyTotal (the amount in the invoice
        // currency, for „Валутни операции").
        public static int SourceOf(int ordinaryIndex)
        {
            if (ordinaryIndex == AiPurchaseColumns.SellerTotal) return TotalEur;
            if (ordinaryIndex == AiPurchaseColumns.CurrencyTotal) return SellerTotal;
            if (ordinaryIndex == AiPurchaseColumns.SupplierVat) return SupplierVat;
            if (ordinaryIndex < AiPurchaseColumns.SupplierVat) return ordinaryIndex;
            if (ordinaryIndex < AiPurchaseColumns.Payment) return ordinaryIndex + 1;
            return ordinaryIndex + 2;
        }
    }
}
