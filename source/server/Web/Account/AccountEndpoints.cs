using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Account
{
    public sealed class ConversionIdsRequest
    {
        public List<long> Ids { get; set; }
    }

    public sealed class ConversionKeepRequest
    {
        public List<long> Ids { get; set; }
        public bool Kept { get; set; }
    }

    public sealed class ConversionNoteRequest
    {
        public string Note { get; set; }
    }

    public sealed class ConversionCleanRequest
    {
        public int Days { get; set; }
    }

    // /api/account — the signed-in user's own page: what is stored in the
    // account, the import of a desktop database, and „Моите конвертирания".
    // The middleware points Db.Open() at the user's schema for every
    // /api/account request.
    public static class AccountEndpoints
    {
        // The uploaded desktop database waiting for "Импортирай", per user.
        private static readonly ConcurrentDictionary<long, string> Pending = new ConcurrentDictionary<long, string>();

        public static void MapAccount(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/account");

            g.MapGet("/summary", (HttpContext ctx) => Reply.Ok(Summary()));

            // „Номенклатура документи" (Web/Account/DocTypesEndpoints.cs)
            g.MapDocTypes();

            // ===== „Моите конвертирания" =====

            g.MapGet("/conversions", (HttpContext ctx) => Reply.Ok(Conversions(ctx)));

            g.MapGet("/conversions/{id:long}/download", (long id) =>
            {
                var f = ConversionArchive.Get(id);
                if (f == null) throw new ApiException("Файлът вече не е в архива.", "Моите конвертирания", 404);
                return Reply.Ok(new { fileName = f.FileName, mime = f.Mime, base64 = Convert.ToBase64String(f.Content) });
            });

            g.MapPost("/conversions/zip", (ConversionIdsRequest req) =>
            {
                var ids = req?.Ids ?? new List<long>();
                if (ids.Count == 0) throw new ApiException("Изберете файлове.", "Моите конвертирания");
                byte[] zip = ConversionArchive.Zip(ids);
                return Reply.Ok(new
                {
                    fileName = "Конвертирания_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) + ".zip",
                    mime = "application/zip",
                    base64 = Convert.ToBase64String(zip),
                });
            });

            g.MapPost("/conversions/keep", (HttpContext ctx, ConversionKeepRequest req) =>
            {
                ConversionArchive.SetKept(req?.Ids ?? new List<long>(), req != null && req.Kept);
                return Reply.Ok(Conversions(ctx));
            });

            g.MapPut("/conversions/{id:long}/note", (HttpContext ctx, long id, ConversionNoteRequest req) =>
            {
                string note = (req?.Note ?? "").Trim();
                if (note.Length > 300) throw new ApiException("Бележката е до 300 знака.", "Моите конвертирания");
                ConversionArchive.SetNote(id, note);
                return Reply.Ok(Conversions(ctx));
            });

            g.MapPost("/conversions/delete", (HttpContext ctx, ConversionIdsRequest req) =>
            {
                int n = ConversionArchive.Delete(req?.Ids ?? new List<long>());
                Activity.Log(ActivityKinds.Settings, ctx.CurrentUser(), "", "изтрити конвертирания", n + " файла", 200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(Conversions(ctx));
            });

            g.MapPost("/conversions/delete-not-kept", (HttpContext ctx) =>
            {
                int n = ConversionArchive.DeleteNotKept();
                Activity.Log(ActivityKinds.Settings, ctx.CurrentUser(), "", "изтрити незапазените конвертирания", n + " файла", 200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(Conversions(ctx));
            });

            g.MapPut("/conversions/settings", (HttpContext ctx, ConversionCleanRequest req) =>
            {
                int d = req?.Days ?? 0;
                if (d < 0 || d > 3650) throw new ApiException("Изберете валиден срок.", "Моите конвертирания");
                ConversionArchive.AutoCleanDays = d;
                return Reply.Ok(Conversions(ctx));
            });

            g.MapPost("/desktop-db/inspect", async (HttpContext ctx) =>
            {
                var user = ctx.CurrentUser();
                var form = await ctx.Request.ReadFormAsync();
                var file = form.Files.FirstOrDefault();
                if (file == null) throw new ApiException("Изберете файла на базата (scheti.db).", "Desktop база");
                var saved = await Uploads.SaveAsync(file);
                if (!DesktopImport.LooksLikeSqlite(saved.Path))
                    throw new ApiException("„" + file.FileName + "“ не е база данни на desktop програмата (SQLite). " +
                                           "Файлът се казва scheti.db и стои до програмата (или в папката с архивите ѝ).", "Desktop база");
                var tables = DesktopImport.Inspect(saved.Path);
                if (!tables.Any(t => t.Imported && t.Rows > 0))
                    throw new ApiException("Във файла няма данни, които уеб версията може да пренесе.", "Desktop база");
                Pending[user.Id] = saved.Token;
                return Reply.Ok(new
                {
                    fileName = file.FileName,
                    size = file.Length,
                    tables = tables.Select(Dto).ToList(),
                    clients = Count(tables, "Clients"),
                    purchaseClients = Count(tables, "PurchaseClients"),
                    protocolClients = Count(tables, "ProtocolClients"),
                    foreignClients = Count(tables, "ForeignClients"),
                });
            });

            g.MapPost("/desktop-db/import", (HttpContext ctx) =>
            {
                var user = ctx.CurrentUser();
                string token;
                if (!Pending.TryGetValue(user.Id, out token))
                    throw new ApiException("Първо изберете файла на базата.", "Desktop база");
                var file = Uploads.Find(token);
                if (file == null)
                {
                    Pending.TryRemove(user.Id, out _);
                    throw new ApiException("Каченият файл вече не е наличен — изберете го отново.", "Desktop база");
                }

                var result = DesktopImport.Import(file.Path);
                Pending.TryRemove(user.Id, out _);
                Activity.Log(ActivityKinds.Settings, user, "", "импорт от desktop база",
                             file.FileName + " · клиенти: приходи " + result.Clients + ", разходи " + result.PurchaseClients +
                             ", протоколи " + result.ProtocolClients + ", чуждестранни " + result.ForeignClients + " · " + result.Rows + " реда",
                             200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(new
                {
                    rows = result.Rows,
                    clients = result.Clients,
                    purchaseClients = result.PurchaseClients,
                    protocolClients = result.ProtocolClients,
                    foreignClients = result.ForeignClients,
                    tables = result.Tables.Select(Dto).ToList(),
                    warnings = result.Warnings,
                    summary = Summary(),
                });
            });
        }

        private static object Conversions(HttpContext ctx)
        {
            var list = ConversionArchive.List();
            var user = ctx.CurrentUser();
            var limits = ConversionArchive.LimitsFor(user == null ? null : Users.Get(user.Id) ?? user);
            // the limit's status line must never keep the files page from opening
            ConversionArchive.LimitState state;
            try { state = ConversionArchive.ReadLimitState(); }
            catch { state = new ConversionArchive.LimitState(); }
            string Utc(DateTime? d) => d?.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            return new
            {
                autoCleanDays = ConversionArchive.AutoCleanDays,
                totals = new
                {
                    count = list.Count,
                    kept = list.Count(e => e.Kept),
                    bytes = list.Sum(e => (long)e.SizeBytes),
                },
                // the admin's limits for this account (0 = none) and what they did
                limits = new { maxCount = limits.MaxCount, maxMb = limits.MaxMb, source = limits.Source },
                limitRemoved = state.RemovedCount > 0 ? new { count = state.RemovedCount, lastAt = Utc(state.RemovedLastAt) } : null,
                notStored = state.NotStoredAt.HasValue ? new { at = Utc(state.NotStoredAt), fileName = state.NotStoredFile } : null,
                items = list.Select(e => new
                {
                    id = e.Id,
                    createdAt = e.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    module = e.Module,
                    moduleLabel = ModuleGroups.Label(e.Module),
                    action = e.Action,
                    clientName = e.ClientName,
                    sourceFiles = e.SourceFiles,
                    fileName = e.FileName,
                    size = e.SizeBytes,
                    kept = e.Kept,
                    note = e.Note,
                }).ToList(),
            };
        }

        private static long Count(System.Collections.Generic.List<DesktopImport.TableInfo> tables, string name)
        {
            return tables.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Rows ?? 0;
        }

        private static object Dto(DesktopImport.TableInfo t)
        {
            return new { name = t.Name, rows = t.Rows, module = t.Module, imported = t.Imported, note = t.Note ?? "" };
        }

        // How many clients the account holds per module (0 for a module whose
        // tables were never created).
        private static object Summary()
        {
            using (var conn = Db.Open())
            {
                long Clients(string table)
                {
                    if (!Db.TableExists(conn, null, table)) return 0;
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT COUNT(*) FROM " + table + ";";
                        return Convert.ToInt64(cmd.ExecuteScalar());
                    }
                }
                return new
                {
                    sales = Clients("Clients"),
                    purchases = Clients("PurchaseClients"),
                    protocols = Clients("ProtocolClients"),
                    foreign = Clients("ForeignClients"),
                    templates = Clients("ImportTemplates") + Clients("PurchaseImportTemplates") + Clients("ProtocolImportTemplates") + Clients("ForeignImportTemplates"),
                    vat = Clients("VatSubstitutions") + Clients("PurchaseVatSubstitutions") + Clients("ProtocolVatSubstitutions") + Clients("ForeignVatSubstitutions"),
                };
            }
        }
    }
}
