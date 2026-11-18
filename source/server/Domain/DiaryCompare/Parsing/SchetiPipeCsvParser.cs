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
/// Счетоводство+ purchase diary, the accumulated export – pipe-delimited text (Windows-1251). Until 2026-11-17 this was
/// taken for the НАП side; it is the accounting program's export (the owner: "the real accumulated Scheti format"):
/// <code>
/// ФИРМА ЕООД|
/// Дневник Покупки|
/// Год.|Месец|№|Клон|Документ|Номер|Дата|ИН по ЗДДС|Контрагент|Вид стока / услуга|8a|9|10|11|12|13|14|15|
/// 2025|януари|1|0|Фактура|0000000123|31.01.2025|BG123456786|ДОСТАВЧИК ООД|Покупка на стоки| |0,00|100,00|20,00|0,00|0,00|0,00|0,00|
/// </code>
/// Columns are located by header name, so the parser tolerates re-ordered or extra columns.
/// </summary>
public sealed class SchetiPipeCsvParser : IDiaryParser
{
    private enum F
    {
        Year, Month, LineNo, Branch, DocType, DocNo, Date, CpId, CpName, Description, C8a,
        C9, C10, C11, C12, C13, C14, C15,
    }

    private static readonly (F Field, string[] Names)[] Aliases =
    [
        (F.Year, ["год.", "год", "година"]),
        (F.Month, ["месец", "мес.", "мес"]),
        (F.LineNo, ["№", "no", "№поред", "№наред", "пореденномер"]),
        (F.Branch, ["клон"]),
        (F.DocType, ["документ", "виддокумент", "виднадокумента", "виддок."]),
        (F.DocNo, ["номер", "номернадокумента", "№надокумент", "номердокумент", "номердок."]),
        (F.Date, ["дата", "датанадокумента", "датадокумент", "датадок."]),
        (F.CpId, ["инпозддс", "ин", "еик", "булстат", "иннаконтрагента", "ддсномер", "идент.№"]),
        (F.CpName, ["контрагент", "иненаконтрагента", "наименование", "доставчик", "наименованиенаконтрагента"]),
        (F.Description, ["видстока/услуга", "видстока", "виднастоката", "виднастокатаилиобхватнауслугата", "предметнадоставка", "основание", "описание"]),
        (F.C8a, ["8а"]),
        (F.C9, ["9"]), (F.C10, ["10"]), (F.C11, ["11"]), (F.C12, ["12"]), (F.C13, ["13"]), (F.C14, ["14"]), (F.C15, ["15"]),
    ];

    public string Name => "Счетоводство+ – натрупан дневник за покупките (текст, разделител „|“)";

    public DiarySide? TypicalSide => DiarySide.Accounting;

    public int Detect(SourceDocument document)
    {
        if (document.Kind != SourceKind.Text) return 0;
        for (int i = 0; i < Math.Min(25, document.Lines.Count); i++)
        {
            if (TryMapHeader(document.Lines[i], out _)) return 100;
        }
        return 0;
    }

    public ImportResult Parse(SourceDocument document, DiarySide side)
    {
        var res = new ImportResult { FilePath = document.Path, Side = side, FormatName = Name, EncodingName = document.EncodingName };
        var lines = document.Lines;

        int headerIndex = -1;
        Dictionary<F, int>? map = null;
        for (int i = 0; i < Math.Min(25, lines.Count); i++)
        {
            if (TryMapHeader(lines[i], out var m))
            {
                headerIndex = i;
                map = m;
                break;
            }
        }
        if (map is null)
        {
            res.Fail("Не е намерен заглавен ред (Год.|Месец|…|9|10|11…).");
            return res;
        }

        var preamble = lines.Take(headerIndex).Select(Inner).Where(l => l.Length > 0).ToList();
        if (preamble.Count > 0) res.CompanyName = preamble[0];
        if (preamble.Count > 1) res.Title = preamble[1];
        if (res.Title is not null && res.Title.Contains("продажби", StringComparison.OrdinalIgnoreCase))
        {
            res.Fail("Файлът е дневник за продажбите – поддържат се само дневници за покупките.");
            return res;
        }

        int requiredColumns = map.Values.Max() + 1;
        for (int i = headerIndex + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (Inner(line).Length == 0) continue;
            int rowNo = i + 1;
            var fields = line.Split('|');

            string Get(F f) => map.TryGetValue(f, out var idx) && idx < fields.Length ? fields[idx].Trim() : "";

            if (fields.Length < requiredColumns)
            {
                if (LooksLikeTotals(line)) res.Info(rowNo, "Пропуснат ред с общи суми.");
                else res.Warn(rowNo, $"Недостатъчен брой колони ({fields.Length} от {requiredColumns}) – редът е пропуснат.");
                continue;
            }

            var yearText = Get(F.Year);
            var monthText = Get(F.Month);
            if (!int.TryParse(yearText, out var year) || ValueParsers.ParseMonth(monthText) is not int month
                || !YearMonth.TryCreate(year, month, out var period))
            {
                if (LooksLikeTotals(line)) res.Info(rowNo, "Пропуснат ред с общи суми.");
                else res.Warn(rowNo, $"Невалиден период „{yearText} {monthText}“ – редът е пропуснат.");
                continue;
            }

            var amounts = new decimal[AmountCols.Count];
            var badAmounts = new List<string>();
            foreach (var col in AmountCols.All)
            {
                var text = Get(F.C9 + (int)col);
                if (ValueParsers.TryDecimal(text, out var value)) amounts[(int)col] = value;
                else badAmounts.Add($"кол. {AmountCols.Label(col)} „{text}“");
            }
            if (badAmounts.Count > 0)
                res.Warn(rowNo, "Невалидни суми (приети за 0): " + string.Join(", ", badAmounts) + ".");

            var dateText = Get(F.Date);
            DateOnly? date = ValueParsers.TryDate(dateText, out var d) ? d : null;
            if (date is null)
                res.Warn(rowNo, dateText.Length == 0 ? "Липсва дата на документа." : $"Невалидна дата на документа „{dateText}“.");

            var docNo = Get(F.DocNo);
            if (docNo.Length == 0) res.Warn(rowNo, "Липсва номер на документа.");

            res.Records.Add(new DiaryRecord
            {
                Side = side,
                SourceFile = res.FileName,
                SourceRow = rowNo,
                Period = period,
                PeriodSource = PeriodSource.Row,
                LineNo = int.TryParse(Get(F.LineNo), out var lineNo) ? lineNo : null,
                Branch = Get(F.Branch),
                DocTypeText = Get(F.DocType),
                DocNo = docNo,
                DocDate = date,
                CounterpartyId = Get(F.CpId),
                CounterpartyName = Get(F.CpName),
                Description = Get(F.Description),
                Col8a = Get(F.C8a),
                Amounts = amounts,
            });
        }

        ImportDiagnostics.CheckNumbering(res);
        return res;
    }

    private static bool TryMapHeader(string line, out Dictionary<F, int> map)
    {
        map = [];
        if (!line.Contains('|')) return false;
        var fields = line.Split('|');
        for (int i = 0; i < fields.Length; i++)
        {
            var h = ValueParsers.NormalizeHeader(fields[i]);
            if (h.Length == 0) continue;
            foreach (var (field, names) in Aliases)
            {
                if (!map.ContainsKey(field) && names.Contains(h))
                {
                    map[field] = i;
                    break;
                }
            }
        }
        return map.ContainsKey(F.Year) && map.ContainsKey(F.Month) && map.ContainsKey(F.DocNo)
               && map.ContainsKey(F.C10) && map.ContainsKey(F.C11);
    }

    private static bool LooksLikeTotals(string line)
    {
        var l = line.ToLowerInvariant();
        return l.Contains("общо") || l.Contains("всичко") || l.Contains("суми");
    }

    /// <summary>A line without the surrounding "|" separators and spaces: "ФИРМА ЕООД|" → "ФИРМА ЕООД", "| | |" → "".</summary>
    private static string Inner(string line)
    {
        var s = line.Trim();
        while (s.Length > 0 && (s[0] == '|' || s[^1] == '|')) s = s.Trim('|').Trim();
        return s;
    }
}
