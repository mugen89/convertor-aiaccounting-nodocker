using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Diaries
{
    using global::DiaryCompare.Core.Comparison;
    using global::DiaryCompare.Core.Export;
    using global::DiaryCompare.Core.Model;
    using global::DiaryCompare.Core.Parsing;

    public sealed class DcIdsRequest { public List<int> Ids { get; set; } }
    public sealed class DcSideRequest { public string Side { get; set; } }
    // preset: "common" | "all"; otherwise from / to ("2025-05") and which picker moved ("from" | "to");
    // changed = "range" for a selection on the coverage strip.
    public sealed class DcWindowRequest
    {
        public string Preset { get; set; }
        public string From { get; set; }
        public string To { get; set; }
        public string Changed { get; set; }
    }
    public sealed class DcCorrectionsRequest { public string Target { get; set; } }
    public sealed class DcShownRequest { public List<int> Ids { get; set; } public string Description { get; set; } }

    // /api/diary-compare/… — „Сравнение на дневници" (НАП ⇄ Счетоводство+).
    //
    // Part of the paid access since 2026-11-18, like the converters
    // (ModuleGroups.Tools → ModuleGroups.IsPaid → Access.CanUse: activation or the
    // trial; otherwise browse only — the page opens, a comparison is refused).
    // Visitors used it until 2026-11-17, every signed-in account until 2026-11-18;
    // ApiPipeline answers a visitor 401. Nothing here
    // opens the database: files, period and results live in the tab's workspace
    // (DcSession), options in the browser. The reports are the standalone app's own
    // writers (Domain/DiaryCompare/Export, ClosedXML) and are not kept in
    // „Моите файлове" — they are not conversions.
    public static class DiaryCompareEndpoints
    {
        public static void Map(IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/diary-compare");

            // A reload of the same tab gets its files and its last comparison back.
            g.MapGet("/state", (HttpContext ctx) =>
            {
                var s = Session(ctx);
                return Reply.Ok(new { state = DiaryCompareView.State(s), result = DiaryCompareView.Result(s) });
            });

            // FileListPanel.FilesAdded → AddFilesAsync. "/file" on purpose: the pipeline
            // logs it as an import and counts it against a visitor's upload limit.
            g.MapPost("/file", async (HttpContext ctx) =>
            {
                var s = Session(ctx);
                var form = await ctx.Request.ReadFormAsync();
                var side = ParseSide(form["side"].FirstOrDefault());
                if (form.Files.Count == 0) throw new ApiException("Не е избран файл.");
                var uploads = new List<DcUpload>();
                foreach (var f in form.Files)
                {
                    var up = await Uploads.SaveAsync(f);
                    uploads.Add(new DcUpload
                    {
                        Path = up.Path,
                        // the name the engine sees (Path.GetFileName) — the user's file name
                        FileName = Path.GetFileName(up.Path),
                        Size = f.Length,
                        Hash = Sha256(up.Path),
                    });
                }
                var outcome = s.AddFiles(side, uploads);
                return Reply.Ok(new
                {
                    state = DiaryCompareView.State(s, outcome.Status),
                    failedTitle = outcome.FailedTitle,
                    failedText = outcome.FailedText,
                    misplacedIds = outcome.MisplacedIds,
                    misplacedText = outcome.MisplacedText,
                });
            });

            // „Премести" in the question that follows an upload.
            g.MapPost("/move", (HttpContext ctx, DcIdsRequest req) =>
            {
                var s = Session(ctx);
                s.Move(req?.Ids);
                return Reply.Ok(new { state = DiaryCompareView.State(s) });
            });

            // „Премахни" / Delete
            g.MapPost("/remove", (HttpContext ctx, DcIdsRequest req) =>
            {
                var s = Session(ctx);
                int n = s.Remove(req?.Ids);
                return Reply.Ok(new { state = DiaryCompareView.State(s, n == 0 ? "Изберете файл от списъка, който да бъде премахнат." : null) });
            });

            // „Подреди"
            g.MapPost("/sort", (HttpContext ctx, DcSideRequest req) =>
            {
                var s = Session(ctx);
                s.SortFiles(s.ListOf(ParseSide(req?.Side)));
                return Reply.Ok(new { state = DiaryCompareView.State(s) });
            });

            // The period: „Общ период", „Всички месеци", the month pickers, the coverage strip.
            g.MapPost("/window", (HttpContext ctx, DcWindowRequest req) =>
            {
                var s = Session(ctx);
                string status = null;
                switch ((req?.Preset ?? "").ToLowerInvariant())
                {
                    case "common":
                        status = s.SetWindowTo(s.CommonRange());
                        break;
                    case "all":
                        status = s.SetWindowTo(s.FullRange());
                        break;
                    default:
                        if (!DiaryCompareView.TryParseMonth(req?.From, out var from) || !DiaryCompareView.TryParseMonth(req?.To, out var to))
                            throw new ApiException("Невалиден месец.");
                        if (string.Equals(req.Changed, "range", StringComparison.OrdinalIgnoreCase)) s.SetWindow(from, to, byUser: true);
                        else s.OnPickerChanged(from, to, fromChanged: !string.Equals(req.Changed, "to", StringComparison.OrdinalIgnoreCase));
                        break;
                }
                return Reply.Ok(new { state = DiaryCompareView.State(s, status) });
            });

            // „Сравни"
            g.MapPost("/compare", (HttpContext ctx, DcOptions req) =>
            {
                var s = Session(ctx);
                s.Compare(req ?? new DcOptions());
                return Reply.Ok(new { state = DiaryCompareView.State(s), result = DiaryCompareView.Result(s) });
            });

            // DetailView.ShowItem
            g.MapGet("/item/{id:int}", (HttpContext ctx, int id) =>
            {
                var detail = DiaryCompareView.Detail(Session(ctx), id);
                if (detail == null) throw new ApiException("Документът вече не е в резултатите — натиснете „Сравни“ отново.");
                return Reply.Ok(detail);
            });

            // „Всички записи" — fetched when the tab is opened (it can be large).
            g.MapGet("/records", (HttpContext ctx) => Reply.Ok(DiaryCompareView.Records(Session(ctx))));

            // ===== „Отчети в Excel" (the pipeline logs every …/export… as a produced file)

            // ExportFullAsync
            g.MapPost("/export/full", (HttpContext ctx) =>
            {
                var s = Session(ctx);
                var result = RequireResult(s);
                var napImports = s.Nap.Where(e => e.Result != null).Select(e => e.Result).ToList();
                var accImports = s.Acc.Where(e => e.Result != null).Select(e => e.Result).ToList();
                var name = $"Сравнение дневници {s.WindowFileLabel()}.xlsx";
                return Reply.Ok(Downloaded(Write(name, path => ExcelReportWriter.Write(path, result, napImports, accImports))));
            });

            // ExportCorrectionsAsync
            g.MapPost("/export/corrections", (HttpContext ctx, DcCorrectionsRequest req) =>
            {
                var s = Session(ctx);
                var result = RequireResult(s);
                var target = string.Equals(req?.Target, "nap", StringComparison.OrdinalIgnoreCase) ? CorrectionTarget.Nap : CorrectionTarget.Accounting;
                if (result.IssueCount == 0)
                    throw new ApiException("Всички документи в избрания период съвпадат – списъкът би бил празен.", "Няма какво да се коригира");
                var company = s.ClientCompanyName();
                var title = target == CorrectionTarget.Accounting ? "Корекции в счетоводството" : "За изясняване с доставчиците";
                var name = $"{title} {s.WindowFileLabel()}.xlsx";
                return Reply.Ok(Downloaded(Write(name, path => CorrectionListWriter.Write(path, result, target, company))));
            });

            // ExportShownAsync — the rows exactly as the table shows them (filter, search, order).
            g.MapPost("/export/shown", (HttpContext ctx, DcShownRequest req) =>
            {
                var s = Session(ctx);
                var result = RequireResult(s);
                var byId = result.Items.ToDictionary(i => i.Id);
                var items = (req?.Ids ?? new List<int>()).Distinct().Where(byId.ContainsKey).Select(id => byId[id]).ToList();
                if (items.Count == 0)
                    throw new ApiException("В таблицата „Резултати“ няма редове с избрания филтър и търсене.", "Няма показани редове");
                var description = string.IsNullOrWhiteSpace(req.Description) ? "" : req.Description.Trim();
                if (description.Length > 300) description = description.Substring(0, 300);
                var name = $"Избрани редове {s.WindowFileLabel()}.xlsx";
                return Reply.Ok(Downloaded(Write(name, path => ExcelReportWriter.WriteSelection(path, result, items, description))));
            });

            // „Нова проверка"
            g.MapPost("/reset", (HttpContext ctx) =>
            {
                var s = Session(ctx);
                s.NewCheck();
                return Reply.Ok(new { state = DiaryCompareView.State(s, "Готово за нова проверка – добавете файловете.") });
            });
        }

        private static DcSession Session(HttpContext ctx) => DcSession.Of(ctx.Workspace());

        private static DiarySide ParseSide(string side)
        {
            switch ((side ?? "").Trim().ToLowerInvariant())
            {
                case "nap": return DiarySide.Nap;
                case "acc": return DiarySide.Accounting;
                default: throw new ApiException("Неизвестна страна на сравнението.");
            }
        }

        private static ComparisonResult RequireResult(DcSession s)
        {
            // ShowExportMenu
            if (s.Result == null)
                throw new ApiException("Първо натиснете „Сравни“ – след това ще можете да запишете отчетите в Excel.", "Все още няма резултати");
            return s.Result;
        }

        private static object Downloaded(FilePayloadDto file) => new { file, status = "Изтеглен: " + file.FileName };

        public sealed class FilePayloadDto
        {
            public string FileName { get; set; }
            public string Mime { get; set; }
            public string Base64 { get; set; }
        }

        // SaveExcelAsync without the save dialog: the writers take a path, so they
        // write into a private temp file that is read back and deleted.
        private static FilePayloadDto Write(string fileName, Action<string> write)
        {
            var dir = Path.Combine(Path.GetTempPath(), "scheti-diarycompare");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                write(path);
                return new FilePayloadDto
                {
                    FileName = Formats.DownloadName(fileName, "Сравнение дневници.xlsx", ".xlsx"),
                    Mime = XlsxWriter.Mime,
                    Base64 = Convert.ToBase64String(File.ReadAllBytes(path)),
                };
            }
            catch (ApiException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new ApiException(ErrorText.ForSave(ex, fileName), "Отчетът не е записан");
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* the temp folder is the OS's */ }
            }
        }

        private static string Sha256(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return Convert.ToHexString(sha.ComputeHash(fs));
        }
    }
}
