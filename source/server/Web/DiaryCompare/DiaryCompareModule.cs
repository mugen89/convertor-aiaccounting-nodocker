namespace SchetiSalesConvertor.Web
{
    // „Сравнение на дневници" (НАП ⇄ Счетоводство+) — the free tool that compares
    // the purchase diary filed with НАП (pipe CSV) with the export of the
    // accounting software (Счетоводство+ XLS/XLSX): the standalone app
    // „Сравнение на дневници" (D:\01_Organized\App Diary Compare), whose engine is
    // copied unchanged into Domain/DiaryCompare. Nothing to load when the page
    // opens: no DB, no AppState — the tab's working set is Diaries.DcSession.
    public static partial class ModuleCatalog
    {
        static partial void RegisterDiaryCompare()
        {
            ModuleRegistry.Register("diary-compare", null, app => Diaries.DiaryCompareEndpoints.Map(app));
        }
    }
}
