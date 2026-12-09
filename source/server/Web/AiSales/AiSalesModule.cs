using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.AiSales;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web
{
    public static partial class ModuleCatalog
    {
        // Stateless lane: no "enter" hook (no client list, no lazy tables).
        static partial void RegisterAiSales()
        {
            ModuleRegistry.Register("ai-sales", null, app => app.MapAiSales());
        }
    }
}

namespace SchetiSalesConvertor.Web.AiSales
{
    public static class AiSalesEndpoints
    {
        public static void MapAiSales(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/ai-sales");

            // ----- launcher (AiAccountingHubForm) -----
            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(AiSalesLane.State(ctx.Workspace())));

            g.MapPost("/file", async (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(AiSalesLane.SelectFile(ws, up));
            });

            g.MapPost("/options", (HttpContext ctx, AiOptionsRequest req) =>
                Reply.Ok(AiSalesLane.SetOptions(ctx.Workspace(), req)));
            g.MapPost("/test", (HttpContext ctx) => Reply.Ok(AiSalesLane.Test(ctx.Workspace())));
            g.MapPost("/convert", (HttpContext ctx, AiConvertRequest req) =>
                Reply.Ok(AiSalesLane.Convert(ctx.Workspace(), req)));
            g.MapPost("/split", (HttpContext ctx) => Reply.Ok(AiSalesLane.Split(ctx.Workspace())));
            // „Вид Клиент" (until 2026-12-07 „Клиент във валута") — the rate's day for documents in another currency (2026-12-06)
            g.MapPost("/rate-date", (HttpContext ctx, AiRateDateRequest req) =>
                Reply.Ok(AiSalesLane.RateDate(ctx.Workspace(), req)));
            g.MapPost("/subtotal", (HttpContext ctx, AiConfirmRequest req) =>
                Reply.Ok(AiSalesLane.SubtotalFromLauncher(ctx.Workspace(), req)));

            // ----- fix-issues editor (AiAccountingSalesForm) -----
            g.MapGet("/fix", (HttpContext ctx) => Reply.Ok(AiSalesLane.FixData(ctx.Workspace())));
            g.MapGet("/fix/doc/{id:int}", (HttpContext ctx, int id, int? seq) =>
                Reply.Ok(AiSalesLane.Detail(ctx.Workspace(), seq, id)));
            g.MapPost("/fix/cells", (HttpContext ctx, AiCellsRequest req) =>
                Reply.Ok(AiSalesLane.Cells(ctx.Workspace(), req)));
            g.MapPost("/fix/flash", (HttpContext ctx, AiFlashRequest req) =>
                Reply.Ok(AiSalesLane.Flash(ctx.Workspace(), req)));
            g.MapPost("/fix/ops", (HttpContext ctx, AiOpsRequest req) =>
                Reply.Ok(AiSalesLane.ApplyOps(ctx.Workspace(), req)));
            g.MapPost("/fix/subtotal", (HttpContext ctx, AiConfirmRequest req) =>
                Reply.Ok(AiSalesLane.SubtotalFromEditor(ctx.Workspace(), req)));
            g.MapPost("/fix/close", (HttpContext ctx) => Reply.Ok(AiSalesLane.FixClosed(ctx.Workspace())));

            // ----- operation names (AiAccountingOperationsForm) -----
            g.MapGet("/ops", (HttpContext ctx) => Reply.Ok(AiSalesLane.OpsData(ctx.Workspace())));
            g.MapPost("/ops/apply", (HttpContext ctx, AiNameRequest req) =>
                Reply.Ok(AiSalesLane.ApplyName(ctx.Workspace(), req)));
            g.MapPost("/ops/revert", (HttpContext ctx, AiNameRequest req) =>
                Reply.Ok(AiSalesLane.RevertName(ctx.Workspace(), req)));
            g.MapPost("/ops/close", (HttpContext ctx) => Reply.Ok(AiSalesLane.OpsClosed(ctx.Workspace())));

            // ----- positions (AiAccountingPositionsForm) -----
            g.MapGet("/positions/{id:int}", (HttpContext ctx, int id, int? seq) =>
                Reply.Ok(AiSalesLane.Positions(ctx.Workspace(), seq, id)));

            // ----- Development only: the regression gate's raw-sample output -----
            if (AiDev.Enabled(app))
                g.MapPost("/dev/generate", (HttpContext ctx, AiConvertRequest req) =>
                    Reply.Ok(AiSalesLane.DevGenerate(ctx.Workspace(), req)));
        }
    }
}
