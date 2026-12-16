// Web edition only (2026-12-16) - not part of the standalone app "Sravnenie na dnevnici".
// Scheti.Web.csproj has no implicit usings and no nullable context.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
// ---- end of web-edition header ----
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

/// <summary>
/// The VAT workbook of Microinvest Делта Pro („ДДСДневници ДеклVIES 2026.10 1.xls“): one .xls a month with the VAT return,
/// both diaries and the VIES declaration. Only the purchase diary is read. It is not the first sheet, so the sheets are
/// told apart by their titles:
/// <code>
/// VATDeclaration       СПРАВКА-ДЕКЛАРАЦИЯ …    each value is followed by its cell number:  1000.00 | 31 … 200.00 | 41
/// PurchaseDiaryReport  Дневник на покупките на ФИРМА ЕООД
///                      ИН по ЗДДС  BG123456789
///                      Данъчен период 10.2026
///                      (captions)
///                      1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 8а | 9 | 10 | 11 | 12 | 13 | 14 | 15
///                      №  клон  вид („Ф-ра“)  номер  дата  ИН  контрагент  вид стока  8а  amounts 9 … 15
///                      Общо: | 0 | 0 …         zeros, whatever the rows add up to
///                      Гл. счетоводител: … Управител:
/// SaleDiaryReport      Дневник на продажбите на …
/// VIESReport           VIES-ДЕКЛАРАЦИЯ
/// </code>
/// The diary's month is the one in the title; the documents may be dated months before it. As the program leaves its
/// „Общо:“ row at zero, the rows are checked against the VAT return in the same workbook.
/// </summary>
public sealed partial class MicroinvestDiaryParser : IDiaryParser
{
    /// <summary>
    /// Делта Pro's short names (its list „Тип документ“) of the documents a purchase diary may hold, written as NAP's
    /// report writes them. Any other name stays as it is in the file and is reported.
    /// </summary>
    private static readonly Dictionary<string, string> DocTypes = new(StringComparer.Ordinal)
    {
        [Keys.Text("Ф-ра")] = Label(DocKind.Invoice),
        [Keys.Text("ДИ")] = Label(DocKind.DebitNote),
        [Keys.Text("КИ")] = Label(DocKind.CreditNote),
        [Keys.Text("МД")] = Label(DocKind.Customs),
        [Keys.Text("Прот")] = Label(DocKind.Protocol),
        [Keys.Text("ПЗДДС")] = Label(DocKind.Protocol),
        [Keys.Text("Ф-ра(КО)")] = Label(DocKind.InvoiceCash),
        [Keys.Text("ДИ(КО)")] = Label(DocKind.DebitNoteCash),
        [Keys.Text("КИ(КО)")] = Label(DocKind.CreditNoteCash),
        [Keys.Text("Прот(КО)")] = Label(DocKind.Protocol91),
        [Keys.Text("Прот(КОдк)")] = Label(DocKind.Protocol92),
        [Keys.Text("ПротИДнрл")] = Label(DocKind.Protocol93),
        [Keys.Text("ПротИДрл")] = Label(DocKind.Protocol94),
        [Keys.Text("ПХрС")] = Label(DocKind.Protocol95),
        [Keys.Text("КИ126б")] = "Кредитно известие по чл. 126б, ал. 1",
        [Keys.Text("Прот126б")] = "Протокол по чл. 126б, ал. 2 и 7",
    };

    /// <summary>The cells of the VAT return that add up a column of the purchase diary (there is none for кол. 15).</summary>
    private static readonly Dictionary<string, AmountCol> DeclarationCells = new(StringComparer.Ordinal)
    {
        ["30"] = AmountCol.C9,
        ["31"] = AmountCol.C10,
        ["41"] = AmountCol.C11,
        ["32"] = AmountCol.C12,
        ["42"] = AmountCol.C13,
        ["43"] = AmountCol.C14,
    };

    [GeneratedRegex(@"^Дневник\s+на\s+(?<diary>покупките|продажбите)(?:\s+на(?:\s+(?<company>.+))?)?$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleRx();

    [GeneratedRegex(@"^ИН\s+по\s+ЗДДС\s*:?\s*(?<id>\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex CompanyIdRx();

    // „Данъчен период 10.2026“ (the diaries), „Данъчен период:“ | „10.2026“ (the VAT return)
    [GeneratedRegex(@"Данъчен\s+период\s*:?\s*(?<month>\d{1,2})\s*[./]\s*(?<year>\d{4})\s*(?:г\.?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex PeriodRx();

    public string Name => "Microinvest Делта Pro – ДДС дневници и декларация (Excel)";

    public DiarySide? TypicalSide => DiarySide.Accounting;

    public int Detect(SourceDocument document) =>
        document.Sheets.Any(s => IsDiary(s, "покупките") || IsDiary(s, "продажбите")) ? 100 : 0;

    public ImportResult Parse(SourceDocument document, DiarySide side)
    {
        var res = new ImportResult { FilePath = document.Path, Side = side, FormatName = Name, EncodingName = document.EncodingName };
        var diaries = document.Sheets.Where(s => IsDiary(s, "покупките")).ToList();
        if (diaries.Count == 0)
        {
            res.Fail("Във файла от Microinvest има само дневник за продажбите – поддържат се само дневници за покупките.");
            return res;
        }

        var others = document.Sheets.Except(diaries).Where(s => s.RowCount > 0).Select(s => $"„{s.Name}“").ToList();
        res.Info(null, $"Дневникът за покупките е в лист {string.Join(", ", diaries.Select(s => $"„{s.Name}“"))}." +
                       (others.Count > 0 ? $" Останалите листове ({string.Join(", ", others)}) не се сравняват." : ""));

        var months = new List<YearMonth>();
        foreach (var sheet in diaries)
        {
            if (ReadDiary(sheet, side, res) is { } month) months.Add(month);
            if (res.Failed) return res;
        }

        foreach (var g in res.Records.Where(r => r.DocTypeText.Length > 0 && r.DocKind == DocKind.Unknown).GroupBy(r => r.DocTypeText))
            res.Warn(null, $"Непознат вид на документ „{g.Key}“ ({Rows(g.Count())}) – остава, както е записан във файла.");

        bool checkedAny = false;
        foreach (var sheet in document.Sheets.Where(IsDeclaration)) checkedAny |= CheckDeclaration(sheet, months, res);
        if (!checkedAny && res.TotalsChecks.Count == 0 && res.Records.Count > 0)
        {
            res.Info(null, "Редът „Общо:“ във файла е с нули и няма справка-декларация за месеца – няма контролна сума, " +
                           "по която да се провери дали всички редове са прочетени.");
        }
        ImportDiagnostics.CheckNumbering(res);
        return res;
    }

    /// <summary>Reads one purchase diary; returns its month, null when the title does not say it.</summary>
    private static YearMonth? ReadDiary(SheetGrid sheet, DiarySide side, ImportResult res)
    {
        Dictionary<SchetiSheetParser.F, int>? map = null;
        YearMonth? period = null;
        var captions = new HashSet<string>(StringComparer.Ordinal);
        var block = new List<DiaryRecord>();

        for (int r = 0; r < sheet.RowCount; r++)
        {
            if (sheet.IsRowEmpty(r)) continue;
            int rowNo = r + 1;
            var rowText = sheet.RowText(r);

            if (TitleRx().Match(rowText) is { Success: true } title)
            {
                res.Title ??= rowText;
                if (title.Groups["company"].Success) res.CompanyName ??= title.Groups["company"].Value.Trim();
            }
            else if (CompanyIdRx().Match(rowText) is { Success: true } id)
            {
                res.CompanyId ??= id.Groups["id"].Value;
            }
            else if (PeriodOf(rowText) is { } month)
            {
                period = month;
            }
            else if (SchetiSheetParser.TryMapColumnNumbers(sheet, r, out var numbers))
            {
                map = numbers;
            }
            else if (map is null)
            {
                captions.Add(rowText); // above the column numbers
            }
            else if (captions.Contains(rowText))
            {
                // the captions once more, on a next page
            }
            else if (SchetiSheetParser.IsTotalsRow(sheet, r, map))
            {
                if (AmountCols.All.Any(c => Amount(sheet, r, map, c) != 0m))
                    SchetiSheetParser.CheckTotals(sheet, r, map, block, res, $"{sheet.Name}, {period?.ToString() ?? "без период"}");
                block = [];
            }
            else if (SchetiSheetParser.TryParseRow(sheet, r, map, side, res, period, false, out var record, out var error, DocTypeText))
            {
                res.Records.Add(record);
                block.Add(record);
            }
            else if (sheet.NonEmptyCount(r) >= 4) // fewer: the signatures under the diary
            {
                res.Warn(rowNo, error);
            }
        }

        if (map is null)
            res.Fail($"В лист „{sheet.Name}“ (дневник за покупките от Microinvest) няма ред с номерата на колоните (1, 2, … 15).");
        else if (period is null)
            res.Warn(null, $"В заглавието на лист „{sheet.Name}“ не е открит данъчният период – за период се използва датата на документа.");
        return period;
    }

    /// <summary>
    /// The VAT return's cells 30 – 43 against the rows read for its month. False when there is nothing to compare: no such
    /// cells, or a return for a month that is not among the diaries.
    /// </summary>
    private static bool CheckDeclaration(SheetGrid sheet, List<YearMonth> months, ImportResult res)
    {
        var cells = new Dictionary<AmountCol, (string Cell, decimal Value)>();
        YearMonth? month = null;
        for (int r = 0; r < sheet.RowCount; r++)
        {
            month ??= PeriodOf(sheet.RowText(r));
            decimal? value = null; // the cell before, when it is a number
            for (int c = 0; c < sheet.ColumnCount; c++)
            {
                var text = sheet.Text(r, c);
                if (text.Length == 0) continue;
                if (value is { } before && DeclarationCells.TryGetValue(text, out var col)) cells.TryAdd(col, (text, before));
                value = ValueParsers.TryDecimal(sheet.Get(r, c), out var number) ? number : null;
            }
        }
        if (cells.Count == 0 || (month is { } m && months.Count > 0 && !months.Contains(m))) return false;

        var rows = res.Records.Where(x => month is null || months.Count == 0 || x.Period == month).ToList();
        var expected = new decimal[AmountCols.Count];
        var parsed = new decimal[AmountCols.Count];
        foreach (var (col, cell) in cells)
        {
            expected[(int)col] = cell.Value;
            parsed[(int)col] = rows.Sum(x => x[col]);
        }
        var check = new TotalsCheck { Block = sheet.Name, Expected = expected, Parsed = parsed, RecordCount = rows.Count };
        res.TotalsChecks.Add(check);

        string Shown(AmountCol col) => $"кол. {AmountCols.Label(col)} (кл. {cells[col].Cell})";
        var order = cells.Keys.OrderBy(c => c).ToList();
        if (check.IsOk)
        {
            var sums = order.Where(c => expected[(int)c] != 0m).Select(c => $"{Shown(c)} {Fmt.Money(expected[(int)c])}").ToList();
            res.Info(null, $"Контролни суми: съвпадат със справката-декларация в същия файл – {Rows(rows.Count)}; " +
                           (sums.Count > 0 ? string.Join("; ", sums) : "всички суми са нула") + ".");
        }
        else
        {
            var diffs = order.Where(c => expected[(int)c] != parsed[(int)c])
                .Select(c => $"{Shown(c)}: в декларацията {Fmt.Money(expected[(int)c])}, в дневника {Fmt.Money(parsed[(int)c])}");
            res.Warn(null, "Дневникът НЕ съвпада със справката-декларация в същия файл: " + string.Join("; ", diffs) + ".");
        }
        return true;
    }

    private static bool IsDiary(SheetGrid sheet, string diary) =>
        Top(sheet).Any(t => TitleRx().Match(t) is { Success: true } m && m.Groups["diary"].Value.Equals(diary, StringComparison.OrdinalIgnoreCase));

    private static bool IsDeclaration(SheetGrid sheet) =>
        Top(sheet).Any(t => ValueParsers.NormalizeHeader(t).StartsWith("справка-декларация", StringComparison.Ordinal));

    /// <summary>The titles stand in the first rows of a sheet.</summary>
    private static IEnumerable<string> Top(SheetGrid sheet) => Enumerable.Range(0, Math.Min(10, sheet.RowCount)).Select(sheet.RowText);

    private static YearMonth? PeriodOf(string rowText)
    {
        var m = PeriodRx().Match(rowText);
        return m.Success && YearMonth.TryCreate(int.Parse(m.Groups["year"].Value, CultureInfo.InvariantCulture),
            int.Parse(m.Groups["month"].Value, CultureInfo.InvariantCulture), out var period) ? period : null;
    }

    private static decimal Amount(SheetGrid sheet, int r, Dictionary<SchetiSheetParser.F, int> map, AmountCol col) =>
        map.TryGetValue(SchetiSheetParser.F.C9 + (int)col, out var c) && ValueParsers.TryDecimal(sheet.Get(r, c), out var v) ? v : 0m;

    private static string DocTypeText(string text) => DocTypes.GetValueOrDefault(Keys.Text(text), text);

    private static string Rows(int count) => count == 1 ? "1 ред" : $"{Fmt.Count(count)} реда";

    private static string Label(DocKind kind) => $"{DocKinds.Code(kind)} - {DocKinds.Name(kind)}";
}
