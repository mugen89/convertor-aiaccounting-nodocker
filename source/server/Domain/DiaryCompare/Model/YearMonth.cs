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

namespace DiaryCompare.Core.Model;

/// <summary>A VAT diary (tax) period – one calendar month.</summary>
public readonly struct YearMonth : IEquatable<YearMonth>, IComparable<YearMonth>, IComparable
{
    private readonly int _index; // year * 12 + (month - 1)

    public YearMonth(int year, int month)
    {
        if (year is < 1900 or > 2200) throw new ArgumentOutOfRangeException(nameof(year), year, "Невалидна година.");
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month), month, "Невалиден месец.");
        _index = year * 12 + (month - 1);
    }

    private YearMonth(int index, bool _) => _index = index;

    public int Year => _index / 12;
    public int Month => _index % 12 + 1;
    public int Index => _index;
    public DateOnly FirstDay => new(Year, Month, 1);
    public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);

    public static YearMonth FromIndex(int index) => new(index, true);
    public static YearMonth From(DateOnly date) => new(date.Year, date.Month);
    public static YearMonth From(DateTime date) => new(date.Year, date.Month);

    public static bool TryCreate(int year, int month, out YearMonth value)
    {
        if (year is >= 1900 and <= 2200 && month is >= 1 and <= 12)
        {
            value = new YearMonth(year, month);
            return true;
        }
        value = default;
        return false;
    }

    public YearMonth AddMonths(int months) => FromIndex(_index + months);

    /// <summary>Number of months from <paramref name="from"/> to <paramref name="to"/> (positive when to is later).</summary>
    public static int MonthsBetween(YearMonth from, YearMonth to) => to._index - from._index;

    public static YearMonth Min(YearMonth a, YearMonth b) => a._index <= b._index ? a : b;
    public static YearMonth Max(YearMonth a, YearMonth b) => a._index >= b._index ? a : b;

    public bool Equals(YearMonth other) => _index == other._index;
    public override bool Equals(object? obj) => obj is YearMonth other && Equals(other);
    public override int GetHashCode() => _index;
    public int CompareTo(YearMonth other) => _index.CompareTo(other._index);
    public int CompareTo(object? obj) => obj is YearMonth other ? CompareTo(other) : 1;

    public static bool operator ==(YearMonth a, YearMonth b) => a._index == b._index;
    public static bool operator !=(YearMonth a, YearMonth b) => a._index != b._index;
    public static bool operator <(YearMonth a, YearMonth b) => a._index < b._index;
    public static bool operator >(YearMonth a, YearMonth b) => a._index > b._index;
    public static bool operator <=(YearMonth a, YearMonth b) => a._index <= b._index;
    public static bool operator >=(YearMonth a, YearMonth b) => a._index >= b._index;

    /// <summary>"05.2025"</summary>
    public override string ToString() =>
        Month.ToString("00", CultureInfo.InvariantCulture) + "." + Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>"05.25"</summary>
    public string ToShortString() =>
        Month.ToString("00", CultureInfo.InvariantCulture) + "." + (Year % 100).ToString("00", CultureInfo.InvariantCulture);

    public static string FormatRange(YearMonth? from, YearMonth? to)
    {
        if (from is null && to is null) return "—";
        if (from is null) return "до " + to;
        if (to is null) return "от " + from;
        return from == to ? from.Value.ToString() : $"{from} – {to}";
    }

    public static string FormatList(IEnumerable<YearMonth> periods)
    {
        var list = periods.Distinct().OrderBy(p => p).ToList();
        return list.Count == 0 ? "—" : string.Join(", ", list);
    }
}
