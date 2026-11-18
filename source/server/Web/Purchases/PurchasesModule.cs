using SchetiSalesConvertor.Web.Purchases;

namespace SchetiSalesConvertor.Web
{
    // The licensed PURCHASES converter („Конвертор за импорт покупки").
    //
    // Enter hook = what PurchaseForm's constructor did when the window opened:
    // PurchaseAppState.EnsureLoaded() (lazy Purchase* schema + the shared client
    // list + a default active client for a fresh workspace) and an empty row
    // collection, so every handler can rely on CurrentData being non-null.
    public static partial class ModuleCatalog
    {
        static partial void RegisterPurchases()
        {
            ModuleRegistry.Register("purchases", PurchasesGrid.Ensure, app => app.MapPurchases());
        }
    }
}
