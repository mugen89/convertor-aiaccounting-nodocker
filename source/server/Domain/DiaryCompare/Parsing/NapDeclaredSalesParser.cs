// Web edition only (2026-11-17) - not part of the standalone app "Sravnenie na dnevnici".
// Scheti.Web.csproj has no implicit usings and no nullable context.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
// ---- end of web-edition header ----
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

/// <summary>
/// The NAP side: NAP's „Справка за обявени продажби от регистрирани по ЗДДС лица към ЗЛ“ (.xlsx / .xls) – what the
/// suppliers declared in their sales diaries as sales to the company:
/// <code>
/// A1:I3   НАЦИОНАЛНА АГЕНЦИЯ ЗА ПРИХОДИТЕ …
/// A4:I11  СПРАВКА ЗА ОБЯВЕНИ ПРОДАЖБИ ОТ РЕГИСТРИРАНИ ПО ЗДДС ЛИЦА КЪМ ЗЛ / Година: 2026; Месец от: 1; Месец до: 10 /
///         ЕГН/ЛНЧ/Сл.номер/Булстат: 123456789 / Име: Примерна Фирма / Дата и час на изпълнение: …
/// row 12  Идент. № на доставчика ВИН | Наименование на доставчика | Период | № на документ | Тип на документ |
///         Дата на издаване | Предмет на доставка | 0210: Сума на ДО | 0220: Начислен ДДС   (merged down to row 15)
/// row 16… 987654321 | ДОСТАВЧИК ЕООД | 202601 | 0000000123 | 01 - Фактура | 26.01.2026 | продажба на стока | 100.5 | 20.1
/// </code>
/// A declaration has a base and a VAT amount only. They are placed in the purchase-diary columns the way the original
/// VBA tool compared them: with VAT – base in кол. 10 and VAT in кол. 11 (full tax credit); without VAT – the base in
/// кол. 9. The comparison knows these records are declarations (<see cref="DiaryRecord.Declared"/>) and does not hold
/// the supplier responsible for how the company books its credit, its 8а, its branch or a later period.
/// </summary>
public sealed partial class NapDeclaredSalesParser : IDiaryParser
{
    private enum F { CpId, CpName, Period, DocNo, DocType, Date, Description, Base, Vat }

    public string Name => "НАП – справка за обявени продажби от доставчиците (Excel)";

    public DiarySide? TypicalSide => DiarySide.Nap;

    [GeneratedRegex(@"Име:\s*(?<name>[^\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex NameRx();

    [GeneratedRegex(@"Булстат:\s*(?<id>[0-9A-Za-z]+)", RegexOptions.IgnoreCase)]
    private static partial Regex IdRx();

    public int Detect(SourceDocument document)
    {
        if (document.Kind != SourceKind.Spreadsheet) return 0;
        foreach (var sheet in document.Sheets)
        {
            if (FindHeader(sheet) is not null) return 100;
        }
        return 0;
    }

    public ImportResult Parse(SourceDocument document, DiarySide side)
    {
        var res = new ImportResult { FilePath = document.Path, Side = side, FormatName = Name };
        foreach (var sheet in document.Sheets)
        {
            var found = FindHeader(sheet);
            if (found is null) continue;
            var (headerRow, map) = found.Value;
            ReadPreamble(sheet, headerRow, res);
            ReadRows(sheet, headerRow, map, side, res);
            if (res.Records.Count == 0 && !res.Failed)
                res.Warn(null, "Справката не съдържа документи за избрания период.");
            return res;
        }
        res.Fail("Не е намерен заглавният ред на справката („Идент. № на доставчика“ … „0210“ … „0220“).");
        return res;
    }

    /// <summary>The header row: supplier id, document number and the two amount columns (0210, 0220) must be there.</summary>
    private static (int Row, Dictionary<F, int> Map)? FindHeader(SheetGrid sheet)
    {
        for (int r = 0; r < Math.Min(40, sheet.RowCount); r++)
        {
            var map = new Dictionary<F, int>();
            for (int c = 0; c < sheet.ColumnCount; c++)
            {
                // NormalizeHeader drops every space: „0210: Сума на ДО“ → „0210:суманадо“
                var h = ValueParsers.NormalizeHeader(sheet.Text(r, c));
                if (h.Length == 0) continue;
                F? f = h switch
                {
                    _ when h.StartsWith("0210") || h.Contains("суманадо") => F.Base,
                    _ when h.StartsWith("0220") || h.Contains("начисленддс") => F.Vat,
                    _ when h.StartsWith("идент") || h.StartsWith("иннадоставчика") => F.CpId,
                    _ when h.StartsWith("наименование") => F.CpName,
                    _ when h == "период" => F.Period,
                    _ when h.StartsWith("№надокумент") || h.StartsWith("номернадокумент") => F.DocNo,
                    _ when h.StartsWith("типнадокумент") || h.StartsWith("виднадокумент") => F.DocType,
                    _ when h.StartsWith("дата") => F.Date,
                    _ when h.StartsWith("предмет") => F.Description,
                    _ => null,
                };
                if (f is F field && !map.ContainsKey(field)) map[field] = c;
            }
            if (map.ContainsKey(F.CpId) && map.ContainsKey(F.DocNo) && map.ContainsKey(F.Base) && map.ContainsKey(F.Vat))
                return (r, map);
        }
        return null;
    }

    /// <summary>Title, company name and ЕИК from the merged block above the header.</summary>
    private static void ReadPreamble(SheetGrid sheet, int headerRow, ImportResult res)
    {
        var text = string.Join("\n", Enumerable.Range(0, headerRow).Select(sheet.RowText).Where(t => t.Length > 0));
        res.Title = text.Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => l.Contains("СПРАВКА", StringComparison.OrdinalIgnoreCase)) ?? "Справка за обявени продажби";
        var name = NameRx().Match(text);
        var id = IdRx().Match(text);
        if (name.Success) res.CompanyName = name.Groups["name"].Value.Trim();
        if (id.Success)
        {
            res.CompanyId = id.Groups["id"].Value; // 2026-11-30: checked against ПОКУПКИ.TXT, which has no company name
            res.Info(null, $"Справка на НАП за {res.CompanyName ?? "фирмата"} (ЕИК {res.CompanyId}): " +
                           "документите, които доставчиците са обявили като продажби към фирмата.");
        }
    }

    private static void ReadRows(SheetGrid sheet, int headerRow, Dictionary<F, int> map, DiarySide side, ImportResult res)
    {
        object? Get(int row, F f) => map.TryGetValue(f, out var c) ? sheet.Get(row, c) : null;
        string Text(int row, F f) => ValueParsers.ToText(Get(row, f));

        for (int r = headerRow + 1; r < sheet.RowCount; r++)
        {
            int rowNo = r + 1;
            var cpId = Text(r, F.CpId);
            var docNo = Text(r, F.DocNo);
            if (cpId.Length == 0 && docNo.Length == 0)
            {
                // the header's merged rows, blank rows, a totals row
                if (!sheet.IsRowEmpty(r) && sheet.RowText(r).Contains("общо", StringComparison.OrdinalIgnoreCase))
                    res.Info(rowNo, "Пропуснат ред с общи суми.");
                continue;
            }

            var periodText = Text(r, F.Period);
            if (!TryPeriod(periodText, out var period))
            {
                res.Warn(rowNo, $"Невалиден период „{periodText}“ – редът е пропуснат.");
                continue;
            }

            var badAmounts = new List<string>();
            if (!ValueParsers.TryDecimal(Get(r, F.Base), out var amountBase)) badAmounts.Add($"0210 „{Text(r, F.Base)}“");
            if (!ValueParsers.TryDecimal(Get(r, F.Vat), out var amountVat)) badAmounts.Add($"0220 „{Text(r, F.Vat)}“");
            if (badAmounts.Count > 0)
                res.Warn(rowNo, "Невалидни суми (приети за 0): " + string.Join(", ", badAmounts) + ".");

            // the original tool's placement: with VAT → 10 / 11, without → 9
            var amounts = new decimal[AmountCols.Count];
            if (amountVat != 0m)
            {
                amounts[(int)AmountCol.C10] = amountBase;
                amounts[(int)AmountCol.C11] = amountVat;
            }
            else
            {
                amounts[(int)AmountCol.C9] = amountBase;
            }

            DateOnly? date = ValueParsers.TryDate(Get(r, F.Date), out var d) ? d : null;
            if (date is null)
            {
                var dateText = Text(r, F.Date);
                res.Warn(rowNo, dateText.Length == 0 ? "Липсва дата на документа." : $"Невалидна дата на документа „{dateText}“.");
            }
            if (docNo.Length == 0) res.Warn(rowNo, "Липсва номер на документа.");

            res.Records.Add(new DiaryRecord
            {
                Side = side,
                SourceFile = res.FileName,
                SourceRow = rowNo,
                Period = period,
                PeriodSource = PeriodSource.Row,
                DocTypeText = Text(r, F.DocType),
                DocNo = docNo,
                DocDate = date,
                CounterpartyId = cpId,
                CounterpartyName = Text(r, F.CpName),
                Description = Text(r, F.Description),
                Amounts = amounts,
                Declared = true,
            });
        }
    }

    /// <summary>„202601“ (also as the number 202601.0) or „01.2026“ / „1/2026“.</summary>
    private static bool TryPeriod(string text, out YearMonth period)
    {
        period = default;
        var t = text.Trim();
        if (t.Length == 6 && int.TryParse(t, out var yyyymm))
            return YearMonth.TryCreate(yyyymm / 100, yyyymm % 100, out period);
        var parts = t.Split(['.', '/', '-', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b))
            return a > 12 ? YearMonth.TryCreate(a, b, out period) : YearMonth.TryCreate(b, a, out period);
        return false;
    }
}
