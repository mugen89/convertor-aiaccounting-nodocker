namespace SchetiSalesConvertor.AiAccounting.Purchases
{
    // Column contract for the AI Accounting PURCHASES OCR export
    // ("New Sample.xlsx" shape). Mapped by ABSOLUTE 0-based position, never by
    // header text (row-3 headers drift, exactly as on the sales side).
    //
    // Columns A..Y (0..24) are IDENTICAL to the sales file. From Z (25) on the
    // purchase file diverges and, because its VAT-treatment block is one column
    // shorter than sales, every column from index 33 (payment) onward is shifted
    // LEFT by one versus AiAccountingColumns. Hence a dedicated contract.
    //
    //   Row 1      : A1 = client name, B1 = client EIK.
    //   Rows 2/3/4 : theme / header / OCR column index. Ignored at parse time.
    //   Row 5 →    : line-item data, grouped by column A (document index), with
    //                BLANK separator rows between documents.
    internal static class AiPurchaseColumns
    {
        public const int GroupIndex       = 0;   // A   №
        public const int DocType          = 1;   // B   Вид Документ
        public const int DocCode          = 2;   // C   Код Документ (Scheti doctype code)
        public const int DocNumber        = 3;   // D   Документ №
        public const int DocDate          = 4;   // E   Дата на Документа
        public const int UploadDate       = 5;   // F   Дата на Качване
        public const int FirstExportDate  = 6;   // G   Дата на Първи Експорт
        public const int TaxPeriod        = 7;   // H   Данъчен Период
        public const int SupplierName     = 8;   // I   Доставчик (counterparty)
        public const int SupplierVat      = 9;   // J   ЕИК / ДДС № на доставчик

        public const int AcctCode         = 10;  // K   Код на счетоводна сметка (DEBIT: expense/goods)
        public const int AcctName         = 11;  // L   Име на счетоводна сметка
        public const int AnalyticCode     = 12;  // M   Код крайна аналитичност (sub)
        public const int AnalyticName     = 13;  // N   Име крайна аналитичност
        public const int AnalyticNameDup  = 14;  // O   (duplicate of N)
        public const int PostingDate      = 15;  // P   Дата на счетоводен запис

        public const int Kind             = 16;  // Q   Вид
        public const int Article          = 17;  // R   Артикул
        public const int Quantity         = 18;  // S   Колич.
        public const int Currency         = 19;  // T   Валута
        public const int UnitPrice        = 20;  // U   Единична цена

        public const int SellerBase       = 21;  // V   Данъчна основа продавач (net)
        public const int SellerVatPercent = 22;  // W   % ДДС продавач
        public const int SellerVat        = 23;  // X   ДДС продавач
        public const int SellerTotal      = 24;  // Y   Обща сума продавач (gross)

        public const int Treatment        = 25;  // Z   Вид на ДДС третиране от купувача (enum text)
        public const int CreditPercent    = 26;  // AA  % данъчен кредит за ползване

        // Buyer VAT-credit treatment split (mirror of the sales AB..AH rate block,
        // but by CREDIT category, not rate bucket).
        public const int NoCredit         = 27;  // AB  Без данъчен кредит
        public const int FullCreditNet    = 28;  // AC  Пълен данъчен кредит — основа
        public const int FullCreditVat    = 29;  // AD  Пълен данъчен кредит — ДДС
        public const int PartialCreditNet = 30;  // AE  Частичен данъчен кредит — основа
        public const int PartialCreditVat = 31;  // AF  Частичен данъчен кредит — ДДС
        public const int NoDiary          = 32;  // AG  без ДДС дневник

        public const int Payment          = 33;  // AH  Начин на плащане
        public const int PayableAccount   = 34;  // AI  Сметка за контрагент (CREDIT: payable, e.g. 401)
        public const int CashAccount      = 35;  // AJ  Сметка за плащане в брой (cash)
        public const int OperationCode    = 36;  // AK  Код счетоводна операция → Row 2 op code
        public const int OperationName    = 37;  // AL  Име счетоводна операция → Row 3 VidStock
        public const int CashOpCode       = 38;  // AM  Код операция за плащане в брой
        public const int CashOpName       = 39;  // AN  Име операция за плащане в брой
        public const int Comment          = 40;  // AO  Забележка / коментар
        public const int FolderCode       = 41;  // AP  Код счетоводна папка
        public const int FolderName       = 42;  // AQ  Име счетоводна папка

        // Not a column of this export — a pseudo index for the FOREIGN export's
        // col Z „Обща Сума Продавач": the line's total in the invoice currency
        // (col U), kept beside the EUR total the model books (SellerTotal ← col
        // AI). An index so the fix editor can show and edit it like any other
        // cell; AiForeignPurchaseColumns.SourceOf maps it to Z. It feeds only
        // „Валутни операции" (AiPurchaseDocument.CurrencyAmount). (2026-11-16)
        public const int CurrencyTotal    = 64;

        // First data row (1-based worksheet row 5) → 0-based index 4 in AsDataSet.
        public const int FirstDataRowIndex = 4;

        // Excel letter of a 0-based column index (0 → A, 25 → Z, 26 → AA).
        public static string Letter(int index)
        {
            string s = "";
            for (int n = index + 1; n > 0; n = (n - 1) / 26)
                s = (char)('A' + (n - 1) % 26) + s;
            return s;
        }

        // Letter the user sees for a field of THIS model in the given file
        // layout. The foreign export carries the same fields at other positions
        // (AiForeignPurchaseColumns), so issue texts and editor headers ask here
        // instead of hardcoding a letter.
        public static string Letter(int index, bool foreignLayout)
        {
            return Letter(foreignLayout ? AiForeignPurchaseColumns.SourceOf(index) : index);
        }
    }
}
