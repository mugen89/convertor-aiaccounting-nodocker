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

/// <summary>
/// "Счетоводство+" purchase diary export (XLS/XLSX, also works on a delimited text with the same layout):
/// <code>
/// ФИРМА ЕООД
/// ДНЕВНИК ПОКУПКИ
/// 5`2025г.
/// 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 8a | 9 | 10 | 11 | 12 | 13 | 14 | 15      ← column numbers
/// №  клон  вид  номер  дата  ИН  контрагент  вид стока  8а  amounts 9 … 15
/// 0 | 0 | Суми дневник | … totals                                          ← control totals
/// </code>
/// Columns are located through the column-number row. Several period blocks (or sheets) in one file are supported.
/// </summary>
public sealed class SchetiSheetParser : IDiaryParser
{
    // internal since 2026-12-16: MicroinvestDiaryParser reads the same official columns (1 … 15) with these methods
    internal enum F { LineNo, Branch, DocType, DocNo, Date, CpId, CpName, Description, C8a, C9, C10, C11, C12, C13, C14, C15 }

    // Column-number captions in the order of F.
    private static readonly string[] ColumnCaptions =
        ["1", "2", "3", "4", "5", "6", "7", "8", "8а", "9", "10", "11", "12", "13", "14", "15"];

    public string Name => "Счетоводство+ – дневник за покупките (XLS/XLSX)";

    public DiarySide? TypicalSide => DiarySide.Accounting;

    public int Detect(SourceDocument document)
    {
        int best = 0;
        foreach (var sheet in document.Sheets) best = Math.Max(best, DetectSheet(sheet, out _));
        return best;
    }

    public ImportResult Parse(SourceDocument document, DiarySide side)
    {
        var res = new ImportResult { FilePath = document.Path, Side = side, FormatName = Name, EncodingName = document.EncodingName };
        bool multiSheet = document.Sheets.Count(s => s.RowCount > 0) > 1;
        bool parsedAny = false;
        var salesSheets = new List<string>();

        foreach (var sheet in document.Sheets)
        {
            int score = DetectSheet(sheet, out bool isSales);
            if (score < 40)
            {
                if (isSales) salesSheets.Add(sheet.Name);
                continue;
            }
            ParseSheet(sheet, res, side, multiSheet);
            parsedAny = true;
        }

        // A sales sheet next to purchase sheets is skipped; a workbook with sales diaries only is rejected.
        if (parsedAny)
        {
            foreach (var name in salesSheets)
                res.Warn(null, $"Лист „{name}“ е дневник за продажбите и е пропуснат – сравняват се само дневниците за покупките.");
        }
        else if (salesSheets.Count > 0)
            res.Fail($"Лист „{salesSheets[0]}“ е дневник за продажбите – поддържат се само дневници за покупките.");
        else if (!res.Failed)
            res.Fail("Не е открит лист с дневник за покупките.");
        ImportDiagnostics.CheckNumbering(res); // once per file, over all sheets
        return res;
    }

    private static int DetectSheet(SheetGrid sheet, out bool isSales)
    {
        isSales = false;
        int score = 0;
        bool title = false, numbers = false, period = false;
        int limit = Math.Min(sheet.RowCount, 30);
        for (int r = 0; r < limit; r++)
        {
            var text = sheet.RowText(r).ToLowerInvariant();
            if (!title && (text.Contains("дневник покупки") || text.Contains("дневник за покупките")))
            {
                title = true;
                score += 40;
            }
            if (text.Contains("дневник продажби") || text.Contains("дневник за продажбите")) isSales = true;
            if (!numbers && TryMapColumnNumbers(sheet, r, out _))
            {
                numbers = true;
                score += 50;
            }
            if (!period && IsPeriodRow(sheet, r, out _, out _))
            {
                period = true;
                score += 9;
            }
        }
        if (isSales && !title) return 30; // claim the file so the user gets a clear message
        return score;
    }

    private static void ParseSheet(SheetGrid sh, ImportResult res, DiarySide side, bool multiSheet)
    {
        var map = DefaultMap();
        bool columnRowSeen = false;
        YearMonth? period = null;
        bool periodIsRange = false;
        bool warnedNoPeriod = false;
        var block = new List<DiaryRecord>();
        string BlockName() => (multiSheet ? $"{sh.Name}, " : "") + (period?.ToString() ?? "без период");

        for (int r = 0; r < sh.RowCount; r++)
        {
            int rowNo = r + 1;
            if (sh.IsRowEmpty(r)) continue;

            if (TryMapColumnNumbers(sh, r, out var m))
            {
                map = m;
                columnRowSeen = true;
                continue;
            }

            if (IsPeriodRow(sh, r, out var from, out var to))
            {
                block = [];
                if (from == to)
                {
                    period = from;
                    periodIsRange = false;
                }
                else
                {
                    period = null;
                    periodIsRange = true;
                    res.Warn(rowNo, $"Файлът обхваща период {from} – {to} без разбивка по месеци. " +
                                    "За период на редовете се използва датата на документа.");
                }
                continue;
            }

            var rowText = sh.RowText(r);
            var lower = rowText.ToLowerInvariant();
            if (lower.Contains("дневник покупки") || lower.Contains("дневник за покупките"))
            {
                res.Title ??= rowText.Trim();
                continue;
            }

            if (IsTotalsRow(sh, r, map))
            {
                CheckTotals(sh, r, map, block, res, BlockName());
                block = [];
                continue;
            }

            if (!columnRowSeen && res.CompanyName is null && sh.NonEmptyCount(r) == 1)
            {
                res.CompanyName = rowText.Trim();
                continue;
            }

            if (!TryParseRow(sh, r, map, side, res, period, periodIsRange, out var record, out var rowError))
            {
                // Only complain about rows that look like data; single captions are just headings.
                if (sh.NonEmptyCount(r) >= 4) res.Warn(rowNo, rowError);
                continue;
            }

            if (period is null && !periodIsRange && !warnedNoPeriod)
            {
                res.Warn(rowNo, "Не е открит ред с период (напр. „5`2025г.“) – за период се използва датата на документа.");
                warnedNoPeriod = true;
            }

            res.Records.Add(record);
            block.Add(record);
        }

    }

    /// <param name="docTypeText">How the format writes the document type, when not in full („Ф-ра“ → „01 - Фактура“).</param>
    internal static bool TryParseRow(SheetGrid sh, int r, Dictionary<F, int> map, DiarySide side, ImportResult res,
        YearMonth? period, bool periodIsRange, out DiaryRecord record, out string error, Func<string, string>? docTypeText = null)
    {
        record = null!;
        object? V(F f) => map.TryGetValue(f, out var c) ? sh.Get(r, c) : null;
        string T(F f) => map.TryGetValue(f, out var c) ? sh.Text(r, c) : "";
        int rowNo = r + 1;

        if (!ValueParsers.TryInt(V(F.LineNo), out var lineNo) || lineNo <= 0)
        {
            error = "Редът няма пореден номер – пропуснат.";
            return false;
        }

        var docType = T(F.DocType);
        var docNo = T(F.DocNo);
        if (docType.Length == 0 && docNo.Length == 0)
        {
            error = "Редът няма вид и номер на документ – пропуснат.";
            return false;
        }

        var amounts = new decimal[AmountCols.Count];
        var bad = new List<string>();
        foreach (var col in AmountCols.All)
        {
            var raw = V(F.C9 + (int)col);
            if (ValueParsers.TryDecimal(raw, out var value)) amounts[(int)col] = value;
            else bad.Add($"кол. {AmountCols.Label(col)} „{ValueParsers.ToText(raw)}“");
        }
        if (bad.Count > 0) res.Warn(rowNo, "Невалидни суми (приети за 0): " + string.Join(", ", bad) + ".");

        DateOnly? date = ValueParsers.TryDate(V(F.Date), out var d) ? d : null;
        if (date is null)
        {
            var dateText = T(F.Date).Trim();
            res.Warn(rowNo, dateText.Length == 0 ? "Липсва дата на документа." : $"Невалидна дата на документа „{dateText}“.");
        }
        if (docNo.Length == 0) res.Warn(rowNo, "Липсва номер на документа.");

        record = new DiaryRecord
        {
            Side = side,
            SourceFile = res.FileName,
            SourceRow = rowNo,
            Period = period,
            PeriodSource = period is not null ? PeriodSource.FileHeader : PeriodSource.DocumentDate,
            LineNo = lineNo,
            Branch = T(F.Branch),
            DocTypeText = docTypeText?.Invoke(docType) ?? docType,
            DocNo = docNo,
            DocDate = date,
            CounterpartyId = T(F.CpId),
            CounterpartyName = T(F.CpName),
            Description = T(F.Description),
            Col8a = T(F.C8a),
            Amounts = amounts,
        };
        error = "";
        _ = periodIsRange;
        return true;
    }

    internal static void CheckTotals(SheetGrid sh, int r, Dictionary<F, int> map, List<DiaryRecord> block, ImportResult res, string blockName)
    {
        int rowNo = r + 1;
        var expected = new decimal[AmountCols.Count];
        var parsed = new decimal[AmountCols.Count];
        foreach (var col in AmountCols.All)
        {
            if (map.TryGetValue(F.C9 + (int)col, out var c) && ValueParsers.TryDecimal(sh.Get(r, c), out var v))
                expected[(int)col] = v;
            parsed[(int)col] = block.Sum(x => x[col]);
        }

        var check = new TotalsCheck { Block = blockName, Row = rowNo, Expected = expected, Parsed = parsed, RecordCount = block.Count };
        res.TotalsChecks.Add(check);
        if (check.IsOk)
        {
            res.Info(rowNo, $"Контролни суми ({blockName}): съвпадат – {block.Count} реда.");
        }
        else
        {
            var diffs = AmountCols.All
                .Where(c => expected[(int)c] != parsed[(int)c])
                .Select(c => $"кол. {AmountCols.Label(c)}: във файла {Fmt.Money(expected[(int)c])}, прочетено {Fmt.Money(parsed[(int)c])}");
            res.Warn(rowNo, $"Контролните суми ({blockName}) НЕ съвпадат с прочетените редове: " + string.Join("; ", diffs) + ".");
        }
    }

    private static Dictionary<F, int> DefaultMap()
    {
        var map = new Dictionary<F, int>();
        foreach (F f in Enum.GetValues<F>()) map[f] = (int)f;
        return map;
    }

    internal static bool TryMapColumnNumbers(SheetGrid sh, int r, out Dictionary<F, int> map)
    {
        map = [];
        if (r < 0 || r >= sh.RowCount) return false;
        var row = sh.Rows[r];
        for (int c = 0; c < row.Length; c++)
        {
            var t = ValueParsers.NormalizeHeader(ValueParsers.ToText(row[c]));
            int idx = Array.IndexOf(ColumnCaptions, t);
            if (idx >= 0 && !map.ContainsKey((F)idx)) map[(F)idx] = c;
        }
        return map.Count >= 12
               && map.ContainsKey(F.LineNo) && map.ContainsKey(F.DocType) && map.ContainsKey(F.DocNo)
               && map.ContainsKey(F.Date) && map.ContainsKey(F.C10) && map.ContainsKey(F.C11);
    }

    private static bool IsPeriodRow(SheetGrid sh, int r, out YearMonth from, out YearMonth to)
    {
        from = to = default;
        if (sh.NonEmptyCount(r) != 1) return false;
        var text = sh.RowText(r);
        if (ValueParsers.TryDate(text, out _)) return false;
        return ValueParsers.TryParsePeriodLabel(text, out from, out to);
    }

    internal static bool IsTotalsRow(SheetGrid sh, int r, Dictionary<F, int> map)
    {
        if (map.TryGetValue(F.LineNo, out var c) && ValueParsers.TryInt(sh.Get(r, c), out var n) && n > 0) return false;
        int limit = Math.Min(sh.ColumnCount, 8);
        for (int col = 0; col < limit; col++)
        {
            var t = sh.Text(r, col).ToLowerInvariant();
            if (t.Contains("суми дневник") || t.StartsWith("общо", StringComparison.Ordinal)
                || t.StartsWith("всичко", StringComparison.Ordinal) || t.StartsWith("сума", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
