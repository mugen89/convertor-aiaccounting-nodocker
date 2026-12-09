using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchetiSalesConvertor;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web;
using SchetiSalesConvertor.Web.Account;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;
using SchetiSalesConvertor.Web.Newsfeed;
using SchetiSalesConvertor.Web.Rates;
using SchetiSalesConvertor.Web.Sales;
using SchetiSalesConvertor.Web.Site;

// docker HEALTHCHECK: the runtime image has no curl, so the app checks itself.
if (args.Length > 0 && args[0] == "--healthcheck")
{
    try
    {
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        var res = http.GetAsync("http://localhost:8080/api/health").GetAwaiter().GetResult();
        return res.IsSuccessStatusCode ? 0 : 1;
    }
    catch
    {
        return 1;
    }
}

// ===== process-wide settings the engine relies on =====

// REQUIRED for .xls (BIFF) reading, CP1251 output and the NSIS .txt importer.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

// The desktop ran on Bulgarian Windows. The importers turn Excel cells into
// text with the CURRENT culture (dates, decimal commas) and CoreParser reads
// that text back, so the web host pins the same culture for every thread.
//
// The patterns are pinned to what Windows (NLS) ships for bg-BG. Linux ICU
// writes the date as "4.05.2026 г." — a NARROW NO-BREAK SPACE before "г." —
// and CoreParser.SecureDate, which keeps everything before the first ordinary
// space, then sees "2026 г" as the year and drops every date-cell row of
// an .xls import (Microinvest's export, for one).
var bg = (CultureInfo)new CultureInfo("bg-BG").Clone();
bg.DateTimeFormat.ShortDatePattern = "d.M.yyyy 'г.'";
bg.DateTimeFormat.LongTimePattern = "H:mm:ss 'ч.'";
bg.DateTimeFormat.ShortTimePattern = "H:mm 'ч.'";
CultureInfo.DefaultThreadCurrentCulture = bg;
CultureInfo.DefaultThreadCurrentUICulture = bg;
CultureInfo.CurrentCulture = bg;
CultureInfo.CurrentUICulture = bg;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = Uploads.MaxBytes * 8;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = Uploads.MaxBytes * 8);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
});

var app = builder.Build();
var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("startup");

// ===== database =====

Db.ConnectionString = Environment.GetEnvironmentVariable("SCHETI_DB")
                      ?? builder.Configuration.GetConnectionString("Scheti");
if (string.IsNullOrWhiteSpace(Db.ConnectionString))
    throw new InvalidOperationException("SCHETI_DB (PostgreSQL connection string) is not set.");

// Accounts live in the "core" schema; every user's module data in an own
// schema (t_<id>), created on first use — see Web/Infrastructure/Tenants.cs.
// Db.Open() resolves the schema of the user the current request belongs to.
Db.SchemaProvider = () => Tenants.CurrentOrNull?.Schema;

// Retried for a while — in docker the app may start before the database
// accepts connections.
for (int attempt = 1; ; attempt++)
{
    try
    {
        CoreDb.Initialize();
        EnsureFirstAdmin(log);
        log.LogInformation("Database ready — {Count} account(s).", Users.Count());
        break;
    }
    catch (Exception ex) when (attempt < 30)
    {
        log.LogWarning("Database not ready ({Message}); retrying…", ex.Message);
        Thread.Sleep(2000);
    }
}

// ===== housekeeping =====

_ = Task.Run(async () =>
{
    while (true)
    {
        await Task.Delay(TimeSpan.FromMinutes(30));
        try { Workspaces.Sweep(); Uploads.Sweep(); Guests.Sweep(); RateLimits.Sweep(); } catch { }
    }
});

// the expiry reminder by e-mail — only with a mail server (Infrastructure/Mailer.cs);
// a minute after start, then every 30 minutes (once per account and end date)
_ = Task.Run(async () =>
{
    await Task.Delay(TimeSpan.FromMinutes(1));
    while (true)
    {
        try
        {
            int sent = Reminders.SendDue();
            if (sent > 0) log.LogInformation("Expiry reminders queued: {Count}.", sent);
        }
        catch (Exception ex)
        {
            log.LogWarning("Expiry reminders: {Message}", ex.Message);
        }
        await Task.Delay(TimeSpan.FromMinutes(30));
    }
});
// the exchange rates (Web/Rates): a minute after start, then every 30 minutes —
// the daily update once its hour (05:00 by default) has come and it has not run
// today; the admin's „Пълно изтегляне" any time
RatesService.Start(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("rates"));

if (Mailer.Configured) log.LogInformation("E-mail: {Host}:{Port} as {From}.", Mailer.Host, Mailer.Port, Mailer.From);
else log.LogInformation("E-mail is not configured (SCHETI_SMTP_HOST / SCHETI_SMTP_FROM) — password links and reminders go through the admin.");

// ===== pipeline =====

// SCHETI_BASE_PATH: serve the app under a sub-path (e.g. /app/convertor) instead of the site root.
// The proxy forwards the full path; the app strips the prefix here and writes it into index.html's <base href>.
string basePath = (Environment.GetEnvironmentVariable("SCHETI_BASE_PATH") ?? "").Trim().TrimEnd('/');
if (basePath.Length > 0 && !basePath.StartsWith("/")) basePath = "/" + basePath;
if (basePath.Length > 0)
{
    app.UsePathBase(basePath);
    log.LogInformation("Served under the sub-path {BasePath}.", basePath);
}

// Behind a reverse proxy or Cloudflare (SCHETI_PROXY, docs/HANDOFF.md §4):
//   unset / 0     — no proxy: the client is the connection's address; any
//                   X-Forwarded-* header is ignored (a client could fake it);
//   1 / proxy     — Caddy, nginx, a load balancer, a Cloudflare Tunnel: the
//                   client address and https from X-Forwarded-For / -Proto
//                   (the value the last proxy added), so the session cookie
//                   is Secure and the throttles count real addresses;
//   cloudflare    — the same, and Cloudflare's CF-Connecting-IP names the client.
// The app must then be reachable ONLY through that proxy (bind it to
// 127.0.0.1 or an internal network) — whoever reaches it directly could set
// these headers.
string proxyMode = (Environment.GetEnvironmentVariable("SCHETI_PROXY") ?? "").Trim().ToLowerInvariant();
if (proxyMode == "1" || proxyMode == "true" || proxyMode == "proxy" || proxyMode == "cloudflare")
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1,
    };
    forwarded.KnownNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
    if (proxyMode == "cloudflare")
    {
        app.Use((ctx, next) =>
        {
            System.Net.IPAddress cf;
            if (System.Net.IPAddress.TryParse(ctx.Request.Headers["CF-Connecting-IP"].FirstOrDefault(), out cf))
                ctx.Connection.RemoteIpAddress = cf;
            return next();
        });
    }
    log.LogInformation("Behind a proxy (SCHETI_PROXY={Mode}): the client's address and https come from the forwarded headers.", proxyMode);
}

// index.html always goes through the SPA fallback below (it gets the <base href>), never as a static file.
app.Use((ctx, next) =>
{
    if (ctx.Request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase)) ctx.Request.Path = "/";
    return next();
});
// Explicit, after UsePathBase above: otherwise WebApplication adds routing at the very start and
// matches the endpoint on the full path (/app/convertor/api/... -> the SPA fallback, 404).
app.UseRouting();
app.UseStaticFiles();
app.UseApiPipeline();

app.MapGet("/api/health", () => Results.Json(new { ok = true }));
app.MapAuth();
app.MapAdmin();
app.MapDesktopKeys();
app.MapNews();
app.MapNewsAdmin();
app.MapIntegration();
app.MapAccount();
app.MapSite();
app.MapSiteAdmin();
app.MapRates();
app.MapRatesAdmin();
app.MapSales();
ModuleRegistry.MapAll(app);

// SPA: any non-API route serves the client app.
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.StatusCode = 404;
        return;
    }
    var index = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"), "index.html");
    if (!File.Exists(index))
    {
        ctx.Response.StatusCode = 404;
        await ctx.Response.WriteAsync("Client build not found.");
        return;
    }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    string html = await File.ReadAllTextAsync(index);
    await ctx.Response.WriteAsync(html.Replace("<base href=\"/\" />", "<base href=\"" + ctx.Request.PathBase + "/\" />"));
});

app.Run();
return 0;

// The first administrator, on an empty account table, from SCHETI_ADMIN_USER /
// SCHETI_ADMIN_PASSWORD / SCHETI_ADMIN_EMAIL (.env). Later changes to those
// variables do nothing — the admin changes the password in the app.
static void EnsureFirstAdmin(ILogger log)
{
    if (Users.Count() > 0) return;
    string name = Environment.GetEnvironmentVariable("SCHETI_ADMIN_USER");
    string password = Environment.GetEnvironmentVariable("SCHETI_ADMIN_PASSWORD");
    if (string.IsNullOrWhiteSpace(name)) name = "admin";
    if (string.IsNullOrWhiteSpace(password))
    {
        log.LogWarning("No accounts yet and SCHETI_ADMIN_PASSWORD is not set — no administrator was created.");
        return;
    }
    Users.Create(new UserRecord
    {
        Username = name.Trim(),
        Email = (Environment.GetEnvironmentVariable("SCHETI_ADMIN_EMAIL") ?? "").Trim(),
        PasswordHash = Secrets.HashPassword(password),
        Role = Roles.Admin,
        Source = "bootstrap",
    });
    log.LogInformation("Created the first administrator \"{Name}\".", name.Trim());
}
