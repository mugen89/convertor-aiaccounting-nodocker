using SchetiSalesConvertor.Web.Foreign;

namespace SchetiSalesConvertor.Web
{
    public static partial class ModuleCatalog
    {
        // „Чуждестранни документи": the enter hook is what opening ForeignForm
        // did (ForeignAppState.EnsureLoaded + a default client + Attach).
        static partial void RegisterForeign()
        {
            ModuleRegistry.Register("foreign", ForeignGrid.Ensure, app => app.MapForeign());
        }
    }
}
