// Web edition: began as a copy of the standalone app "Sravnenie na dnevnici"
// (DiaryCompare.Core). Since 2026-11-17 it is developed here only: the NAP side is NAP's
// „Справка за обявени продажби…“ report (docs/DIARY_COMPARE.md); the standalone app and
// tools/DiaryCompareVerify no longer apply. Scheti.Web.csproj has no implicit usings and
// no nullable context, hence this header.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
// ---- end of web-edition header ----
using System.Globalization;
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core;

/// <summary>Display formatting (Bulgarian conventions).</summary>
public static class Fmt
{
    public static readonly CultureInfo Bg = CultureInfo.GetCultureInfo("bg-BG");

    public static string Money(decimal value) => value.ToString("N2", Bg);

    public static string Money(decimal? value) => value is null ? "" : Money(value.Value);

    public static string Signed(decimal value) => (value > 0 ? "+" : "") + Money(value);

    public static string Count(int value) => value.ToString("N0", Bg);

    public static string Date(DateOnly? date) => date?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "";

    public static string Side(DiarySide side) => side == DiarySide.Nap ? "НАП" : "Счетоводство";

    public static string SideShort(DiarySide side) => side == DiarySide.Nap ? "НАП" : "Счет.";
}
