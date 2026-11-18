using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Site
{
    // ===== The public site =====
    //
    //   GET  /api/site/info       contact details for the footer and „Контакти“,
    //                             the support address — no session needed
    //
    //   /api/admin/site           the contact details (admin)
    //
    // Visitors and accounts write to the support address by e-mail. The site's
    // own forms („Контакти“, „Докладвай проблем“) and the admin's inbox were
    // removed on 2026-11-16; the core.feedback table stays (CoreDb) but nothing
    // writes to it any more.

    public sealed class SiteContactDto
    {
        public string Company { get; set; }
        public string Eik { get; set; }
        public string Address { get; set; }
        public string Email { get; set; }
        public string Phone { get; set; }
        public string Hours { get; set; }
    }

    // The contact details, one core.settings row each. Empty = not shown.
    public static class SiteInfo
    {
        // Where every question, access request and problem report goes (also
        // in the client: lib/site.ts SUPPORT_EMAIL).
        public const string SupportEmail = "support@bulmaroffice.com";

        private const string Prefix = "site_";

        private static readonly (string field, int max)[] Spec =
        {
            ("company", 120), ("eik", 20), ("address", 200), ("email", 120), ("phone", 60), ("hours", 120),
        };

        // Plain addresses only: the pages build mailto: links from it, where
        // "?", "&" or "=" would smuggle in extra recipients.
        private static readonly Regex Email = new Regex(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}$", RegexOptions.CultureInvariant);

        public static bool LooksLikeEmail(string s) => s != null && s.Length <= 200 && Email.IsMatch(s);

        public static SiteContactDto Read()
        {
            return new SiteContactDto
            {
                Company = CoreSettings.Get(Prefix + "company", ""),
                Eik = CoreSettings.Get(Prefix + "eik", ""),
                Address = CoreSettings.Get(Prefix + "address", ""),
                Email = CoreSettings.Get(Prefix + "email", ""),
                Phone = CoreSettings.Get(Prefix + "phone", ""),
                Hours = CoreSettings.Get(Prefix + "hours", ""),
            };
        }

        public static void Write(SiteContactDto d)
        {
            if (d == null) throw new ApiException("Липсват данните.", "Сайт и контакти");
            var values = new Dictionary<string, string>
            {
                { "company", d.Company }, { "eik", d.Eik }, { "address", d.Address },
                { "email", d.Email }, { "phone", d.Phone }, { "hours", d.Hours },
            };
            foreach (var (field, max) in Spec)
            {
                string v = (values[field] ?? "").Trim();
                if (v.Length > max) throw new ApiException("Полето е твърде дълго (най-много " + max + " знака).", "Сайт и контакти");
                values[field] = v;
            }
            if (values["email"].Length > 0 && !LooksLikeEmail(values["email"]))
                throw new ApiException("Имейлът за контакт не е валиден.", "Сайт и контакти");
            foreach (var kv in values)
                CoreSettings.Set(Prefix + kv.Key, kv.Value.Length == 0 ? null : kv.Value);
        }
    }

    public static class SiteEndpoints
    {
        public static void MapSite(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/site");

            g.MapGet("/info", () => Reply.Ok(new
            {
                contact = SiteInfo.Read(),
                supportEmail = SiteInfo.SupportEmail,
                registrationEnabled = CoreSettings.RegistrationEnabled,
                // the admin's „Разни“ → Цена („50 € на година“); "" = not shown
                price = CoreSettings.PriceText,
            }));
        }

        // /api/admin/… — the middleware lets only administrators through.
        public static void MapSiteAdmin(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/api/admin");

            g.MapGet("/site", () => Reply.Ok(SiteInfo.Read()));

            g.MapPut("/site", (HttpContext ctx, SiteContactDto req) =>
            {
                SiteInfo.Write(req);
                Audit(ctx, "данни за контакт", string.Join(" · ", new[] { req.Company, req.Email, req.Phone }.Where(x => !string.IsNullOrWhiteSpace(x))));
                return Reply.Ok(SiteInfo.Read());
            });
        }

        private static void Audit(HttpContext ctx, string action, string detail)
        {
            Activity.Log(ActivityKinds.Admin, ctx.CurrentUser(), "", action, detail, 200, 0, AuthSessions.ClientIp(ctx));
        }
    }
}
