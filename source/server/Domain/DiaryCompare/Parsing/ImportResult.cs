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
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

public enum MessageLevel
{
    Info,
    Warning,
    Error,
}

public sealed record ImportMessage(MessageLevel Level, int? Row, string Text);

/// <summary>A "Суми дневник" totals row compared with the sum of the rows actually read.</summary>
public sealed class TotalsCheck
{
    public required string Block { get; init; }
    public int Row { get; init; }
    public required decimal[] Expected { get; init; }
    public required decimal[] Parsed { get; init; }
    public int RecordCount { get; init; }
    public bool IsOk => Expected.SequenceEqual(Parsed);
}

/// <summary>Outcome of reading one file.</summary>
public sealed class ImportResult
{
    public required string FilePath { get; init; }
    public string FileName => Path.GetFileName(FilePath);
    public DiarySide Side { get; init; }
    public string FormatName { get; set; } = "";
    public string? EncodingName { get; set; }
    public string? CompanyName { get; set; }

    /// <summary>
    /// Web edition (2026-11-30): the company's ЕИК / ИН по ЗДДС, as the file states it – NAP's report („Булстат:“),
    /// ПОКУПКИ.TXT (which has no company name) and Microinvest's workbook. <see cref="ImportDiagnostics.CheckOverlaps"/>
    /// compares them.
    /// </summary>
    public string? CompanyId { get; set; }

    public string? Title { get; set; }
    public bool Failed { get; private set; }
    public List<DiaryRecord> Records { get; } = [];
    public List<ImportMessage> Messages { get; } = [];
    public List<TotalsCheck> TotalsChecks { get; } = [];

    public YearMonth? MinPeriod => Periods is { Count: > 0 } p ? p[0] : null;
    public YearMonth? MaxPeriod => Periods is { Count: > 0 } p ? p[^1] : null;

    public IReadOnlyList<YearMonth> Periods =>
        Records.Select(r => r.EffectivePeriod).OfType<YearMonth>().Distinct().OrderBy(p => p).ToList();

    public string PeriodLabel
    {
        get
        {
            var periods = Periods;
            if (periods.Count == 0) return "—";
            return periods.Count == 1 ? periods[0].ToString() : $"{periods[0]} – {periods[^1]}";
        }
    }

    public int WarningCount => Messages.Count(m => m.Level == MessageLevel.Warning);
    public int ErrorCount => Messages.Count(m => m.Level == MessageLevel.Error);

    public void Info(int? row, string text) => Messages.Add(new ImportMessage(MessageLevel.Info, row, text));
    public void Warn(int? row, string text) => Messages.Add(new ImportMessage(MessageLevel.Warning, row, text));
    public void Error(int? row, string text) => Messages.Add(new ImportMessage(MessageLevel.Error, row, text));

    public void Fail(string text)
    {
        Failed = true;
        Error(null, text);
    }

    /// <summary>The side the detected format normally belongs to (НАП export vs. accounting export).</summary>
    public DiarySide? TypicalSide { get; set; }

    /// <summary>How column 8а was understood for this file.</summary>
    public Col8aKind Col8aKind { get; set; }

    /// <summary>Technical error text for support – not shown in the main messages.</summary>
    public string? TechnicalDetails { get; set; }

    /// <summary>The main reason the file could not be read (Bulgarian, for the user).</summary>
    public string FailureReason => Messages.FirstOrDefault(m => m.Level == MessageLevel.Error)?.Text ?? "";

    public static ImportResult Failure(string path, DiarySide side, string text, string? technical = null)
    {
        var r = new ImportResult { FilePath = path, Side = side, FormatName = "—", TechnicalDetails = technical };
        r.Fail(text);
        return r;
    }
}
