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

/// <summary>A reader for one concrete export format.</summary>
public interface IDiaryParser
{
    /// <summary>Human readable format name shown in the UI.</summary>
    string Name { get; }

    /// <summary>The side this format normally comes from (used to warn when a file is added to the other list).</summary>
    DiarySide? TypicalSide { get; }

    /// <summary>How confident the parser is that it understands the document: 0 (no) … 100 (certain).</summary>
    int Detect(SourceDocument document);

    ImportResult Parse(SourceDocument document, DiarySide side);
}

/// <summary>Loads a file and hands it to the best matching parser.</summary>
public static class DiaryImporter
{
    private static int _nextRecordId;

    /// <summary>
    /// Registered parsers. To support another accounting program, implement <see cref="IDiaryParser"/> and add it here.
    /// </summary>
    public static IReadOnlyList<IDiaryParser> Parsers { get; } =
    [
        new NapDeclaredSalesParser(),
        new SchetiPipeCsvParser(),
        new SchetiSheetParser(),
        new NapPurchasesTxtParser(), // web edition (2026-11-30): ПОКУПКИ.TXT, e.g. from the client's former program
        new MicroinvestDiaryParser(), // web edition (2026-12-16): the VAT workbook of Microinvest Делта Pro
    ];

    public static ImportResult Import(string path, DiarySide side)
    {
        var fileName = Path.GetFileName(path);
        SourceDocument document;
        try
        {
            document = SourceDocument.Load(path);
        }
        catch (Exception ex)
        {
            return ImportResult.Failure(path, side, ErrorText.ForRead(ex, fileName), ErrorText.Technical(ex));
        }

        var ranked = Parsers
            .Select(p => (Parser: p, Score: SafeDetect(p, document)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ToList();

        if (ranked.Count == 0)
            return ImportResult.Failure(path, side, ErrorText.NotADiary);

        var parser = ranked[0].Parser;
        ImportResult result;
        try
        {
            result = parser.Parse(document, side);
        }
        catch (Exception ex)
        {
            return ImportResult.Failure(path, side,
                $"Файлът прилича на „{parser.Name}“, но не може да бъде прочетен докрай. Проверете дали не е променян ръчно.",
                ErrorText.Technical(ex));
        }

        result.EncodingName ??= document.EncodingName;
        result.TypicalSide = parser.TypicalSide;
        Detect8a(result);
        foreach (var r in result.Records)
        {
            r.Id = Interlocked.Increment(ref _nextRecordId);
            r.PrepareKeys();
        }
        if (!result.Failed && result.Records.Count == 0)
            result.Warn(null, "Във файла не са открити записи.");
        return result;
    }

    /// <summary>
    /// Column 8а is read the same way for the whole file: as amounts if any value looks like an amount, otherwise as codes.
    /// The outcome is reported in the import log so the user can see (and override) it.
    /// </summary>
    private static void Detect8a(ImportResult result)
    {
        var (kind, filled, mixed) = Col8aValues.Detect(result.Records.Select(r => r.Col8a));
        result.Col8aKind = kind;
        if (kind == Col8aKind.Empty) return;

        foreach (var r in result.Records)
        {
            if (Col8aValues.Classify(r.Col8a) != Col8aKind.Empty) r.Col8aKind = kind;
        }

        if (kind == Col8aKind.Code)
        {
            var values = result.Records
                .Select(r => r.Col8a.Trim())
                .Where(v => v.Length > 0 && Col8aValues.Classify(v) != Col8aKind.Empty)
                .GroupBy(v => v)
                .OrderByDescending(g => g.Count())
                .Take(6)
                .Select(g => $"„{g.Key}“ × {g.Count()}");
            result.Info(null, $"Колона 8а е попълнена в {filled} реда и съдържа кодове ({string.Join(", ", values)}). Сравнява се като код.");
        }
        else
        {
            var sum = result.Records.Where(r => Col8aValues.Classify(r.Col8a) != Col8aKind.Empty).Sum(Col8aValues.Amount);
            result.Info(null, $"Колона 8а е попълнена в {filled} реда и съдържа суми (общо {Fmt.Money(sum)}). " +
                              "Сравнява се като сума и не се добавя към „Общо“.");
            if (mixed)
            {
                result.Warn(null, "Колона 8а съдържа и суми, и кратки числа, които приличат на кодове – всички са приети за суми. " +
                                  "Ако това са кодове, изберете „Още настройки“ → „Колона 8а“ → „Винаги като код“.");
            }
        }
    }

    private static int SafeDetect(IDiaryParser parser, SourceDocument document)
    {
        try
        {
            return parser.Detect(document);
        }
        catch
        {
            return 0;
        }
    }
}
