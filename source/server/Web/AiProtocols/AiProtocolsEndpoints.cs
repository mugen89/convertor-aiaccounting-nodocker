using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    public sealed class LastNoRequest
    {
        public AiProtocolSettingsDto Settings { get; set; }
        public string LastWritten { get; set; }
    }

    // /api/ai-protocols/… — the launcher, the review editor, the operations
    // editor and the two ledger previews.
    public static class AiProtocolsEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/ai-protocols");

            // ----- launcher -----
            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(AiProtocolsLauncher.State(ctx.Workspace())));

            g.MapPost("/file", async (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(AiProtocolsLauncher.SelectFile(ws, up));
            });

            g.MapPost("/test", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsLauncher.Test(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            g.MapPost("/revalidate", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsLauncher.Revalidate(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            g.MapPost("/convert", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsLauncher.Convert(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            g.MapPost("/last-no", (HttpContext ctx, LastNoRequest req) =>
                Reply.Ok(AiProtocolsLauncher.AcceptLastNo(ctx.Workspace(), req.Settings, req.LastWritten)));

            // Launcher close / explicit save. No workspace needed: the settings
            // are per user (or per visitor without an account), not per tab
            // (the page also calls this on leave).
            g.MapPost("/settings", (HttpContext ctx, SettingsRequest req) =>
            {
                AiProtocolsLauncher.SaveSettings(Guests.Current(ctx), AiProtocolSettingsMap.Read(req.Settings));
                return Reply.Ok(new { saved = true });
            });

            // ----- ledger previews -----
            g.MapPost("/ledger/sales", (HttpContext ctx, SettingsRequest req) =>
            {
                var ws = ctx.Workspace();
                var s = AiProtocolSettingsMap.Read(req.Settings);
                var batch = AiProtocolsLauncher.ForPreview(ws, s);
                return Reply.Ok(new { view = AiProtocolsLedgers.Sales(batch, s), work = AiProtocolsLauncher.Work(AiProtocolWork.Of(ws)) });
            });

            g.MapPost("/ledger/purchases", (HttpContext ctx, SettingsRequest req) =>
            {
                var ws = ctx.Workspace();
                var s = AiProtocolSettingsMap.Read(req.Settings);
                var batch = AiProtocolsLauncher.ForPreview(ws, s);
                return Reply.Ok(new { view = AiProtocolsLedgers.Purchases(batch, s), work = AiProtocolsLauncher.Work(AiProtocolWork.Of(ws)) });
            });

            // ----- review / fix editor -----
            g.MapPost("/review", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsReview.View(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            g.MapPost("/review/cells", (HttpContext ctx, ReviewCellsRequest req) =>
                Reply.Ok(AiProtocolsReview.ApplyCells(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings), req.Op, req.Writes)));

            g.MapPost("/review/eik", (HttpContext ctx, ReviewRowsRequest req) =>
                Reply.Ok(AiProtocolsReview.SetEik(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings), req.RowIds, req.Value)));

            g.MapPost("/review/fill-eik", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsReview.FillEik(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            g.MapPost("/review/include", (HttpContext ctx, ReviewRowsRequest req) =>
                Reply.Ok(AiProtocolsReview.SetIncluded(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings), req.RowIds, req.Included)));

            // The review window closed: the launcher re-validates and repaints.
            g.MapPost("/review/close", (HttpContext ctx, SettingsRequest req) =>
                Reply.Ok(AiProtocolsLauncher.AfterReview(ctx.Workspace(), AiProtocolSettingsMap.Read(req.Settings))));

            // ----- „Операции по дневници" -----
            g.MapGet("/operations", (HttpContext ctx) => Reply.Ok(AiProtocolsOperations.Usage(ctx.Workspace())));

            g.MapPut("/operations", (HttpContext ctx, OperationsSaveRequest req) =>
                Reply.Ok(AiProtocolsOperations.Save(ctx.Workspace(), req.Settings, req.Rules)));
        }
    }
}
