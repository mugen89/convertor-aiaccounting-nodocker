using System.Collections.Generic;

namespace SchetiSalesConvertor.AiAccounting.Microinvest
{
    // One entry of the „Настройка Операции" mapping sheet. Port of `zz_Container`.
    public sealed class OutputSetting
    {
        public string FieldTitle { get; private set; }
        public string FieldValue { get; private set; }
        public bool IsTitle { get; private set; }
        public string TitleView { get; private set; }

        public OutputSetting(string fieldTitle, string fieldValue, bool isTitle, string titleView = "")
        {
            FieldTitle = fieldTitle;
            FieldValue = fieldValue;
            IsTitle = isTitle;
            TitleView = titleView;
        }
    }

    // The Microinvest „Операции" column layout. Port of the VBA
    // `TableConstructor` — both the header row of the data sheet and the
    // „Настройка Операции" mapping sheet are generated from this single list.
    public static class OutputLayout
    {
        public const string DataSheetName = "Операции";
        public const string SettingsSheetName = "Настройка Операции";
        public const int FirstDataRow = 2;

        /// <summary>Number of data columns written per statement (A..AA).</summary>
        public const int ColumnCount = 27;

        // Column indexes into the cell array produced by OperationRow.ToCells().
        public const int ColSums = 0;               // A  Сума*
        public const int ColAccounts = 1;           // B  Сметки
        public const int ColDate = 2;               // C  Дата
        public const int ColPartner = 3;            // D  Партньор
        public const int ColEik = 4;                // E  Булстат/ЕИК
        public const int ColVat = 5;                // F  ДДС Номер
        public const int ColIban = 6;               // G  IBAN
        public const int ColDocNumber = 7;          // H  Документ
        public const int ColDocType = 8;            // I  Тип
        public const int ColDocDate = 9;            // J  Дата на документа
        public const int ColReason = 10;            // K  Основание
        public const int ColNote1 = 11;             // L  Забележка
        public const int ColNote2 = 12;             // M  Втора забележка
        public const int ColDealType = 13;          // N  Вид сделка
        public const int ColVies = 14;              // O  VIES
        public const int ColExportMonth = 15;       // P  Месец за експорт
        public const int ColOperationType = 16;     // Q  Тип операция
        public const int ColGoodsType = 17;         // R  Вид на стоката/операцията
        public const int ColSecondDocNumber = 18;   // S  Документ №
        public const int ColSecondDate = 19;        // T  Дата
        public const int ColDdsValue = 20;          // U  Стойност на ДДС
        public const int ColDeliveryDescr = 21;     // V  Описание на доставката
        public const int ColDeliveryReason = 22;    // W  Основание
        public const int ColDeliveryNote = 23;      // X  Забележка
        public const int ColDdsOperation = 24;      // Y  Операция по ДДС
        public const int ColExportMonth2 = 25;      // Z  Месец за експорт
        public const int ColExpenseAccount = 26;    // AA Сметка за разход

        // Builds the settings list. `lastRow` is the last row that carries data
        // on the „Операции" sheet.
        public static IList<OutputSetting> BuildSettings(int lastRow)
        {
            return new List<OutputSetting>
            {
                new OutputSetting("Sheet с данни", DataSheetName, false),
                new OutputSetting("Начален ред", FirstDataRow.ToString(), false),
                new OutputSetting("Краен ред", lastRow.ToString(), false),

                new OutputSetting("Колона за суми", "A", true, "Сума*"),
                new OutputSetting("Колона за сметки", "B", true, "Сметки"),
                new OutputSetting("Колона за дата", "C", true, "Дата"),
                new OutputSetting("Колона на партньор", "D", true, "Партньор"),
                new OutputSetting("Колона за Булстат\\ЕИК", "E", true, "Булстат/ЕИК"),
                new OutputSetting("Колона за ДДС номер", "F", true, "ДДС Номер"),
                new OutputSetting("IBAN", "G", true, "IBAN"),
                new OutputSetting("Колона за номер на док.", "H", true, "Документ"),
                new OutputSetting("Колона за вид док.", "I", true, "Тип"),
                new OutputSetting("Колона за дата на док.", "J", true, "Дата на документа"),
                new OutputSetting("Колона за основание", "K", true, "Основание"),
                new OutputSetting("Колона за забележка", "L", true, "Забележка"),
                new OutputSetting("Колона за втора забележка", "M", true, "Втора забележка"),
                new OutputSetting("Колона за вид сделка", "N", true, "Вид сделка"),
                new OutputSetting("Колона за VIES", "O", true, "VIES"),
                new OutputSetting("Колона за месец за експорт", "P", true, "Месец за експорт"),
                new OutputSetting("Тип операция", "Q", true, "Тип операция"),
                new OutputSetting("Вид на стоката/операцията", "R", true, "Вид на стоката/операцията"),
                new OutputSetting("Документ №", "S", true, "Документ №"),
                new OutputSetting("Дата", "T", true, "Дата"),
                new OutputSetting("Стойност на ДДС", "U", true, "Стойност на ДДС"),
                new OutputSetting("Описание на доставката", "V", true, "Описание на доставката"),
                new OutputSetting("Основание", "W", true, "Основание"),
                new OutputSetting("Забележка", "X", true, "Забележка"),
                new OutputSetting("Операция по ДДС", "Y", true, "Операция по ДДС"),
                new OutputSetting("Месец за експорт", "Z", true, "Месец за експорт"),
                new OutputSetting("Сметка за разход", "AA", true, "Сметка за разход"),
            };
        }
    }

    // A single line of the „Операции" sheet. Every value is written as text,
    // which is what the sequence columns („601/5;4531") require.
    public sealed class OperationRow
    {
        public string Sums { get; set; }
        public string Accounts { get; set; }
        public string Date { get; set; }
        public string Partner { get; set; }
        public string Eik { get; set; }
        public string Vat { get; set; }
        public string Iban { get; set; }
        public string DocNumber { get; set; }
        public string DocType { get; set; }
        public string DocDate { get; set; }
        public string Reason { get; set; }
        public string Note1 { get; set; }
        public string Note2 { get; set; }
        public string DealType { get; set; }
        public string Vies { get; set; }
        public string ExportMonth { get; set; }
        public string OperationType { get; set; }
        public string GoodsType { get; set; }
        public string SecondDocNumber { get; set; }
        public string SecondDate { get; set; }
        public string DdsValue { get; set; }
        public string DeliveryDescription { get; set; }
        public string DeliveryReason { get; set; }
        public string DeliveryNote { get; set; }
        public string DdsOperation { get; set; }
        public string ExportMonth2 { get; set; }
        public string ExpenseAccount { get; set; }

        public OperationRow()
        {
            Sums = string.Empty; Accounts = string.Empty; Date = string.Empty;
            Partner = string.Empty; Eik = string.Empty; Vat = string.Empty;
            Iban = string.Empty; DocNumber = string.Empty; DocType = string.Empty;
            DocDate = string.Empty; Reason = string.Empty; Note1 = string.Empty;
            Note2 = string.Empty; DealType = string.Empty; Vies = string.Empty;
            ExportMonth = string.Empty; OperationType = string.Empty;
            GoodsType = string.Empty; SecondDocNumber = string.Empty;
            SecondDate = string.Empty; DdsValue = string.Empty;
            DeliveryDescription = string.Empty; DeliveryReason = string.Empty;
            DeliveryNote = string.Empty; DdsOperation = string.Empty;
            ExportMonth2 = string.Empty; ExpenseAccount = string.Empty;
        }

        public string[] ToCells()
        {
            return new[]
            {
                Sums, Accounts, Date, Partner, Eik, Vat, Iban, DocNumber, DocType, DocDate,
                Reason, Note1, Note2, DealType, Vies, ExportMonth, OperationType, GoodsType,
                SecondDocNumber, SecondDate, DdsValue, DeliveryDescription, DeliveryReason,
                DeliveryNote, DdsOperation, ExportMonth2, ExpenseAccount,
            };
        }
    }
}
