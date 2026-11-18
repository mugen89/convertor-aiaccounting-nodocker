namespace SchetiSalesConvertor.Web
{
    // AI Accounting — Протоколи: the free, stateless OCR протоколи lane
    // (desktop AiAccounting/Protocols/AiProtocolHubForm and its two dialogs).
    // No "enter" hook: the launcher has no client list and no lazy schema of
    // its own — the per-user settings table is created by
    // AiProtocolSettingsStore the first time /state loads it, exactly as the
    // desktop created it when the launcher opened.
    public static partial class ModuleCatalog
    {
        static partial void RegisterAiProtocols()
        {
            ModuleRegistry.Register("ai-protocols", null, app => AiProtocols.AiProtocolsEndpoints.Map(app));
        }
    }
}
