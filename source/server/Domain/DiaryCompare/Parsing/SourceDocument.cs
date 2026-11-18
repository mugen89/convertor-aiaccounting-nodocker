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
using System.Text;
using ExcelDataReader;

namespace DiaryCompare.Core.Parsing;

public enum SourceKind
{
    Text,
    Spreadsheet,
}

/// <summary>A sheet of raw cell values (row-major, ragged rows allowed).</summary>
public sealed class SheetGrid
{
    public SheetGrid(string name, IReadOnlyList<object?[]> rows)
    {
        Name = name;
        Rows = rows;
        ColumnCount = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
    }

    public string Name { get; }
    public IReadOnlyList<object?[]> Rows { get; }
    public int RowCount => Rows.Count;
    public int ColumnCount { get; }

    public object? Get(int row, int col) =>
        row >= 0 && row < Rows.Count && col >= 0 && col < Rows[row].Length ? Rows[row][col] : null;

    public string Text(int row, int col) => ValueParsers.ToText(Get(row, col));

    public int NonEmptyCount(int row)
    {
        if (row < 0 || row >= Rows.Count) return 0;
        int n = 0;
        foreach (var v in Rows[row])
        {
            if (ValueParsers.ToText(v).Length > 0) n++;
        }
        return n;
    }

    public bool IsRowEmpty(int row) => NonEmptyCount(row) == 0;

    /// <summary>All non-empty cell texts of a row joined with spaces.</summary>
    public string RowText(int row)
    {
        if (row < 0 || row >= Rows.Count) return "";
        return string.Join(' ', Rows[row].Select(ValueParsers.ToText).Where(t => t.Length > 0));
    }
}

/// <summary>A loaded input file. Text files expose their lines and (when delimited) a synthetic grid.</summary>
public sealed class SourceDocument
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public SourceKind Kind { get; init; }
    public IReadOnlyList<string> Lines { get; init; } = [];
    public string? EncodingName { get; init; }
    public char? Delimiter { get; init; }
    public IReadOnlyList<SheetGrid> Sheets { get; init; } = [];

    public static SourceDocument Load(string path)
    {
        EncodingSupport.Ensure();
        var head = new byte[2048];
        int read;
        using (var fs = OpenShared(path)) read = fs.Read(head, 0, head.Length);

        var extension = System.IO.Path.GetExtension(path);
        if (read == 0) throw new SourceFormatException("Файлът е празен.");
        if (read >= 4 && head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F')
            throw new SourceFormatException("Файлът е PDF документ. Нужен е дневникът като текстов файл (CSV) или като Excel файл.");

        bool isCfb = read >= 8 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0;
        bool isZip = read >= 4 && head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04;
        if (isCfb || isZip) return LoadSpreadsheet(path);

        var start = SniffText(head, read).TrimStart(' ', '\t', '\r', '\n');
        if (start.StartsWith('<') && (start.Contains("<html", StringComparison.OrdinalIgnoreCase) || start.Contains("<table", StringComparison.OrdinalIgnoreCase)))
        {
            throw new SourceFormatException(
                $"Файлът е уеб страница (HTML), макар да е с разширение „{extension}“. " +
                "Отворете го в Excel, запишете го като „Работна книга на Excel (.xlsx)“ и го добавете отново.");
        }
        return LoadText(path);
    }

    /// <summary>The first bytes as text, only to recognise web pages: BOM-aware, Latin-1 otherwise (the markup is ASCII).</summary>
    private static string SniffText(byte[] b, int n)
    {
        if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, (n - 2) & ~1);
        if (n >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, (n - 2) & ~1);
        int skip = n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
        return Encoding.Latin1.GetString(b, skip, n - skip);
    }

    /// <summary>Read-only and shared, so a file that is open in Excel can still be read.</summary>
    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static SourceDocument LoadSpreadsheet(string path)
    {
        var sheets = new List<SheetGrid>();
        using var stream = OpenShared(path);
        using var reader = ExcelReaderFactory.CreateReader(stream, new ExcelReaderConfiguration
        {
            FallbackEncoding = EncodingSupport.Windows1251,
        });
        do
        {
            var rows = new List<object?[]>();
            while (reader.Read())
            {
                var row = new object?[reader.FieldCount];
                for (int c = 0; c < reader.FieldCount; c++) row[c] = reader.GetValue(c);
                rows.Add(row);
            }
            sheets.Add(new SheetGrid(reader.Name ?? $"Лист{sheets.Count + 1}", rows));
        }
        while (reader.NextResult());

        return new SourceDocument { Path = path, Kind = SourceKind.Spreadsheet, Sheets = sheets };
    }

    private static SourceDocument LoadText(string path)
    {
        byte[] bytes;
        using (var fs = OpenShared(path))
        using (var buffer = new MemoryStream())
        {
            fs.CopyTo(buffer);
            bytes = buffer.ToArray();
        }
        var (encoding, bom) = DetectEncoding(bytes);
        var text = encoding.GetString(bytes, bom, bytes.Length - bom);
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        var delimiter = DetectDelimiter(lines);

        var sheets = new List<SheetGrid>();
        if (delimiter is char d)
        {
            var rows = lines.Select(l => (object?[])l.Split(d).Select(f => (object?)f).ToArray()).ToList();
            sheets.Add(new SheetGrid(System.IO.Path.GetFileNameWithoutExtension(path), rows));
        }

        return new SourceDocument
        {
            Path = path,
            Kind = SourceKind.Text,
            Lines = lines,
            EncodingName = encoding.WebName,
            Delimiter = delimiter,
            Sheets = sheets,
        };
    }

    /// <summary>BOM → UTF-8/UTF-16; otherwise strict UTF-8 if valid, else Windows-1251 (Cyrillic ANSI).</summary>
    internal static (Encoding Encoding, int BomLength) DetectEncoding(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return (new UTF8Encoding(false), 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return (Encoding.Unicode, 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return (Encoding.BigEndianUnicode, 2);
        try
        {
            new UTF8Encoding(false, true).GetString(b);
            return (new UTF8Encoding(false), 0);
        }
        catch (DecoderFallbackException)
        {
            return (EncodingSupport.Windows1251, 0);
        }
    }

    private static char? DetectDelimiter(IReadOnlyList<string> lines)
    {
        var sample = lines.Where(l => !string.IsNullOrWhiteSpace(l)).Take(60).ToList();
        if (sample.Count == 0) return null;
        foreach (var c in new[] { '|', '\t', ';', ',' })
        {
            int withDelimiter = sample.Count(l => l.Contains(c));
            if (withDelimiter >= Math.Max(1, sample.Count * 0.6)) return c;
        }
        return null;
    }
}

public static class EncodingSupport
{
    private static int _registered;

    public static void Ensure()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding Windows1251
    {
        get
        {
            Ensure();
            return Encoding.GetEncoding(1251);
        }
    }
}
