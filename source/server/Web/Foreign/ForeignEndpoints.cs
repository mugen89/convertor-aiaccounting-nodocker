using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Foreign;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Foreign
{
    // /api/foreign/... — the „Чуждестранни документи" module. Every request
    // first runs ForeignGrid.Ensure (the module registry's enter hook), which is
    // what opening ForeignForm did: lazy schema + client list, a default client,
    // and the Attach of this workspace's purchase / protocol statics.
    public static class ForeignEndpoints
    {
        public static void MapForeign(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/foreign");

            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(ForeignGrid.State(ctx.Workspace())));

            // ----- grid editing -----
            g.MapPost("/cells", (HttpContext ctx, ForeignCellEditRequest req) =>
                Reply.Ok(ForeignEdit.ApplyCells(ctx.Workspace(), req)));
            g.MapPost("/undo", (HttpContext ctx) => Reply.Ok(ForeignEdit.Undo(ctx.Workspace())));

            // ----- „Бързи настройки" -----
            g.MapPost("/set/folder", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetFolder(ctx.Workspace(), req)));
            g.MapPost("/set/payment", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetPayment(ctx.Workspace(), req)));
            g.MapPost("/set/treatment", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetTreatment(ctx.Workspace(), req)));
            g.MapPost("/set/origin", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetOrigin(ctx.Workspace(), req)));
            g.MapPost("/set/rate", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetRate(ctx.Workspace(), req)));
            g.MapPost("/set/marker", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetMarker(ctx.Workspace(), req)));
            g.MapPost("/set/credit", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetCredit(ctx.Workspace(), req)));
            g.MapPost("/set/purchdate", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetPurchaseDate(ctx.Workspace(), req)));
            g.MapPost("/set/protodate", (HttpContext ctx, ForeignSetRequest req) => Reply.Ok(ForeignEdit.SetProtocolDate(ctx.Workspace(), req)));
            g.MapPost("/renumber", (HttpContext ctx, ForeignRenumberRequest req) => Reply.Ok(ForeignEdit.Renumber(ctx.Workspace(), req?.LastNo)));

            // ----- „Данни" / „Изход" -----
            g.MapPost("/refresh", (HttpContext ctx) => Reply.Ok(ForeignEdit.Refresh(ctx.Workspace())));
            g.MapPost("/rows/delete", (HttpContext ctx, ForeignIdsRequest req) => Reply.Ok(ForeignEdit.DeleteRows(ctx.Workspace(), req?.RowIds)));
            g.MapPost("/strict", (HttpContext ctx, ForeignStrictRequest req) => Reply.Ok(ForeignEdit.SetStrict(ctx.Workspace(), req?.On ?? true)));
            g.MapPost("/generate", (HttpContext ctx, ForeignGenerateRequest req) =>
                Reply.Ok(ForeignEdit.Generate(ctx.Workspace(), req?.Confirmed)));

            g.MapGet("/preview/purchases", (HttpContext ctx, bool? asBulgarian) =>
            {
                ctx.Workspace();
                return Reply.Ok(ForeignLedger.Purchases(asBulgarian ?? false));
            });
            g.MapGet("/preview/prod", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignLedger.ProtocolSales()); });
            g.MapGet("/preview/pok", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignLedger.ProtocolPurchases()); });

            // ----- dynamic import + templates (the shared DynamicImportDialog) -----
            g.MapGet("/dynamic/fields", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignDialogs.DynamicFields()); });

            g.MapPost("/dynamic/inspect", async (HttpContext ctx) =>
            {
                ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                UploadedFile up = form.Files.Count > 0 ? await Uploads.SaveAsync(form.Files[0]) : Uploads.Require(form["token"]);
                int titleRow = int.TryParse(form["titleRow"], out var tr) ? tr : 0;
                return Reply.Ok(DynamicImportSupport.Inspect(up, titleRow));
            });

            g.MapPost("/dynamic/import", (HttpContext ctx, ForeignDynamicRunRequest req) =>
            {
                var ws = ctx.Workspace();
                var up = Uploads.Require(req?.Token);
                return Reply.Ok(ForeignDialogs.DynamicImport(ws, up, req?.Template));
            });

            g.MapPost("/templates", (HttpContext ctx, ForeignTemplateSaveRequest req) =>
            {
                ctx.Workspace();
                return Reply.Ok(ForeignDialogs.SaveTemplate(req?.Template, req?.AsNew ?? false));
            });
            g.MapDelete("/templates/{id:long}", (HttpContext ctx, long id) =>
            {
                ctx.Workspace();
                return Reply.Ok(ForeignDialogs.DeleteTemplate(id));
            });

            // ----- временна таблица -----
            g.MapGet("/missing-eik", (HttpContext ctx) => Reply.Ok(ForeignTempTable.Open(ctx.Workspace())));
            g.MapPost("/missing-eik/cells", (HttpContext ctx, ForeignTempEditRequest req) => Reply.Ok(ForeignTempTable.Edit(ctx.Workspace(), req)));
            g.MapPost("/missing-eik/check", (HttpContext ctx, ForeignTempCheckRequest req) => Reply.Ok(ForeignTempTable.CheckAll(ctx.Workspace(), req?.Value ?? true)));
            g.MapPost("/missing-eik/fill", (HttpContext ctx) => Reply.Ok(ForeignTempTable.FillFromImport(ctx.Workspace())));
            g.MapPost("/missing-eik/discard", (HttpContext ctx) => Reply.Ok(ForeignTempTable.Discard(ctx.Workspace())));
            g.MapPost("/missing-eik/add", (HttpContext ctx) => Reply.Ok(ForeignTempTable.Add(ctx.Workspace())));
            g.MapPost("/missing-eik/close", (HttpContext ctx) => Reply.Ok(ForeignTempTable.Close(ctx.Workspace())));

            // ----- clients -----
            g.MapPost("/client/select", (HttpContext ctx, ForeignClientIdRequest req) =>
                Reply.Ok(ForeignDialogs.SelectClient(ctx.Workspace(), req?.ClientId ?? 0)));
            g.MapGet("/clients/copy-sources", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignDialogs.CopySources()); });
            g.MapPost("/clients", (HttpContext ctx, ForeignAddClientRequest req) => Reply.Ok(ForeignDialogs.AddClient(ctx.Workspace(), req)));
            g.MapPost("/client/delete", (HttpContext ctx) => Reply.Ok(ForeignDialogs.DeleteClient(ctx.Workspace())));
            g.MapGet("/client/settings", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignDialogs.Settings()); });
            g.MapPut("/client/settings", (HttpContext ctx, ForeignSettingsDto dto) => Reply.Ok(ForeignDialogs.SaveSettings(ctx.Workspace(), dto)));

            g.MapGet("/client/columns", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(ForeignDialogs.Columns()); });
            g.MapGet("/client/columns/from/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(ForeignDialogs.ColumnsFrom(id)); });
            g.MapPut("/client/columns", (HttpContext ctx, ForeignColumnsRequest req) => Reply.Ok(ForeignDialogs.SaveColumns(ctx.Workspace(), req?.Columns)));

            // ----- архив -----
            g.MapGet("/archive", (HttpContext ctx, long? clientId) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.List(clientId ?? 0)); });
            g.MapGet("/archive/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.Details(id)); });
            g.MapPost("/archive/{id:long}/note", (HttpContext ctx, long id, ForeignNoteRequest req) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.SaveNote(id, req?.Note)); });
            g.MapGet("/archive/{id:long}/files", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.Files(id)); });
            g.MapDelete("/archive/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.Delete(id)); });
            g.MapPost("/archive/delete-all", (HttpContext ctx, ForeignArchiveClearRequest req) => { ctx.Workspace(); return Reply.Ok(ForeignArchive.DeleteAll(req?.ClientId ?? 0)); });
        }
    }
}
