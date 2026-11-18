using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Protocols;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Protocols
{
    public static class ProtocolsEndpoints
    {
        public static void MapProtocols(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/protocols");

            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(ProtocolsGrid.State(ctx.Workspace())));

            // ----- grid editing -----
            g.MapPost("/cells", (HttpContext ctx, ProtocolCellEditRequest req) =>
                Reply.Ok(ProtocolsEdit.ApplyCells(ctx.Workspace(), req)));
            g.MapPost("/undo", (HttpContext ctx) => Reply.Ok(ProtocolsEdit.Undo(ctx.Workspace())));
            g.MapPost("/rows/delete", (HttpContext ctx, ProtocolIdsRequest req) =>
                Reply.Ok(ProtocolsEdit.DeleteRows(ctx.Workspace(), req?.RowIds)));

            // ----- масови настройки -----
            g.MapPost("/set/credit", (HttpContext ctx, ProtocolSetRequest req) => Reply.Ok(ProtocolsEdit.SetCredit(ctx.Workspace(), req)));
            g.MapPost("/set/marker", (HttpContext ctx, ProtocolSetRequest req) => Reply.Ok(ProtocolsEdit.SetMarker(ctx.Workspace(), req)));
            g.MapPost("/set/vatrate", (HttpContext ctx, ProtocolSetRequest req) => Reply.Ok(ProtocolsEdit.SetVatRate(ctx.Workspace(), req)));
            g.MapPost("/set/folder", (HttpContext ctx, ProtocolSetRequest req) => Reply.Ok(ProtocolsEdit.SetFolder(ctx.Workspace(), req)));
            g.MapPost("/skip-bulgarian", (HttpContext ctx, ProtocolFlagRequest req) =>
                Reply.Ok(ProtocolsEdit.SetSkipBulgarian(ctx.Workspace(), req?.Value ?? true)));

            // ----- номерация и дати -----
            g.MapPost("/ui", (HttpContext ctx, ProtocolUiRequest req) => Reply.Ok(ProtocolsEdit.SetUi(ctx.Workspace(), req)));
            g.MapPost("/dates/mode", (HttpContext ctx, ProtocolDateModeRequest req) =>
                Reply.Ok(ProtocolsEdit.SetProtocolDateMode(ctx.Workspace(), req?.ProtocolFromDoc ?? true)));
            g.MapPost("/dates/apply", (HttpContext ctx, ProtocolUiRequest req) => Reply.Ok(ProtocolsEdit.ApplyDates(ctx.Workspace(), req)));
            g.MapPost("/numbering/last", (HttpContext ctx, ProtocolTextRequest req) =>
                Reply.Ok(ProtocolsEdit.SetLastNo(ctx.Workspace(), req?.Text)));
            g.MapPost("/numbering/renumber", (HttpContext ctx, ProtocolTextRequest req) =>
                Reply.Ok(ProtocolsEdit.Renumber(ctx.Workspace(), req?.Text)));

            // ----- генериране и прегледи -----
            g.MapPost("/generate", (HttpContext ctx, ProtocolGenerateRequest req) =>
                Reply.Ok(ProtocolsEdit.Generate(ctx.Workspace(), req ?? new ProtocolGenerateRequest())));
            g.MapGet("/ledger/sales", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ProtocolsDialogs.SalesLedger()); });
            g.MapGet("/ledger/purchases", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ProtocolsDialogs.PurchaseLedger()); });

            // ----- import (dynamic templates, a separate store) -----
            g.MapGet("/dynamic/fields", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ProtocolsImport.DynamicFields()); });
            g.MapPost("/dynamic/inspect", async (HttpContext ctx) =>
            {
                ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                UploadedFile up = form.Files.Count > 0 ? await Uploads.SaveAsync(form.Files[0]) : Uploads.Require(form["token"]);
                int titleRow = int.TryParse(form["titleRow"], out var tr) ? tr : 0;
                return Reply.Ok(DynamicImportSupport.Inspect(up, titleRow));
            });
            g.MapPost("/dynamic/import", (HttpContext ctx, ProtocolDynamicRunRequest req) =>
            {
                var ws = ctx.Workspace();
                var up = Uploads.Require(req?.Token);
                return Reply.Ok(ProtocolsImport.DynamicImport(ws, up, req.Template));
            });
            g.MapPost("/templates", (HttpContext ctx, ProtocolTemplateSaveRequest req) =>
            {
                ctx.Workspace();
                return Reply.Ok(ProtocolsImport.SaveTemplate(req?.Template, req?.AsNew ?? false));
            });
            g.MapDelete("/templates/{id:long}", (HttpContext ctx, long id) =>
            {
                ctx.Workspace();
                return Reply.Ok(ProtocolsImport.DeleteTemplate(id));
            });

            // ----- временна таблица -----
            g.MapGet("/missing-eik", (HttpContext ctx) => Reply.Ok(ProtocolsImport.MissingEik(ctx.Workspace())));
            g.MapPost("/missing-eik", (HttpContext ctx, ProtocolMissingEikRequest req) =>
                Reply.Ok(ProtocolsImport.SaveMissingEik(ctx.Workspace(), req)));
            g.MapPost("/missing-eik/fill", (HttpContext ctx, ProtocolMissingEikRequest req) =>
                Reply.Ok(ProtocolsImport.FillFromImport(ctx.Workspace(), req)));

            // ----- clients -----
            g.MapPost("/client/select", (HttpContext ctx, ProtocolClientIdRequest req) =>
                Reply.Ok(ProtocolsDialogs.SelectClient(ctx.Workspace(), req?.ClientId ?? 0)));
            g.MapPost("/clients", (HttpContext ctx, ProtocolAddClientRequest req) =>
                Reply.Ok(ProtocolsDialogs.AddClient(ctx.Workspace(), req)));
            g.MapDelete("/clients/{id:long}", (HttpContext ctx, long id) =>
                Reply.Ok(ProtocolsDialogs.DeleteClient(ctx.Workspace(), id)));
            g.MapGet("/client/settings", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ProtocolsDialogs.Settings()); });
            g.MapPut("/client/settings", (HttpContext ctx, ProtocolSettingsDto dto) =>
                Reply.Ok(ProtocolsDialogs.SaveSettings(ctx.Workspace(), dto)));

            g.MapGet("/client/columns", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ProtocolsDialogs.Columns()); });
            g.MapGet("/client/columns/from/{id:long}", (HttpContext ctx, long id) =>
            {
                ctx.Workspace();
                return Reply.Ok(ProtocolsDialogs.ColumnsFrom(id));
            });
            g.MapPut("/client/columns", (HttpContext ctx, ProtocolColumnsRequest req) =>
                Reply.Ok(ProtocolsDialogs.SaveColumns(ctx.Workspace(), req?.Columns)));
        }
    }
}
