using System;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using SchetiSalesConvertor.Web.Auth;

namespace SchetiSalesConvertor.Web.Infrastructure
{
    // Wraps every /api request:
    //
    //  * ONE lock for the whole engine. The desktop engine is single-threaded by
    //    construction — static spines, shared client objects, reference-keyed
    //    caches on every row — so requests run one at a time. This is a tool
    //    for an accounting office, not a public site; a conversion takes
    //    milliseconds to a few seconds and nobody notices the queue.
    //  * resolves the signed-in user (session cookie) and applies the role
    //    rules: no session → 401, except the AI Accounting modules, which a
    //    visitor without an account may use (Guests — own workspaces, limits,
    //    no data schema, no archive); /api/admin → admins only; a module the
    //    user may only browse → GETs answer, anything that changes or produces
    //    something is refused (403 „Само преглед");
    //  * points the engine at that user's data (Tenants — the user's own
    //    schema and client lists) and at the tab's workspace (X-Workspace
    //    header → SessionSet) for the duration of the request;
    //  * opens the notice list the MessageBox shim writes into;
    //  * writes the activity line the admin sees (imports, generated files,
    //    settings, refusals, a module opened in a new tab);
    //  * turns ApiException into a JSON error the browser shows as a dialog,
    //    and any other failure into a 500 with the message (never a stack
    //    trace).
    public static class ApiPipeline
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public const string WorkspaceItem = "scheti.workspace";

        public static void UseApiPipeline(this WebApplication app)
        {
            var log = app.Services.GetService(typeof(ILoggerFactory)) as ILoggerFactory;
            var logger = log?.CreateLogger("api");

            app.Use(async (ctx, next) =>
            {
                if (!ctx.Request.Path.StartsWithSegments("/api"))
                {
                    await next();
                    return;
                }

                await Gate.WaitAsync(ctx.RequestAborted);
                var watch = Stopwatch.StartNew();
                string method = ctx.Request.Method;
                string path = ctx.Request.Path.Value ?? "";
                string ip = AuthSessions.ClientIp(ctx);
                UserRecord user = null;
                string guestId = null;
                string module = null, rest = "", kind = null, failure = null;
                bool denied = false;
                try
                {
                    RequestNotices.Begin();
                    var note = ActivityNote.Begin();
                    try
                    {
                        user = AuthSessions.Resolve(ctx);
                        ctx.Items[AuthSessions.UserItem] = user;

                        string area = Segment(path, 1);
                        if (!IsPublic(path))
                        {
                            // The AI Accounting lanes are open to visitors without an account
                            // (see Guests); the tools (ModuleGroups.Tools) need one since
                            // 2026-11-17 — and the paid access since 2026-11-18, like the
                            // converters (Access.CanUse). A browser that believes it is signed in says so
                            // (ExpectSessionHeader): its ended session is a 401, not a silent
                            // switch to a visitor's empty workspace.
                            bool asGuest = user == null && ModuleGroups.OpenToVisitors(area) &&
                                           ctx.Request.Headers[ExpectSessionHeader].FirstOrDefault() != "1";
                            if (user == null && !asGuest)
                                throw new ApiException("Сесията е изтекла или не сте влезли. Влезте отново.", "Вход", 401);
                            if (area == "admin" && user.Role != Roles.Admin)
                                throw new ApiException("Тази част е само за администратори.", "Достъп", 403);
                            // the account page reads and writes the user's own data schema
                            if (area == "account") Tenants.Enter(Tenants.For(user.Id));

                            if (ModuleGroups.IsModule(area))
                            {
                                module = area;
                                rest = path.Substring(("/api/" + area).Length);
                                string wsId = ctx.Request.Headers["X-Workspace"].FirstOrDefault();
                                if (user != null)
                                {
                                    var access = Access.Evaluate(user);
                                    if (!Access.CanUse(access, module) && !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
                                    {
                                        denied = true;
                                        throw new ApiException(Access.DeniedText(access, module), "Само преглед", 403);
                                    }
                                    Tenants.Enter(Tenants.For(user.Id));
                                }
                                else
                                {
                                    // No Tenants.Enter: a visitor has no data schema, and
                                    // Db.Open() refuses without one.
                                    guestId = Guests.Ensure(ctx);
                                    bool fresh = !string.IsNullOrWhiteSpace(wsId) && !Workspaces.HasGuest(guestId, wsId, module);
                                    string refusal = Guests.Refusal(ctx, method, rest, fresh);
                                    if (refusal != null) throw new ApiException(refusal, "Ограничение", 429);
                                }

                                kind = Classify(method, rest);
                                note.WantFiles = kind == ActivityKinds.Output;
                                // „Моите конвертирания" belong to an account
                                note.WantContent = user != null && IsConversion(method, rest);

                                if (!string.IsNullOrWhiteSpace(wsId))
                                {
                                    bool created;
                                    var ws = user != null
                                        ? Workspaces.Get(user.Id, wsId, module, out created)
                                        : Workspaces.GetGuest(guestId, wsId, module, out created);
                                    ctx.Items[WorkspaceItem] = ws;
                                    SessionContext.Enter(ws.Sessions);
                                    if (created)
                                        Activity.Log(ActivityKinds.Open, user?.Id, Actor(user, guestId), module, "отворен модул",
                                                     user == null ? "без акаунт" : "", 200, 0, ip);
                                    ModuleRegistry.Enter(module);
                                }
                            }
                        }

                        await next();
                    }
                    catch (ApiException ex)
                    {
                        failure = ex.Message;
                        await WriteError(ctx, ex.Status, ex.Title, ex.Message);
                    }
                    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
                    {
                        // client went away — nothing to answer
                    }
                    catch (Exception ex)
                    {
                        failure = ex.Message;
                        logger?.LogError(ex, "Unhandled API error on {Path}", ctx.Request.Path);
                        await WriteError(ctx, 500, "Грешка", ex.Message);
                    }
                    finally
                    {
                        int ms = (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds);
                        int status = ctx.Response.StatusCode;
                        string who = Actor(user, guestId);
                        if (failure == null && status < 300 && module != null && user != null)
                            RememberForArchive(ctx, user, module, kind, method, rest, note);
                        if (denied)
                            Activity.Log(ActivityKinds.Denied, user?.Id, who, module, method + " " + rest, failure, 403, ms, ip);
                        else if (module != null && kind != null)
                            Activity.Log(kind, user?.Id, who, module, ActionLabel(kind, method, rest, ctx),
                                         failure ?? Detail(kind, rest, ctx, note), status, ms, ip);
                        else if (status >= 500)
                            Activity.Log(ActivityKinds.Error, user?.Id, who, module ?? "", method + " " + path, failure, status, ms, ip);
                    }
                }
                finally
                {
                    SessionContext.Exit();
                    Tenants.Exit();
                    Gate.Release();
                }
            });
        }

        // ===== „Моите конвертирания" =====
        //
        // The produced files themselves are kept for the user: what a
        // generate / convert / split answer carries goes into the user's
        // archive, with the module, the active client and the file the
        // workspace last imported. Exports of dictionaries and templates are
        // not conversions and are not kept.
        private const string LastImportKey = "conversions.lastImport";

        private static bool IsConversion(string method, string rest)
        {
            if (!HttpMethods.IsPost(method)) return false;
            string r = rest.ToLowerInvariant().TrimEnd('/');
            return r.EndsWith("/generate", StringComparison.Ordinal) || r.EndsWith("/convert", StringComparison.Ordinal) ||
                   r.EndsWith("/split", StringComparison.Ordinal);
        }

        private static void RememberForArchive(HttpContext ctx, UserRecord user, string module, string kind,
                                               string method, string rest, ActivityNote note)
        {
            try
            {
                var ws = ctx.Items[WorkspaceItem] as Workspace;
                if (kind == ActivityKinds.Import && ws != null && ctx.Request.HasFormContentType)
                {
                    var names = string.Join(", ", ctx.Request.Form.Files.Select(f => f.FileName));
                    if (names.Length > 0) ws.Set(LastImportKey, names);
                }
                else if (note.WantContent && note.Payloads.Count > 0)
                {
                    Account.ConversionArchive.Record(module, ActionLabel(ActivityKinds.Output, method, rest, ctx), ActiveClientName(module),
                                                     ws?.Get<string>(LastImportKey) ?? "", note.Payloads,
                                                     Account.ConversionArchive.LimitsFor(Users.Get(user.Id) ?? user));
                }
            }
            catch
            {
                // the user already has the file — a failed archive copy must not turn the answer into an error
            }
        }

        private static string ActiveClientName(string module)
        {
            switch (module)
            {
                case "sales": return AppState.ActiveClient?.Name ?? "";
                case "purchases": return global::SchetiSalesConvertor.Purchases.PurchaseAppState.ActiveClient?.Name ?? "";
                case "protocols": return global::SchetiSalesConvertor.Protocols.ProtocolAppState.ActiveClient?.Name ?? "";
                case "foreign": return global::SchetiSalesConvertor.Foreign.ForeignAppState.ActiveClient?.Name ?? "";
                default: return "";
            }
        }

        // Sent by the browser while it shows a signed-in account (lib/api.ts).
        public const string ExpectSessionHeader = "X-Expect-Session";

        // Who the activity log names: the account, or "гост 3fa9c1".
        private static string Actor(UserRecord user, string guestId)
        {
            if (user != null) return user.Username;
            return guestId != null ? Guests.DisplayName(guestId) : "";
        }

        // Reachable without a session. /api/integration authenticates with the
        // API key instead; /api/auth/me answers 401 itself; /api/site/info
        // serves the public pages (contact details, the support address). The
        // AI Accounting modules are not listed: they take visitors, but through
        // the module path above (workspace, limits, activity).
        private static bool IsPublic(string path)
        {
            string p = path.ToLowerInvariant().TrimEnd('/');
            // /api/auth/forgot and /api/auth/reset: „Забравена парола?“ and the
            // page a password link opens (AuthEndpoints) — throttled per address.
            return p == "/api/health" ||
                   p == "/api/auth/config" || p == "/api/auth/login" || p == "/api/auth/register" ||
                   p == "/api/auth/logout" || p == "/api/auth/me" || p == "/api/auth/session" || p == "/api/auth/link" ||
                   p == "/api/auth/forgot" || p == "/api/auth/reset" ||
                   p == "/api/site/info" ||
                   p.StartsWith("/api/integration/", StringComparison.Ordinal);
        }

        private static string Segment(string path, int index)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > index ? parts[index] : null;
        }

        // Which module requests make a line in the activity log. Cell edits,
        // setters, previews and the like do not — they would drown the rest.
        private static string Classify(string method, string rest)
        {
            string r = rest.ToLowerInvariant().TrimEnd('/');
            if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
                return r.Contains("/export") || r.Contains("/download") ? ActivityKinds.Output : null;
            if (r.EndsWith("/inspect", StringComparison.Ordinal)) return null;

            bool vat = r.StartsWith("/vat/", StringComparison.Ordinal);
            if (!vat && (r.EndsWith("/import", StringComparison.Ordinal) || r.EndsWith("/file", StringComparison.Ordinal)))
                return ActivityKinds.Import;
            if (r.EndsWith("/generate", StringComparison.Ordinal) || r.EndsWith("/convert", StringComparison.Ordinal) ||
                r.EndsWith("/split", StringComparison.Ordinal) || r.Contains("export"))
                return ActivityKinds.Output;
            if (HttpMethods.IsPut(method) || HttpMethods.IsDelete(method) || vat ||
                r.StartsWith("/clients", StringComparison.Ordinal) || r.StartsWith("/client/", StringComparison.Ordinal) ||
                r.StartsWith("/templates", StringComparison.Ordinal) || r.StartsWith("/checkpoints", StringComparison.Ordinal) ||
                r.EndsWith("/settings", StringComparison.Ordinal))
                return ActivityKinds.Settings;
            return null;
        }

        private static string ActionLabel(string kind, string method, string rest, HttpContext ctx)
        {
            string r = rest.ToLowerInvariant().TrimEnd('/');
            if (kind == ActivityKinds.Import)
            {
                string source = null;
                try { if (ctx.Request.HasFormContentType) source = ctx.Request.Form["source"].FirstOrDefault(); } catch { }
                if (r.Contains("/dynamic/")) source = "динамичен импорт";
                else if (r.StartsWith("/templates/", StringComparison.Ordinal)) source = "по шаблон";
                return "Импорт" + (string.IsNullOrEmpty(source) ? "" : " · " + source);
            }
            if (kind == ActivityKinds.Output)
            {
                if (r.EndsWith("/convert", StringComparison.Ordinal)) return "Конвертиране";
                if (r.EndsWith("/split", StringComparison.Ordinal)) return "Разделяне на файла";
                if (r.Contains("export") || r.Contains("download")) return "Експорт";
                return "Генериране на файл";
            }
            if (r.StartsWith("/client/settings", StringComparison.Ordinal)) return "Настройки на клиента";
            if (r.StartsWith("/client/columns", StringComparison.Ordinal)) return "Колони на клиента";
            if (r == "/clients" && HttpMethods.IsPost(method)) return "Нов клиент";
            if (r.Contains("delete") || HttpMethods.IsDelete(method)) return "Изтриване · " + rest;
            if (r.StartsWith("/templates", StringComparison.Ordinal)) return "Шаблон за импорт";
            if (r.StartsWith("/vat/", StringComparison.Ordinal)) return "ДДС № речник";
            if (r.StartsWith("/checkpoints", StringComparison.Ordinal)) return "Запазено състояние";
            return method + " " + rest;
        }

        private static string Detail(string kind, string rest, HttpContext ctx, ActivityNote note)
        {
            if (kind == ActivityKinds.Import)
            {
                try
                {
                    if (ctx.Request.HasFormContentType)
                        return string.Join(", ", ctx.Request.Form.Files.Select(f => f.FileName + " (" + Size(f.Length) + ")"));
                }
                catch
                {
                    // the endpoint consumed the body differently — no file names then
                }
                return "";
            }
            if (kind == ActivityKinds.Output) return string.Join(", ", note.Files.Distinct());
            return "";
        }

        private static string Size(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024) + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }

        private static async Task WriteError(HttpContext ctx, int status, string title, string message)
        {
            if (ctx.Response.HasStarted) return;
            ctx.Response.Clear();
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            var body = new
            {
                error = new { title, message },
                notices = RequestNotices.Drain()
            };
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(body, Json.Options));
        }

        public static Workspace Workspace(this HttpContext ctx)
        {
            var ws = ctx.Items[WorkspaceItem] as Workspace;
            if (ws == null) throw new ApiException("Липсва работна сесия (X-Workspace).");
            return ws;
        }
    }

    public static class Json
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            WriteIndented = false,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
    }

    // Every JSON answer carries the notices the request raised, so a dialog
    // the desktop would have popped mid-import reaches the user here too.
    public static class Reply
    {
        public static IResult Ok(object data = null)
        {
            ActivityNote.CollectFiles(data);
            return Results.Json(new { data, notices = RequestNotices.Drain() }, Json.Options);
        }
    }
}
