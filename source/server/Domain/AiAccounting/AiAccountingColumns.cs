namespace SchetiSalesConvertor.AiAccounting
{
    // Column contract for "AI Acc Analitic.xlsx" (OCR export).
    //
    // Mapped by ABSOLUTE COLUMN POSITION (0-based), NOT by the row-3 header
    // text. The row-3 headers drift by a column in the AL..AU region, so the
    // only reliable contract is position. See Ai_Accounting.md.
    //
    //   Row 1      : A1 = client name, B1 = client EIK.
    //   Rows 2/3/4 : theme / header / OCR column index. Ignored at parse time.
    //   Row 5 →    : line-item data, grouped by column A (document index),
    //                with BLANK separator rows between documents.
    internal static class AiAccountingColumns
    {
        public const int GroupIndex        = 0;   // A   № (document group index)
        public const int DocType           = 1;   // B   Вид Документ
        public const int DocCode           = 2;   // C   Код Документ
        public const int DocNumber         = 3;   // D   Документ №
        public const int DocDate           = 4;   // E   Дата на Документа
        public const int UploadDate        = 5;   // F   Дата на Качване
        public const int FirstExportDate   = 6;   // G   Дата на Първи Експорт
        public const int TaxPeriod         = 7;   // H   Данъчен Период
        public const int CounterpartyName  = 8;   // I   Клиент
        public const int CounterpartyVat   = 9;   // J   ЕИК / ДДС №

        public const int RevenueAcctCode   = 10;  // K   Код сметка-Клиент
        public const int RevenueAcctName   = 11;  // L   Име сметка-Клиент
        public const int AnalyticCode      = 12;  // M   № крайна аналитичност
        public const int AnalyticName      = 13;  // N   Име крайна аналитичност
        public const int AnalyticNameDup   = 14;  // O   (duplicate of N)
        public const int PostingDate        = 15; // P   Дата на счетоводен запис

        public const int Kind              = 16;  // Q   Вид
        public const int Article           = 17;  // R   Артикул
        public const int Quantity          = 18;  // S   Колич.
        public const int Currency          = 19;  // T   Валута
        public const int UnitPrice         = 20;  // U   Един. Цена

        public const int SellerBase        = 21;  // V   Данъчна Основа Продавач
        public const int SellerVatPercent  = 22;  // W   % ДДС продавач
        public const int SellerVat         = 23;  // X   ДДС Продавач
        public const int SellerTotal       = 24;  // Y   Обща Сума Продавач

        public const int VatKind           = 25;  // Z   Вид на ДДС
        public const int JournalCell       = 26;  // AA  Клетки в дневник продажби

        public const int Base20            = 27;  // AB  ДО при продажба 20%
        public const int Vat20             = 28;  // AC  ДДС при продажба 20%
        public const int Base9             = 29;  // AD  ДО при продажба 9%
        public const int Vat9              = 30;  // AE  ДДС при продажба 9%
        public const int BaseICS           = 31;  // AF  ДО при ВОД
        public const int Base0             = 32;  // AG  ДО при износ - 0%
        // --- 3 columns inserted by the OCR (July 2026 template revision) ---
        // They split the former single "0%" bucket into distinct 0%-family
        // categories, each its own diary column. See Ai_Accounting.md.
        public const int BaseIntlTransport = 33;  // AH  ДО при международен транспорт - 0%  → к.21 (чл.140/146/173)
        public const int BaseUntaxedEU     = 34;  // AI  ДО при необлагаеми доставки в ЕС    → к.22 (чл.21 ал.3 / чл.22)
        public const int BaseUntaxedNonEU  = 35;  // AJ  ДО при необлагаеми доставки извън ЕС → к.23 (чл.69)
        public const int BaseExempt        = 36;  // AK  ДО при освободени

        public const int PaymentMethod     = 37;  // AL  Начин на Плащане
        public const int DebitAccount      = 38;  // AM  Дт сметка
        public const int CashAccount       = 39;  // AN  № сметка за плащане в брой
        public const int CreditOpCode      = 40;  // AO  Кт сметка / операция код
        public const int CreditOpName      = 41;  // AP  Име на операция
        public const int CashOpCode        = 42;  // AQ  Код операция за плащане в брой
        public const int CashOpName        = 43;  // AR  Име операция за плащане в брой
        public const int Comment           = 44;  // AS  Забележка / Коментар
        public const int FolderCode        = 45;  // AT  Код папка
        public const int OperationName     = 46;  // AU  Операция / шаблон

        // First data row (1-based row 5) → 0-based index 4 in an AsDataSet table.
        public const int FirstDataRowIndex = 4;
    }
}
