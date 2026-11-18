using System.Collections.Generic;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiMicroinvest
{
    public sealed class SheetRequest { public int Index { get; set; } }
    public sealed class ReasonRequest { public List<int> RowIds { get; set; } public string Value { get; set; } }
    public sealed class ConvertRequest { public string Target { get; set; } }

    // /api/microinvest/…
    public static class MicroinvestEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/microinvest");

            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(MicroinvestLauncher.State(ctx.Workspace())));

            g.MapPost("/file", async (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(MicroinvestLauncher.SelectFile(ws, up));
            });

            g.MapPost("/sheet", (HttpContext ctx, SheetRequest req) =>
                Reply.Ok(MicroinvestLauncher.SelectSheet(ctx.Workspace(), req.Index)));

            g.MapPost("/target", (HttpContext ctx, ConvertRequest req) =>
            {
                MicroinvestLauncher.SetTarget(ctx.Workspace(), req.Target);
                return Reply.Ok(new { saved = true });
            });

            g.MapPost("/test", (HttpContext ctx) => Reply.Ok(MicroinvestLauncher.Test(ctx.Workspace())));

            g.MapPost("/reason", (HttpContext ctx, ReasonRequest req) =>
                Reply.Ok(MicroinvestLauncher.SetReason(ctx.Workspace(), req.RowIds, req.Value)));

            g.MapPost("/convert", (HttpContext ctx, ConvertRequest req) =>
                Reply.Ok(MicroinvestLauncher.Convert(ctx.Workspace(), req.Target)));
        }
    }
}
