using SchetiSalesConvertor.Web.Protocols;

namespace SchetiSalesConvertor.Web
{
    // The licensed ПРОТОКОЛИ module (desktop: HubForm right frame → ProtocolForm).
    // Its "enter" hook is what the ProtocolForm constructor did once per window:
    // ProtocolAppState.EnsureLoaded() — the lazy schema + client list — a
    // default active client for a fresh workspace, and an empty batch.
    public static partial class ModuleCatalog
    {
        static partial void RegisterProtocols()
        {
            ModuleRegistry.Register("protocols", ProtocolsGrid.Ensure, app => app.MapProtocols());
        }
    }
}
