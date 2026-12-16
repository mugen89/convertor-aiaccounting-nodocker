using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiCommon
{
    // ===== Shared plumbing of the two stateless AI Accounting lanes =====
    //
    // „AI Accounting - Приходи/ Продажби" (Web/AiSales) and „AI Accounting -
    // Разходи/ Покупки" + its foreign mode (Web/AiPurchases) are separate ports
    // of separate desktop forms — the business logic stays per lane, next to the
    // form it came from. What lives here is only what the web adds around them:
    // the launcher session kept in the workspace bag, the request shapes and the
    // grid DTO helpers.

    // ----- request shapes -----

    public sealed class AiOptionsRequest
    {
        public bool? Quantities { get; set; }
        public bool? AccDate { get; set; }
        // „Чуждестранни разходи" and since 2026-12-15 „Разходи" (AiLaneSession.
        // CurrencyMode / CurrencyMarker / QuantityMarker), and since 2026-12-06
        // „Приходи" (since 2026-12-07
        // „Вид Клиент": CurrencyMode / CurrencyMarker, and NonQuantity /
        // NonQuantityMarker for its second choice).
        public bool? Currency { get; set; }
        public string Marker { get; set; }
        public string QuantityMarker { get; set; }
        public bool? NonQuantity { get; set; }
        public string NonQuantityMarker { get; set; }
    }

    // „Приходи" — „Курс към дата…" (2026-12-06), and „Разходи" (2026-12-15): the
    // documents (DocIds, the grid's ids; none = every document in another currency) and the day,
    // yyyy-MM-dd — empty = back to the document date.
    public sealed class AiRateDateRequest
    {
        public int Seq { get; set; }
        public int[] DocIds { get; set; }
        public string Date { get; set; }
    }

    public sealed class AiConvertRequest
    {
        public string FileName { get; set; }
        public bool? Quantities { get; set; }
        public string Marker { get; set; }
        public string QuantityMarker { get; set; }
        public string NonQuantityMarker { get; set; }
    }

    public sealed class AiConfirmRequest
    {
        public bool Confirm { get; set; }
        public int Seq { get; set; }
        public int? Current { get; set; }
    }

    public sealed class AiCellWrite
    {
        public int Id { get; set; }          // the line's worksheet row (AiAccountingLine.SourceRow)
        public string Key { get; set; }      // "c{source column index}"
        public string Value { get; set; }
    }

    public sealed class AiCellsRequest
    {
        public int Seq { get; set; }
        public int Doc { get; set; }
        public string Op { get; set; }
        public List<AiCellWrite> Writes { get; set; }
    }

    public sealed class AiFlashRequest
    {
        public int Seq { get; set; }
        public int Doc { get; set; }
        public int Row { get; set; }
        public string Key { get; set; }
    }

    public sealed class AiOpsRequest
    {
        public int Seq { get; set; }
        public int Current { get; set; }
        public List<int> DocIds { get; set; }
        public string Code { get; set; }
        public string Name { get; set; }
        public string CashCode { get; set; }
        public string CashName { get; set; }
        public string Folder { get; set; }
    }

    public sealed class AiNameRequest
    {
        public int Seq { get; set; }
        public List<int> DocIds { get; set; }
        public string Name { get; set; }
    }

    // ----- the launcher's working set -----

    // What the desktop launcher (AiAccountingHubForm / AiPurchaseHubForm) held in
    // its fields: the chosen file, the cached parse of it, whether the last test
    // is still valid, the status box text and the two toggles. One per lane per
    // workspace (browser tab).
    public sealed class AiLaneSession<TBatch> where TBatch : class
    {
        public UploadedFile File;            // txtFile
        public TBatch Batch;                 // _batch
        public string ParsedPath;            // _parsedPath
        public bool Tested;                  // _tested
        public string Status = AiLaneText.InitialStatus;   // txtStatus
        public bool Quantities = true;       // chkQuantities (designer: Checked); the sales lane starts it off (2026-12-07, AiSalesLane.Session)
        public bool AccDate;                 // chkAccDate (designer: Unchecked)
        public int Seq;                      // bumps on every fresh parse, so a stale editor can't write into a new batch

        // „Счетоводство Плюс - Чуждестранни разходи" (web, 2026-11-16; renamed
        // 2026-12-03) and, since 2026-12-15, „Разходи" — the two choices under
        // „Вид Доставчик" (formerly «Количествени сметки»), each with the payable's
        // code („Дефиниране на подсметка"; the columns are the foreign export's,
        // on the ordinary one the quantities are col S and the amount col Y):
        //   false = „Доставчик - количество (PV)" (formerly «Количество»): the
        //           quantities (col T), as on every lane, and — since
        //           2026-12-06 — on a document not in EUR its amount in that
        //           currency (col Z) with QuantityMarker on the payable (a EUR
        //           document: PN, empty slot);
        //   true  = „Доставчик неколичествен - валута (PN)" (formerly «Валутни
        //           операции»): the amounts in the invoice currency (col Z), with
        //           CurrencyMarker on the payable; no quantities.
        // Back to the first with every new file: booking in a currency is
        // always switched on by hand. The codes the user typed are kept for the
        // tab (the foreign page resets the tab when it is left).
        //
        // „Счетоводство Плюс - Приходи" (2026-12-06 as „Клиент във валута"
        // under «Количествени сметки»; since 2026-12-07 „Вид Клиент", on its
        // own — the accountant's „Настройки клиенти"): CurrencyMode = „Вид
        // Клиент" on (off again with every new file); NonQuantityMode = its
        // choice — false „Клиент - количество (AV)" with CurrencyMarker, true
        // „Клиент неколичествен - валута (AN)" with NonQuantityMarker, each the
        // receivable's code; its session starts them at AV and AN
        // (AiSalesCurrency). The choice and the codes are kept for the tab.
        public bool CurrencyMode;
        public string CurrencyMarker = DefaultCurrencyMarker;
        public const string DefaultCurrencyMarker = "PN";
        public string QuantityMarker = DefaultQuantityMarker;
        public const string DefaultQuantityMarker = "PV";
        public bool NonQuantityMode;
        public string NonQuantityMarker;

        // Picking a file (btnBrowse_Click): the cached parse is invalid and every
        // action below Провери locks again.
        public void SelectFile(UploadedFile up)
        {
            File = up;
            Batch = null;
            ParsedPath = null;
            Tested = false;
            Status = AiLaneText.FileChosen;
            CurrencyMode = false;
        }

        public string FileName => File?.FileName;
    }

    // Test hooks are mapped only when the host runs in Development (dev-run.ps1);
    // the container runs Production (docker-compose.yml).
    public static class AiDev
    {
        public static bool Enabled(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app)
        {
            var env = app.ServiceProvider.GetService(typeof(Microsoft.AspNetCore.Hosting.IWebHostEnvironment))
                      as Microsoft.AspNetCore.Hosting.IWebHostEnvironment;
            return env != null && string.Equals(env.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);
        }
    }

    // „Дефиниране на подсметка" (2026-12-03): the codes Счетоводство Плюс knows
    // for a партида — A (активна) or P (пасивна) and a letter A–Z, or *A / *B
    // (активно-пасивна). Their meanings are the page's ⓘ list (client:
    // modules/ai/lanes/AccountCodes.tsx). The payable's code on „Чуждестранни
    // разходи" and (since 2026-12-15) „Разходи", the receivable's on „Приходи"
    // (since 2026-12-06).
    public static class AiAccountCodes
    {
        public const int MaxLength = 20;

        // The code as the file will carry it: trimmed, upper case, no "|".
        public static string Clean(string raw)
        {
            string m = (raw ?? "").Replace("|", "").Trim().ToUpperInvariant();
            return m.Length > MaxLength ? m.Substring(0, MaxLength) : m;
        }

        public static bool IsKnown(string code)
        {
            if (code == null || code.Length != 2) return false;
            char a = code[0], b = code[1];
            if (a == '*') return b == 'A' || b == 'B';
            return (a == 'A' || a == 'P') && b >= 'A' && b <= 'Z';
        }
    }

    public static class AiLaneText
    {
        public const string InitialStatus = "Изберете файл и натиснете «Провери».";
        public const string FileChosen = "Файл избран. Натиснете «Провери».";
        public const string TestFailed = "Проверката не успя.";
        public const string AccDateChanged = "Настройката за счетоводната дата е променена. Натиснете «Провери» отново.";
        public const string CurrencyChanged = "Изборът при „Вид Доставчик“ е променен. Натиснете «Провери» отново.";
        public const string ClientCurrencyChanged = "„Вид Клиент“ е включен или изключен. Натиснете «Провери» отново.";
        public const string ChooseFile = "Първо изберете валиден файл.";
        public const string EditHint = "✎ редактирайте в клетка · Ctrl+V в маркирани клетки · двоен десен бутон = попълни колоната";
        public const string StaleBatch = "Файлът е презареден след отварянето на този прозорец. Затворете го и го отворете отново.";
        public const string NotTested = "Първо натиснете «Провери».";

        // Web, 2026-12-03 — numbers that came with Greek letters (GreekLetters):
        // one line in the check's result for the whole file, not one per document.
        public static string GreekNumbers(string what, int count, string one, string many,
                                          string original, string latin, string where)
        {
            return "Гръцки букви в " + what + ": " + count + " " + (count == 1 ? one : many)
                 + " — заменени с латински (напр. " + original + " → " + latin + "), защото файлът за импорт "
                 + "(Windows-1251) не може да ги съдържа. " + where + " номерата са оцветени в синьо.";
        }

        // ...and after an edit that typed or pasted them.
        public static string GreekEdited(string original, string latin)
        {
            return "Гръцките букви в № на документа са заменени с латински: " + original + " → " + latin + ".";
        }
    }

    // ----- grid DTO helpers -----

    public static class AiGrid
    {
        public const string TxtMime = "text/plain; charset=windows-1251";

        public static GridColumnDto Col(string key, string header, string align = "left", bool readOnly = true, string toolTip = null)
        {
            return new GridColumnDto
            {
                Key = key,
                Header = header,
                Kind = "text",
                Align = align,
                ReadOnly = readOnly,
                ToolTip = toolTip,
            };
        }

        // Detail-grid column key of a source column index.
        public static string CellKey(int src)
        {
            return "c" + src.ToString(CultureInfo.InvariantCulture);
        }

        public static bool TryCellSrc(string key, out int src)
        {
            src = -1;
            if (string.IsNullOrEmpty(key) || key.Length < 2 || key[0] != 'c') return false;
            return int.TryParse(key.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out src);
        }

        // The search box filters on what the user sees: every visible value.
        public static string Blob(Dictionary<string, object> values)
        {
            var sb = new StringBuilder();
            foreach (var v in values.Values)
            {
                var s = v as string;
                if (string.IsNullOrEmpty(s)) continue;
                sb.Append(s.ToLowerInvariant()).Append('\u0001');
            }
            return sb.ToString();
        }

        // Web, 2026-12-03: a number whose Greek letters were put in Latin
        // (GreekLetters) — the value as the file had it, for the cell's tooltip,
        // and the blue tint unless the cell already carries one (a problem's
        // colour comes first).
        public static void MarkGreek(GridRowDto row, string key, string original)
        {
            if (original == null) return;
            if (row.X == null) row.X = new Dictionary<string, object>();
            var map = row.X.TryGetValue("greek", out var m) ? m as Dictionary<string, string> : null;
            if (map == null) row.X["greek"] = map = new Dictionary<string, string>();
            map[key] = original;

            if (row.Inv != null && row.Inv.Contains(key)) return;
            if (row.CellTint == null) row.CellTint = new Dictionary<string, string>();
            if (!row.CellTint.ContainsKey(key)) row.CellTint[key] = "greek";
        }

        public static double? Num(decimal? d)
        {
            return d.HasValue ? (double?)(double)d.Value : null;
        }

        public static double? Num(string s)
        {
            double d;
            if (string.IsNullOrWhiteSpace(s)) return null;
            return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : (double?)null;
        }

        public static object File(string fileName, string mime, byte[] bytes)
        {
            return new { fileName, mime, base64 = Convert.ToBase64String(bytes) };
        }

        // Document ids on the wire are 1-based positions in Batch.Documents
        // (documents are never added or removed after the parse).
        public static List<int> Positions(IEnumerable<int> ids, int count)
        {
            var list = new List<int>();
            if (ids == null) return list;
            var seen = new HashSet<int>();
            foreach (var id in ids)
            {
                int pos = id - 1;
                if (pos < 0 || pos >= count || !seen.Add(pos)) continue;
                list.Add(pos);
            }
            return list;
        }

        // The desktop's SaveFileDialog suggestion: the source file's base name.
        public static string BaseName(string fileName, string fallback)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return fallback;
            string b = Path.GetFileNameWithoutExtension(fileName);
            return string.IsNullOrWhiteSpace(b) ? fallback : b;
        }

        // The two halves a splitter wrote next to the uploaded copy, as downloads.
        public static object SplitFile(string path, int docs)
        {
            return new
            {
                fileName = Path.GetFileName(path),
                mime = XlsxWriter.Mime,
                base64 = Convert.ToBase64String(System.IO.File.ReadAllBytes(path)),
                docs,
            };
        }
    }
}
