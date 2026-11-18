using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Routing;

namespace SchetiSalesConvertor.Web
{
    // One place where every module's endpoints are mapped and where a module
    // can ask to run a small "enter" step at the start of each of its requests
    // (pick a default client for a fresh workspace, load its lazy tables) — the
    // web counterpart of opening the module's window.
    //
    // The module key is the second URL segment: /api/{module}/...
    public static class ModuleRegistry
    {
        private static readonly Dictionary<string, Action> EnterHooks =
            new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                { "sales", Sales.SalesGrid.Ensure },
            };

        private static readonly List<Action<IEndpointRouteBuilder>> Mappers = new List<Action<IEndpointRouteBuilder>>();

        public static void Register(string module, Action enter, Action<IEndpointRouteBuilder> map)
        {
            if (enter != null) EnterHooks[module] = enter;
            if (map != null) Mappers.Add(map);
        }

        public static void Enter(string module)
        {
            Action hook;
            if (module != null && EnterHooks.TryGetValue(module, out hook)) hook();
        }

        public static void MapAll(IEndpointRouteBuilder app)
        {
            ModuleCatalog.RegisterAll();
            foreach (var m in Mappers) m(app);
        }
    }

    // Each module implements ITS OWN partial method in its own folder
    // (e.g. Web/Purchases/PurchasesModule.cs: `static partial void
    // RegisterPurchases() { ModuleRegistry.Register("purchases", …, …); }`), so
    // modules never edit each other's files. An unimplemented partial is simply
    // compiled away.
    public static partial class ModuleCatalog
    {
        public static void RegisterAll()
        {
            RegisterPurchases();
            RegisterProtocols();
            RegisterForeign();
            RegisterAiSales();
            RegisterAiPurchases();
            RegisterAiProtocols();
            RegisterMicroinvest();
            RegisterDiaryCompare();
        }

        static partial void RegisterPurchases();
        static partial void RegisterProtocols();
        static partial void RegisterForeign();
        static partial void RegisterAiSales();
        static partial void RegisterAiPurchases();
        static partial void RegisterAiProtocols();
        static partial void RegisterMicroinvest();
        static partial void RegisterDiaryCompare();
    }
}
