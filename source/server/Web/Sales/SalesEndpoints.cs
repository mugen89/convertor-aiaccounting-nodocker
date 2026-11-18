using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Sales
{
    public sealed class LockedRequest<T>
    {
        public LockState Locks { get; set; }
        public T Body { get; set; }
    }

    public sealed class SetRequest
    {
        public LockState Locks { get; set; }
        public TargetRequest Target { get; set; }
    }

    public sealed class IdsRequest { public List<int> RowIds { get; set; } }
    public sealed class ClientIdRequest { public long ClientId { get; set; } }
    public sealed class AddClientRequest { public string Name { get; set; } public string Eik { get; set; } }
    public sealed class StrictRequest { public bool Locked { get; set; } public string Password { get; set; } }
    public sealed class GenerateRequest { public bool NoDiary { get; set; } public bool ConfirmInvalid { get; set; } public string FileName { get; set; } }
    public sealed class LabelRequest { public string Label { get; set; } }
    public sealed class ClearRequest { public bool OnlyAuto { get; set; } }
    public sealed class ColumnsRequest { public List<ColumnPrefDto> Columns { get; set; } }
    public sealed class TemplateSaveRequest { public TemplateDto Template { get; set; } public bool AsNew { get; set; } }
    public sealed class DynamicRunRequest { public string Token { get; set; } public TemplateDto Template { get; set; } }
    public sealed class VatRowsRequest { public List<VatLookupInput> Rows { get; set; } }
    public sealed class VatDictRequest { public List<VatEntryDto> Entries { get; set; } public bool Dedupe { get; set; } }

    public static class SalesEndpoints
    {
        private static readonly string[] StaticTemplateHeaders =
        {
            "Тип документ", "№ Документ", "Дата Документ (dd.mm.yyyy)", "клиент", "държава", "ЕИК", "ДДС №",
            "Сума Без ДДС", "ДДС", "Сума Общо", "Валута", "Счетоводна дата", "Стока/Услуга/Друго",
            "Тип плащане", "IBAN", "Коментар",
        };

        public static void MapSales(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/sales");

            g.MapGet("/state", (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                return Reply.Ok(SalesGrid.State(ws));
            });

            g.MapGet("/sources", () => Reply.Ok(new
            {
                sources = SalesImport.Sources,
                templates = SalesDialogs.LoadTemplates(),
            }));

            // ----- import -----
            g.MapPost("/import", async (HttpContext ctx) =>
            {
                var ws = ctx.Workspace();
                SalesGrid.Ensure();
                var form = await ctx.Request.ReadFormAsync();
                var files = await Uploads.SaveAllAsync(form.Files);
                string source = form["source"];
                bool credit = form["docType"] == "credit";
                bool cash = form["payment"] == "cash";
                var result = SalesImport.Import(ws, source, files, credit, cash);
                return Reply.Ok(new { result, state = SalesGrid.State(ws) });
            });

            g.MapPost("/dynamic/inspect", async (HttpContext ctx) =>
            {
                var form = await ctx.Request.ReadFormAsync();
                UploadedFile up = form.Files.Count > 0 ? await Uploads.SaveAsync(form.Files[0]) : Uploads.Require(form["token"]);
                int titleRow = int.TryParse(form["titleRow"], out var tr) ? tr : 0;
                return Reply.Ok(DynamicImportSupport.Inspect(up, titleRow));
            });

            g.MapGet("/dynamic/fields", () => Reply.Ok(SalesDialogs.DynamicFields()));

            g.MapPost("/dynamic/import", (HttpContext ctx, DynamicRunRequest req) =>
            {
                var ws = ctx.Workspace();
                SalesGrid.Ensure();
                var up = Uploads.Require(req.Token);
                return Reply.Ok(SalesDialogs.DynamicImport(ws, up, req.Template, false));
            });

            g.MapPost("/templates/{id:long}/import", async (HttpContext ctx, long id) =>
            {
                var ws = ctx.Workspace();
                SalesGrid.Ensure();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                var t = SalesDialogs.LoadTemplates().FirstOrDefault(x => x.Id == id);
                if (t == null) throw new ApiException("Шаблонът не е намерен.");
                return Reply.Ok(SalesDialogs.DynamicImport(ws, up, t, true));
            });

            g.MapPost("/templates", (TemplateSaveRequest req) => Reply.Ok(SalesDialogs.SaveTemplate(req.Template, req.AsNew)));
            g.MapDelete("/templates/{id:long}", (long id) => Reply.Ok(SalesDialogs.DeleteTemplate(id)));

            g.MapGet("/samples/{key}", (string key) =>
            {
                var info = SalesImport.Sources.FirstOrDefault(s => s.Key == key);
                string path = info?.Sample == null ? null : SampleWorkbooks.PathFor(info.Sample);
                if (path == null)
                    throw new ApiException("Шаблонът все още не е добавен.", "Липсващ шаблон");
                return Reply.Ok(new
                {
                    fileName = info.Sample,
                    mime = XlsxWriter.Mime,
                    base64 = Convert.ToBase64String(File.ReadAllBytes(path)),
                });
            });

            g.MapGet("/static-template", () => Reply.Ok(new
            {
                fileName = "Базов файл - шаблон.xlsx",
                mime = XlsxWriter.Mime,
                base64 = Convert.ToBase64String(XlsxWriter.Sheet("Импорт", StaticTemplateHeaders, null, textColumns: false)),
            }));

            // ----- grid editing -----
            g.MapPost("/cells", (HttpContext ctx, CellEditRequest req) =>
                Reply.Ok(SalesEdit.ApplyCells(ctx.Workspace(), req)));

            g.MapPost("/undo", (HttpContext ctx, LockState locks) =>
                Reply.Ok(SalesEdit.Undo(ctx.Workspace(), locks)));

            g.MapPost("/set/diary", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetDiary(ctx.Workspace(), req.Target)));
            g.MapPost("/set/diffbase", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetDiffBase(ctx.Workspace(), req.Target)));
            g.MapPost("/set/folder", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetFolder(ctx.Workspace(), req.Target)));
            g.MapPost("/set/eik", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetEik(ctx.Workspace(), req.Target, req.Locks)));
            g.MapPost("/set/payment", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetPayment(ctx.Workspace(), req.Target, req.Locks)));
            g.MapPost("/set/marker8a", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetMarker8a(ctx.Workspace(), req.Target)));
            g.MapPost("/set/accdate", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.SetAccountingDate(ctx.Workspace(), req.Target)));

            g.MapPost("/accdate/info", (HttpContext ctx, SetRequest req) => Reply.Ok(SalesEdit.AccountingDateInfo(ctx.Workspace(), req.Target)));
            g.MapPost("/rows/delete", (HttpContext ctx, IdsRequest req) => Reply.Ok(SalesEdit.DeleteRows(ctx.Workspace(), req.RowIds)));
            g.MapPost("/refresh", (HttpContext ctx) => Reply.Ok(SalesEdit.Refresh(ctx.Workspace())));
            g.MapPost("/strict", (HttpContext ctx, StrictRequest req) => Reply.Ok(SalesEdit.SetStrict(ctx.Workspace(), req.Locked, req.Password)));
            g.MapPost("/generate", (HttpContext ctx, GenerateRequest req) =>
                Reply.Ok(SalesEdit.Generate(ctx.Workspace(), req.NoDiary, req.ConfirmInvalid, req.FileName)));

            g.MapGet("/diary-preview", (HttpContext ctx, bool noDiary) =>
            {
                ctx.Workspace();
                return Reply.Ok(SalesDialogs.DiaryPreview(noDiary));
            });

            // ----- ЕИК holding area -----
            g.MapGet("/missing-eik", (HttpContext ctx) => Reply.Ok(SalesDialogs.MissingEik(ctx.Workspace())));
            g.MapPost("/missing-eik", (HttpContext ctx, MissingEikRequest req) => Reply.Ok(SalesDialogs.SaveMissingEik(ctx.Workspace(), req)));

            // ----- clients -----
            g.MapPost("/client/select", (HttpContext ctx, ClientIdRequest req) => Reply.Ok(SalesDialogs.SelectClient(ctx.Workspace(), req.ClientId)));
            g.MapPost("/clients", (HttpContext ctx, AddClientRequest req) => Reply.Ok(SalesDialogs.AddClient(ctx.Workspace(), req.Name, req.Eik)));
            g.MapGet("/client/settings", (HttpContext ctx) =>
            {
                ctx.Workspace();
                SalesGrid.Ensure();
                var active = AppState.ActiveClient;
                return Reply.Ok(new
                {
                    settings = SalesDialogs.Settings(),
                    copySources = AppState.Clients.Where(c => active == null || c.Id != active.Id)
                                                  .Select(c => new { id = c.Id, name = c.Name }).ToList(),
                });
            });
            g.MapGet("/client/copy-source/{id:long}", (long id) => Reply.Ok(SalesDialogs.CopySource(id)));
            g.MapPut("/client/settings", (HttpContext ctx, ClientSettingsDto dto) => Reply.Ok(SalesDialogs.SaveSettings(ctx.Workspace(), dto)));

            g.MapGet("/client/columns", (HttpContext ctx) => { ctx.Workspace(); SalesGrid.Ensure(); return Reply.Ok(SalesDialogs.Columns()); });
            g.MapGet("/client/columns/from/{id:long}", (long id) => Reply.Ok(SalesDialogs.ColumnsFrom(id)));
            g.MapPut("/client/columns", (HttpContext ctx, ColumnsRequest req) => Reply.Ok(SalesDialogs.SaveColumns(ctx.Workspace(), req.Columns)));

            // ----- ДДС № речник -----
            g.MapGet("/vat", (HttpContext ctx) => { ctx.Workspace(); SalesGrid.Ensure(); return Reply.Ok(SalesVat.State()); });
            g.MapPost("/vat/apply", (HttpContext ctx, VatRowsRequest req) => Reply.Ok(SalesVat.Apply(ctx.Workspace(), req.Rows)));
            g.MapPost("/vat/add-manual", (HttpContext ctx, VatRowsRequest req) => { ctx.Workspace(); return Reply.Ok(SalesVat.AddManual(req.Rows)); });
            g.MapPut("/vat/dictionary", (HttpContext ctx, VatDictRequest req) => { ctx.Workspace(); return Reply.Ok(SalesVat.SaveDictionary(req.Entries, req.Dedupe)); });
            g.MapPost("/vat/import", async (HttpContext ctx) =>
            {
                ctx.Workspace();
                var form = await ctx.Request.ReadFormAsync();
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var up = await Uploads.SaveAsync(form.Files[0]);
                return Reply.Ok(SalesVat.ImportDictionary(up));
            });
            g.MapGet("/vat/export", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(SalesVat.ExportDictionary()); });
            g.MapGet("/vat/template", () => Reply.Ok(SalesVat.Template()));
            g.MapPost("/vat/export-missing", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(SalesVat.ExportMissing(null)); });
            g.MapGet("/vat/source/{id:long}", (long id) => Reply.Ok(SalesVat.SourcePreview(id)));
            g.MapPost("/vat/transfer", (HttpContext ctx, ClientIdRequest req) => { ctx.Workspace(); return Reply.Ok(SalesVat.Transfer(req.ClientId)); });

            // ----- saved states -----
            g.MapGet("/checkpoints", (HttpContext ctx) => { ctx.Workspace(); return Reply.Ok(SalesDialogs.Checkpoints(null)); });
            g.MapPost("/checkpoints", (HttpContext ctx, LabelRequest req) => { ctx.Workspace(); return Reply.Ok(SalesDialogs.SaveCheckpoint(req.Label)); });
            g.MapPost("/checkpoints/{id:long}/restore", (HttpContext ctx, long id) => Reply.Ok(SalesDialogs.RestoreCheckpoint(ctx.Workspace(), id)));
            g.MapDelete("/checkpoints/{id:long}", (long id) => Reply.Ok(SalesDialogs.DeleteCheckpoint(id)));
            g.MapPost("/checkpoints/clear", (ClearRequest req) => Reply.Ok(SalesDialogs.ClearCheckpoints(req.OnlyAuto, null)));
        }
    }
}
