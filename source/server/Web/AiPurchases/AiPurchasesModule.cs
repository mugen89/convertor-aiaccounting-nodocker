using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.AiPurchases;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web
{
    public static partial class ModuleCatalog
    {
        // Stateless lane: no "enter" hook (no client list, no lazy tables).
        static partial void RegisterAiPurchases()
        {
            ModuleRegistry.Register("ai-purchases", null, app => app.MapAiPurchases());
        }
    }
}

namespace SchetiSalesConvertor.Web.AiPurchases
{
    // /api/ai-purchases/ordinary/...  — „AI Accounting - Разходи/ Покупки"
    // /api/ai-purchases/foreign/...   — „AI Accounting - Чуждестранни покупки"
    //                                    (the desktop's AiPurchaseHubForm(true))
    // Both modes share the module's workspace; each keeps its own working set.
    public static class AiPurchasesEndpoints
    {
        public static void MapAiPurchases(this IEndpointRouteBuilder app)
        {
            bool dev = AiDev.Enabled(app);
            Map(app.MapGroup("/api/ai-purchases/ordinary"), false, dev);
            Map(app.MapGroup("/api/ai-purchases/foreign"), true, dev);
        }

        private static void Map(RouteGroupBuilder g, bool foreign, bool dev)
        {
            // ----- Development only: the regression gate's raw-sample output -----
            if (dev)
                g.MapPost("/dev/generate", (HttpContext ctx, AiConvertRequest req) =>
                    Reply.Ok(AiPurchasesLane.DevGenerate(ctx.Workspace(), foreign, req)));

            // ----- launcher (AiPurchaseHubForm) -----
            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.State(ctx.Workspace(), foreign)));

            // „Чуждестранни разходи" keeps nothing between visits: the page
            // empties its working set when it opens and when it is left (web).
            if (foreign)
                g.MapPost("/reset", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.Reset(ctx.Workspace(), true)));

            // „Разходи" — the day of the rate for documents in another currency
            // (web, 2026-12-15); the foreign export has both amounts.
            if (!foreign)
                g.MapPost("/rate-date", (HttpContext ctx, AiRateDateRequest req) =>
                    Reply.Ok(AiPurchasesLane.RateDate(ctx.Workspace(), req)));

            g.MapPost("/file", async (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(AiPurchasesLane.SelectFile(ws, foreign, up));
            });

            g.MapPost("/options", (HttpContext ctx, AiOptionsRequest req) =>
                Reply.Ok(AiPurchasesLane.SetOptions(ctx.Workspace(), foreign, req)));
            g.MapPost("/test", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.Test(ctx.Workspace(), foreign)));
            g.MapPost("/convert", (HttpContext ctx, AiConvertRequest req) =>
                Reply.Ok(AiPurchasesLane.Convert(ctx.Workspace(), foreign, req)));
            g.MapPost("/split", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.Split(ctx.Workspace(), foreign)));

            // ----- fix-issues editor (AiPurchaseReviewForm) -----
            g.MapGet("/fix", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.FixData(ctx.Workspace(), foreign)));
            g.MapGet("/fix/doc/{id:int}", (HttpContext ctx, int id, int? seq) =>
                Reply.Ok(AiPurchasesLane.Detail(ctx.Workspace(), foreign, seq, id)));
            g.MapPost("/fix/cells", (HttpContext ctx, AiCellsRequest req) =>
                Reply.Ok(AiPurchasesLane.Cells(ctx.Workspace(), foreign, req)));
            g.MapPost("/fix/flash", (HttpContext ctx, AiFlashRequest req) =>
                Reply.Ok(AiPurchasesLane.Flash(ctx.Workspace(), foreign, req)));
            g.MapPost("/fix/ops", (HttpContext ctx, AiOpsRequest req) =>
                Reply.Ok(AiPurchasesLane.ApplyOps(ctx.Workspace(), foreign, req)));
            g.MapPost("/fix/close", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.FixClosed(ctx.Workspace(), foreign)));

            // ----- operation names (AiPurchaseOperationsForm) — ordinary mode only -----
            g.MapGet("/ops", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.OpsData(ctx.Workspace(), foreign)));
            g.MapPost("/ops/apply", (HttpContext ctx, AiNameRequest req) =>
                Reply.Ok(AiPurchasesLane.ApplyName(ctx.Workspace(), foreign, req)));
            g.MapPost("/ops/revert", (HttpContext ctx, AiNameRequest req) =>
                Reply.Ok(AiPurchasesLane.RevertName(ctx.Workspace(), foreign, req)));
            g.MapPost("/ops/close", (HttpContext ctx) => Reply.Ok(AiPurchasesLane.OpsClosed(ctx.Workspace(), foreign)));

            // ----- document lines (AiPurchasePositionsForm) -----
            g.MapGet("/positions/{id:int}", (HttpContext ctx, int id, int? seq) =>
                Reply.Ok(AiPurchasesLane.Positions(ctx.Workspace(), foreign, seq, id)));
        }
    }
}
