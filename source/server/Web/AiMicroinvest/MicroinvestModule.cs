namespace SchetiSalesConvertor.Web
{
    // AI Accounting към Microinvest — the free, stateless lane that turns the
    // OCR purchases export into a BIFF8 workbook for Microinvest Делта Pro
    // (desktop AiAccounting/Microinvest/MicroinvestHubForm). Nothing to load
    // when the page opens: no DB, no AppState.
    public static partial class ModuleCatalog
    {
        static partial void RegisterMicroinvest()
        {
            ModuleRegistry.Register("microinvest", null, app => AiMicroinvest.MicroinvestEndpoints.Map(app));
        }
    }
}
