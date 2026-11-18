using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SchetiSalesConvertor.Web.Auth;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Account
{
    public sealed class DocTypesTestRequest
    {
        public List<DocTypeDto> Types { get; set; }
        public List<DocTypeCheckDto> Checks { get; set; }
        public bool? MatchCodes { get; set; }
        public bool? MatchNames { get; set; }
        public string Text { get; set; }
    }

    // /api/account/doc-types — „Номенклатура документи" of the signed-in
    // account (DocTypeNomenclature): the document types with their codes and
    // the text checks the Excel / TXT converters use to pick one. The account
    // area always points Db.Open() and Tenants.Current at the user's own data.
    public static class DocTypesEndpoints
    {
        private const string Title = "Номенклатура документи";

        public static void MapDocTypes(this RouteGroupBuilder g)
        {
            g.MapGet("/doc-types", () => Reply.Ok(View()));

            g.MapPut("/doc-types", (HttpContext ctx, DocTypesDto req) =>
            {
                string problem;
                var list = DocTypeNomenclature.Build(req, out problem);
                if (list == null) throw new ApiException(problem, Title);
                DocTypes.Replace(list);

                var user = ctx.Items[AuthSessions.UserItem] as UserRecord;
                string detail = DocTypes.IsCustom
                    ? list.Types.Count.ToString(CultureInfo.InvariantCulture) + " вида, " + list.Checks.Count.ToString(CultureInfo.InvariantCulture) + " проверки"
                    : "стандартната";
                Activity.Log(ActivityKinds.Settings, user, "", Title + " — записана", detail, 200, 0, AuthSessions.ClientIp(ctx));
                return Reply.Ok(View());
            });

            // „Проба" in the dialog: what a text resolves to under the list being
            // edited (not yet saved). A list that cannot be built answers with
            // the reason instead of an error box — the dialog shows it inline.
            g.MapPost("/doc-types/test", (DocTypesTestRequest req) =>
            {
                string problem;
                var list = DocTypeNomenclature.Build(new DocTypesDto
                {
                    Types = req?.Types,
                    Checks = req?.Checks,
                    MatchCodes = req?.MatchCodes,
                    MatchNames = req?.MatchNames,
                }, out problem);
                if (list == null) return Reply.Ok(new { problem });
                var m = list.Resolve(req?.Text);
                if (m == null) return Reply.Ok(new { found = false });
                return Reply.Ok(new { found = true, code = m.Type.SchetiCode, name = m.Type.Name, negative = m.Type.Negative, how = m.How });
            });
        }

        private static object View()
        {
            var current = DocTypes.Current.ToDto();
            var defaults = DocTypeNomenclature.Defaults.ToDto();
            return new
            {
                types = current.Types,
                checks = current.Checks,
                matchCodes = current.MatchCodes,
                matchNames = current.MatchNames,
                custom = DocTypes.IsCustom,
                core = DocTypeNomenclature.CoreCodes,
                defaults = new { types = defaults.Types, checks = defaults.Checks, matchCodes = defaults.MatchCodes, matchNames = defaults.MatchNames },
            };
        }
    }
}
