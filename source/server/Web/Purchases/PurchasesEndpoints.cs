using System.Collections.Generic;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Purchases
{
    public sealed class PurchaseIdsRequest { public List<int> RowIds { get; set; } }
    public sealed class PurchaseClientIdRequest { public long ClientId { get; set; } }
    public sealed class PurchaseStrictRequest { public bool On { get; set; } }
    public sealed class PurchaseGenerateRequest { public string FileName { get; set; } }
    public sealed class PurchaseTemplateSaveRequest { public TemplateDto Template { get; set; } public bool AsNew { get; set; } }
    public sealed class PurchaseDynamicRunRequest { public string Token { get; set; } public TemplateDto Template { get; set; } }

    // /api/purchases/… — every request has already run the module's enter hook
    // (PurchasesGrid.Ensure) under the workspace's SessionSet.
    public static class PurchasesEndpoints
    {
        public static void MapPurchases(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/purchases");

            g.MapGet("/state", (HttpContext ctx) => Reply.Ok(PurchasesGrid.State(ctx.Workspace())));

            // ----- dynamic import + templates (the shared DynamicImportDialog) -----
            g.MapGet("/dynamic/fields", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesImport.DynamicFields()); });

            g.MapPost("/dynamic/inspect", async (HttpContext ctx) =>
            {
                ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                UploadedFile up = form.Files.Count > 0 ? await Uploads.SaveAsync(form.Files[0]) : Uploads.Require(form["token"]);
                int titleRow = int.TryParse(form["titleRow"], out var tr) ? tr : 0;
                return Reply.Ok(DynamicImportSupport.Inspect(up, titleRow));
            });

            g.MapPost("/dynamic/import", (HttpContext ctx, PurchaseDynamicRunRequest req) =>
            {
                var ws = ctx.Workspace();
                var up = Uploads.Require(req?.Token);
                return Reply.Ok(PurchasesImport.DynamicImport(ws, up, req.Template));
            });

            g.MapPost("/templates", (HttpContext ctx, PurchaseTemplateSaveRequest req) =>
            {
                ctx.Workspace();
                return Reply.Ok(PurchasesImport.SaveTemplate(req?.Template, req?.AsNew ?? false));
            });
            g.MapDelete("/templates/{id:long}", (HttpContext ctx, long id) =>
            {
                ctx.Workspace();
                return Reply.Ok(PurchasesImport.DeleteTemplate(id));
            });

            // ----- grid editing -----
            g.MapPost("/cells", (HttpContext ctx, PurchaseCellEditRequest req) =>
                Reply.Ok(PurchasesEdit.ApplyCells(ctx.Workspace(), req)));
            g.MapPost("/undo", (HttpContext ctx, PurchaseLocks locks) =>
                Reply.Ok(PurchasesEdit.Undo(ctx.Workspace(), locks)));

            // ----- the toolbar setters -----
            g.MapPost("/set/folder", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetFolder(ctx.Workspace(), req?.Target)));
            g.MapPost("/set/eik", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetEik(ctx.Workspace(), req?.Target, req?.Locks)));
            g.MapPost("/set/payment", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetPayment(ctx.Workspace(), req?.Target, req?.Locks)));
            g.MapPost("/set/expense", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetExpense(ctx.Workspace(), req?.Target)));
            g.MapPost("/set/origin", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetOrigin(ctx.Workspace(), req?.Target)));
            g.MapPost("/set/accdate", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetAccountingDate(ctx.Workspace(), req?.Target)));
            g.MapPost("/set/treatment", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.SetTreatment(ctx.Workspace(), req?.Target, req?.Locks)));
            g.MapPost("/set/remember", (HttpContext ctx, PurchaseSetRequest req) => Reply.Ok(PurchasesEdit.RememberSuppliers(ctx.Workspace(), req?.Target, req?.Locks)));

            g.MapPost("/rows/delete", (HttpContext ctx, PurchaseIdsRequest req) => Reply.Ok(PurchasesEdit.DeleteRows(ctx.Workspace(), req?.RowIds)));
            g.MapPost("/refresh", (HttpContext ctx) => Reply.Ok(PurchasesEdit.Refresh(ctx.Workspace())));
            g.MapPost("/strict", (HttpContext ctx, PurchaseStrictRequest req) => Reply.Ok(PurchasesEdit.SetStrict(ctx.Workspace(), req?.On ?? true)));
            g.MapPost("/generate", (HttpContext ctx, PurchaseGenerateRequest req) => Reply.Ok(PurchasesEdit.Generate(ctx.Workspace(), req?.FileName)));

            g.MapGet("/diary-preview", (HttpContext ctx, bool? ignoreForeign) =>
            {
                ctx.Workspace();
                return Reply.Ok(PurchasesDialogs.DiaryPreview(ignoreForeign ?? false));
            });

            // ----- Редове без ЕИК -----
            g.MapGet("/missing-eik", (HttpContext ctx) => Reply.Ok(PurchasesDialogs.MissingEik(ctx.Workspace())));
            g.MapPost("/missing-eik", (HttpContext ctx, MissingEikSaveRequest req) => Reply.Ok(PurchasesDialogs.SaveMissingEik(ctx.Workspace(), req)));
            g.MapPost("/missing-eik/autofill", (HttpContext ctx, MissingEikRowsRequest req) => Reply.Ok(PurchasesDialogs.AutoFill(ctx.Workspace(), req?.Rows)));
            g.MapPost("/missing-eik/suppliers", (HttpContext ctx, MissingEikRowsRequest req) => Reply.Ok(PurchasesDialogs.Suppliers(ctx.Workspace(), req?.Rows)));
            g.MapPost("/missing-eik/suppliers/apply", (HttpContext ctx, SupplierApplyRequest req) => Reply.Ok(PurchasesDialogs.ApplySuppliers(ctx.Workspace(), req)));

            // ----- clients -----
            g.MapPost("/client/select", (HttpContext ctx, PurchaseClientIdRequest req) => Reply.Ok(PurchasesDialogs.SelectClient(ctx.Workspace(), req?.ClientId ?? 0)));
            g.MapPost("/clients", (HttpContext ctx, AddPurchaseClientRequest req) => Reply.Ok(PurchasesDialogs.AddClient(ctx.Workspace(), req)));
            g.MapPost("/client/delete", (HttpContext ctx, PurchaseClientIdRequest req) => Reply.Ok(PurchasesDialogs.DeleteClient(ctx.Workspace(), req?.ClientId ?? 0)));
            g.MapGet("/client/settings", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesDialogs.Settings()); });
            g.MapGet("/client/copy-source/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(PurchasesDialogs.CopySource(id)); });
            g.MapPut("/client/settings", (HttpContext ctx, PurchaseSettingsDto dto) => Reply.Ok(PurchasesDialogs.SaveSettings(ctx.Workspace(), dto)));

            g.MapGet("/client/columns", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesDialogs.Columns()); });
            g.MapGet("/client/columns/from/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(PurchasesDialogs.ColumnsFrom(id)); });
            g.MapPut("/client/columns", (HttpContext ctx, PurchaseColumnsRequest req) => Reply.Ok(PurchasesDialogs.SaveColumns(ctx.Workspace(), req?.Columns)));

            // ----- ДДС № речник -----
            g.MapGet("/vat", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.State()); });
            g.MapPost("/vat/apply", (HttpContext ctx, PurchaseVatRowsRequest req) => Reply.Ok(PurchasesVat.Apply(ctx.Workspace(), req?.Rows)));
            g.MapPost("/vat/add-manual", (HttpContext ctx, PurchaseVatRowsRequest req) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.AddManual(req?.Rows)); });
            g.MapPut("/vat/dictionary", (HttpContext ctx, PurchaseVatDictRequest req) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.SaveDictionary(req?.Entries, req?.Dedupe ?? false)); });
            g.MapPost("/vat/import", async (HttpContext ctx) =>
            {
                ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(PurchasesVat.ImportDictionary(up));
            });
            g.MapGet("/vat/export", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.ExportDictionary()); });
            g.MapGet("/vat/template", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.Template()); });
            g.MapPost("/vat/export-missing", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.ExportMissing()); });
            g.MapGet("/vat/source/{id:long}", (HttpContext ctx, long id) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.SourcePreview(id)); });
            g.MapPost("/vat/transfer", (HttpContext ctx, PurchaseClientIdRequest req) => { ctx.Workspace(); return Reply.Ok(PurchasesVat.Transfer(req?.ClientId ?? 0)); });
        }
    }
}
