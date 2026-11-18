using System;
using System.IO;

namespace SchetiSalesConvertor
{
    // Sample workbooks surfaced by the "?" buttons on ExcelImportForm and
    // ExcelOthersImportForm. The user clicks "?" to inspect the expected column
    // layout for that source BEFORE picking a real file.
    //
    // ===== NAMING CONVENTION =====
    //
    //     Шаблон - <името на бутона>.xlsx
    //
    // i.e. the literal prefix "Шаблон - " followed by the source's button
    // caption, in Bulgarian, with the ".xlsx" extension. Two reasons:
    //
    //   * The file opens in Excel, whose title bar shows the file name — an
    //     accountant sees "Шаблон - Елимар", not "Elimar_v2_final.xlsx".
    //   * The mapping button → file needs no lookup table in anyone's head:
    //     read the caption, prepend "Шаблон - ".
    //
    // Every name is a const below, so renaming a template is a one-line edit
    // here plus the matching rename on disk — no hunting through form code.
    //
    // Dropping a new .xlsx into ExcelTemplates\ is enough for the build to
    // pick it up (the csproj globs ExcelTemplates\*.xlsx as Content with
    // CopyToOutputDirectory=PreserveNewest). Mark each file read-only at the
    // filesystem level so Excel can't save over it.
    //
    // Named SampleWorkbooks, NOT ImportTemplate(s) — ImportTemplate is already
    // taken by the saved column-mapping entity used by the Dynamic import.
    // These are inert example files; that one is executable configuration.
    public static class SampleWorkbooks
    {
        // Folder name resolved against AppDomain.BaseDirectory at runtime.
        private const string FolderName = "ExcelTemplates";

        // ===== ExcelImportForm (main list) =====
        public const string Microinvest           = "Шаблон - Микроинвест Инвойс ПРО.xlsx";
        public const string MicroinvestStoragePRO = "Шаблон - Микроинвест Склад ПРО.xlsx";
        public const string MicroInvestMain       = "Шаблон - Микроинвест Инвойс ПРО (вариант 2).xlsx";
        public const string Facturirane2          = "Шаблон - Фактуриране BG.xlsx";
        public const string BlackSeaSoftware      = "Шаблон - Складов софтуер GVStore PRO.xlsx";
        public const string SkladInvoice          = "Шаблон - Складов софтуер Store.xlsx";
        public const string PlusMinus             = "Шаблон - Плюс-Минус.xlsx";

        // ===== ExcelOthersImportForm ("Други формати") =====
        // Матра ships as BIFF .xls, but the SAMPLE is stored as .xlsx like the
        // rest — it documents the layout, it is not fed back into the parser.
        public const string Matra                 = "Шаблон - Матра.xlsx";
        public const string Beikari               = "Шаблон - Беикъри Кингс.xlsx";
        public const string Elimar                = "Шаблон - Елимар.xlsx";
        public const string Notarius              = "Шаблон - Нотариус.xlsx";

        // Web port: the "?" buttons download the sample instead of shelling it
        // out to Excel. Returns the absolute path, or null when the file has not
        // been added yet — the caller tells the user, as the desktop dialog did.
        public static string PathFor(string fileName)
        {
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                FolderName,
                fileName);
            return File.Exists(path) ? path : null;
        }
    }
}
