// Web edition only (2026-11-30) - not part of the standalone app "Sravnenie na dnevnici".
// Scheti.Web.csproj has no implicit usings and no nullable context.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
// ---- end of web-edition header ----
using DiaryCompare.Core.Model;

namespace DiaryCompare.Core.Parsing;

/// <summary>
/// The purchase diary in NAP's file format – ПОКУПКИ.TXT (POKUPKI.TXT): the fixed-width text every accounting program
/// writes for the monthly VAT return (ППЗДДС). Windows-1251, one document per line, no header and no totals, 274
/// characters a line:
/// <code>
/// pos. width  field                                          e.g.
///    1   15   ИН по ЗДДС на фирмата                          BG123456789
///   16    6   данъчен период ГГГГММ                          202604
///   22    4   клон                                           0
///   26   15   пореден № в дневника (right-aligned)           1
///   41    2   вид на документа (код)                         01
///   43   20   номер на документа                             0000000123
///   63   10   дата на документа дд/мм/гггг                   15/04/2026
///   73   15   ИН на контрагента                              BG987654321
///   88   50   име на контрагента                             ДОСТАВЧИК ЕООД
///  138   30   вид на стоката / обхват на услугата
///  168 7×15   кол. 9 … 15 (right-aligned, "." decimal)       250.00
///  273    2   доставка по чл. 163а / внос по чл. 167а ЗДДС   (кол. 8а; usually blank)
/// </code>
/// The owner (2026-11-30): a client taken over in May brings January – April from its former program in this format;
/// those months are compared with NAP's report together with the Счетоводство+ diary from May on – so it is an
/// accounting-side format, read with the Счетоводство+ exports. The file has the company's ИН but not its name: the
/// company check compares the ИН with the ЕИК of NAP's report (<see cref="ImportResult.CompanyId"/>).
/// The sales diary of the same family (ПРОДАЖБИ.TXT) starts with the same fields but carries more amount columns after
/// position 272 – it is recognised and refused, as every sales diary.
/// </summary>
public sealed class NapPurchasesTxtParser : IDiaryParser
{
    // 0-based offsets and widths of the record
    private const int IdAt = 0, IdLen = 15;
    private const int PeriodAt = 15, PeriodLen = 6;
    private const int BranchAt = 21, BranchLen = 4;
    private const int LineNoAt = 25, LineNoLen = 15;
    private const int TypeAt = 40, TypeLen = 2;
    private const int DocNoAt = 42, DocNoLen = 20;
    private const int DateAt = 62, DateLen = 10;
    private const int CpIdAt = 72, CpIdLen = 15;
    private const int CpNameAt = 87, CpNameLen = 50;
    private const int DescriptionAt = 137, DescriptionLen = 30;
    private const int AmountsAt = 167, AmountLen = 15;
    private const int AmountsEnd = AmountsAt + AmountCols.Count * AmountLen; // 272: where the 7 amounts end
    private const int CodeAt = AmountsEnd, CodeLen = 2;
    private const int RecordLength = CodeAt + CodeLen; // 274

    public string Name => "Дневник за покупките – файл за НАП (ПОКУПКИ.TXT)";

    public DiarySide? TypicalSide => DiarySide.Accounting;

    public int Detect(SourceDocument document)
    {
        if (document.Kind != SourceKind.Text) return 0;
        var sample = document.Lines.Where(l => !IsBlank(l)).Take(50).ToList();
        if (sample.Count == 0) return 0;
        int records = sample.Count(IsRecord);
        // a stray line (an edited file) is reported when the file is read; most of the lines must be records
        return records > 0 && records >= sample.Count * 0.8 ? 100 : 0;
    }

    public ImportResult Parse(SourceDocument document, DiarySide side)
    {
        var res = new ImportResult { FilePath = document.Path, Side = side, FormatName = Name, EncodingName = document.EncodingName };
        var lines = document.Lines;

        var records = lines.Where(l => !IsBlank(l) && IsRecord(l)).ToList();
        if (records.Count > 0 && records.Count(IsSalesLayout) * 2 > records.Count)
        {
            res.Fail("Файлът е дневник за продажбите във формата за НАП (ПРОДАЖБИ.TXT) – поддържат се само дневници за покупките.");
            return res;
        }

        var companies = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (IsBlank(line)) continue;
            int rowNo = i + 1;

            if (line.Length < AmountsEnd)
            {
                res.Warn(rowNo, $"Редът е по-къс от запис на ПОКУПКИ.TXT ({line.Length} от {RecordLength} знака) – пропуснат.");
                continue;
            }
            var periodText = Field(line, PeriodAt, PeriodLen);
            if (!TryPeriod(periodText, out var period))
            {
                res.Warn(rowNo, $"Невалиден период „{periodText}“ (позиции 16–21, ГГГГММ) – редът е пропуснат.");
                continue;
            }

            var amounts = new decimal[AmountCols.Count];
            var badAmounts = new List<string>();
            foreach (var col in AmountCols.All)
            {
                var text = Field(line, AmountsAt + (int)col * AmountLen, AmountLen);
                if (ValueParsers.TryDecimal(text, out var value)) amounts[(int)col] = value;
                else badAmounts.Add($"кол. {AmountCols.Label(col)} „{text}“");
            }
            if (badAmounts.Count > 0)
                res.Warn(rowNo, "Невалидни суми (приети за 0): " + string.Join(", ", badAmounts) + ".");

            var dateText = Field(line, DateAt, DateLen);
            DateOnly? date = ValueParsers.TryDate(dateText, out var d) ? d : null;
            if (date is null)
                res.Warn(rowNo, dateText.Length == 0 ? "Липсва дата на документа." : $"Невалидна дата на документа „{dateText}“.");

            var docNo = Field(line, DocNoAt, DocNoLen);
            if (docNo.Length == 0) res.Warn(rowNo, "Липсва номер на документа.");

            var company = Field(line, IdAt, IdLen);
            if (company.Length > 0) companies[company] = companies.GetValueOrDefault(company) + 1;

            res.Records.Add(new DiaryRecord
            {
                Side = side,
                SourceFile = res.FileName,
                SourceRow = rowNo,
                Period = period,
                PeriodSource = PeriodSource.Row,
                LineNo = int.TryParse(Field(line, LineNoAt, LineNoLen), NumberStyles.None, CultureInfo.InvariantCulture, out var lineNo) ? lineNo : null,
                Branch = Field(line, BranchAt, BranchLen),
                DocTypeText = DocTypeText(Field(line, TypeAt, TypeLen)),
                DocNo = docNo,
                DocDate = date,
                CounterpartyId = Field(line, CpIdAt, CpIdLen),
                CounterpartyName = Field(line, CpNameAt, CpNameLen),
                NameCut = Fills(line, CpNameAt, CpNameLen),
                Description = Field(line, DescriptionAt, DescriptionLen),
                Col8a = Field(line, CodeAt, CodeLen),
                Amounts = amounts,
            });
        }

        if (companies.Count > 0)
        {
            var byCount = companies.OrderByDescending(kv => kv.Value).ToList();
            res.CompanyId = byCount[0].Key;
            res.Info(null, $"Дневник за покупките на фирма с ИН по ЗДДС {res.CompanyId}. Файлът не съдържа името на фирмата – " +
                           "дали е същата фирма, се проверява по ИН срещу справката на НАП.");
            if (byCount.Count > 1)
            {
                res.Warn(null, "Записите във файла са на различни фирми: " +
                               string.Join(", ", byCount.Select(kv => $"{kv.Key} ({Fmt.Count(kv.Value)} реда)")) + ".");
            }
        }

        ImportDiagnostics.CheckNumbering(res);
        return res;
    }

    /// <summary>
    /// A line of the file: long enough for the seven amounts, a valid period ГГГГММ at 16–21 and seven amounts at 168–272
    /// (a blank amount counts as 0, as in the other formats).
    /// </summary>
    private static bool IsRecord(string line)
    {
        if (line.Length < AmountsEnd || !TryPeriod(Field(line, PeriodAt, PeriodLen), out _)) return false;
        for (int i = 0; i < AmountCols.Count; i++)
        {
            if (!ValueParsers.TryDecimal(Field(line, AmountsAt + i * AmountLen, AmountLen), out _)) return false;
        }
        return true;
    }

    /// <summary>ПРОДАЖБИ.TXT: after the first seven amounts come more (15 wide) – where ПОКУПКИ.TXT has its 2-character code.</summary>
    private static bool IsSalesLayout(string line)
    {
        var rest = line.TrimEnd();
        if (rest.Length <= RecordLength) return false;
        var next = Field(rest, AmountsEnd, AmountLen);
        return next.Length > 0 && ValueParsers.TryDecimal(next, out _);
    }

    /// <summary>„01“ → „01 - Фактура“ (as NAP's report writes the type), so the type reads the same across the formats.</summary>
    private static string DocTypeText(string code)
    {
        var kind = DocKinds.Parse(code);
        return kind == DocKind.Unknown ? code : $"{DocKinds.Code(kind)} - {DocKinds.Name(kind)}";
    }

    /// <summary>„202604“.</summary>
    private static bool TryPeriod(string text, out YearMonth period)
    {
        period = default;
        if (text.Length != PeriodLen || !Keys.IsAllDigits(text)) return false;
        int yyyymm = int.Parse(text, CultureInfo.InvariantCulture);
        return yyyymm / 100 is >= 1990 and <= 2100 && YearMonth.TryCreate(yyyymm / 100, yyyymm % 100, out period);
    }

    /// <summary>The field's text, trimmed; a line cut short (trailing spaces removed by an editor) gives what is there.</summary>
    private static string Field(string line, int at, int length)
    {
        if (at >= line.Length) return "";
        return line.Substring(at, Math.Min(length, line.Length - at)).Trim();
    }

    /// <summary>The text reaches the end of its field (the last or the last but one position) – a longer value was cut.</summary>
    private static bool Fills(string line, int at, int length)
    {
        if (line.Length < at + length) return false;
        return line.Substring(at, length).TrimEnd().Length >= length - 1;
    }

    /// <summary>Empty, spaces only, or the end-of-file mark (Ctrl+Z) some DOS-era programs still write.</summary>
    private static bool IsBlank(string line) => line.Trim(' ', '\t', '\u001A').Length == 0;
}
