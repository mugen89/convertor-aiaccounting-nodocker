using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.AiAccounting.Microinvest;
using SchetiSalesConvertor.Web.Grid;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiMicroinvest
{
    // What the launcher window held (MicroinvestHubForm's fields and the state
    // of its controls). Kept in the workspace bag so a reload shows the same
    // preview — and, more importantly, keeps the SAME ConversionResult: the
    // „Основание" overrides live on its cached OperationRow instances.
    internal sealed class MicroWork
    {
        public const string Key = "micro.work";

        public UploadedFile File;                          // txtFile
        public List<string> Sheets = new List<string>();   // cboSheet.Items
        public int SheetIndex = -1;                        // cboSheet.SelectedIndex
        public string Target = "";                         // txtTarget (a download name here)
        public string AutoTarget;                          // the name the last file suggested

        public ConversionResult Result;                    // _result
        public string ParsedToken;                         // _parsedPath
        public int ParsedSheet = -1;                       // _parsedSheet
        public bool Previewed;                             // the grid shows _result
        public bool ConvertEnabled;                        // btnConvert.Enabled

        public string Status = "Изберете файл и натиснете «Провери».";

        public static MicroWork Of(Workspace ws) => ws.GetOrAdd(Key, () => new MicroWork());
    }

    // MicroinvestHubForm as endpoints — each method is the matching handler, in
    // the same order and with the same texts. MessageBoxes became notices; the
    // Yes/No on an empty „Основание" is asked by the browser before the call.
    internal static class MicroinvestLauncher
    {
        public const string Caption = "Microinvest Разходи";   // the lane's name in the interface (2026-11-17)
        public const string XlsMime = "application/vnd.ms-excel";

        // ===== state =====

        public static object State(Workspace ws, bool withRows = true)
        {
            var w = MicroWork.Of(ws);
            return new
            {
                fileName = w.File?.FileName,
                sheets = w.Sheets,
                sheetIndex = w.SheetIndex,
                target = w.Target,
                status = w.Status,
                convertEnabled = w.ConvertEnabled,
                columns = Columns(w),
                rows = withRows ? Rows(ws, w) : null,
            };
        }

        // ===== file selection (btnBrowse_Click) =====

        public static object SelectFile(Workspace ws, UploadedFile file)
        {
            var w = MicroWork.Of(ws);
            w.File = file;
            ResetParse(ws, w);
            LoadSheets(w, file.Path);

            // The desktop filled the target only while it was empty. The web
            // field is a download name, so it also follows a new file as long
            // as the user has not typed their own.
            string suggested = Path.GetFileNameWithoutExtension(file.FileName ?? "file") + "_Microinvest.xls";
            if (w.Target.Trim().Length == 0 || w.Target == w.AutoTarget)
                w.Target = suggested;
            w.AutoTarget = suggested;

            w.Status = "Файл избран. Натиснете «Провери».";
            return State(ws);
        }

        private static void LoadSheets(MicroWork w, string path)
        {
            w.Sheets = new List<string>();
            w.SheetIndex = -1;
            try
            {
                foreach (string sheet in SourceWorkbookReader.ListSheets(path))
                    w.Sheets.Add(sheet);
                if (w.Sheets.Count > 0) w.SheetIndex = 0;
            }
            catch (Exception ex)
            {
                RequestNotices.Warning("Грешка", "Файлът не можа да бъде отворен:\n\n" + ex.Message);
            }
        }

        // cboSheet_SelectedIndexChanged
        public static object SelectSheet(Workspace ws, int index)
        {
            var w = MicroWork.Of(ws);
            if (index < -1 || index >= w.Sheets.Count) index = w.Sheets.Count > 0 ? 0 : -1;
            w.SheetIndex = index;
            if (w.Result != null && index != w.ParsedSheet)
            {
                ResetParse(ws, w);
                w.Status = "Работният лист е сменен. Натиснете «Провери» отново.";
            }
            return State(ws);
        }

        public static void SetTarget(Workspace ws, string target)
        {
            if (target != null) MicroWork.Of(ws).Target = target;
        }

        // ResetParse
        private static void ResetParse(Workspace ws, MicroWork w)
        {
            w.Result = null;
            w.ParsedToken = null;
            w.ParsedSheet = -1;
            w.ConvertEnabled = false;
            w.Previewed = false;
            ws.Rows.Retain(null);
        }

        // EnsureParsed — an unchanged (file, sheet) returns the cached result, so
        // the „Основание" edits survive a second Провери.
        private static ConversionResult EnsureParsed(Workspace ws, MicroWork w)
        {
            if (w.File == null || !File.Exists(w.File.Path))
            {
                RequestNotices.Info(Caption, "Първо изберете валиден файл.");
                return null;
            }

            int sheet = Math.Max(w.SheetIndex, 0);
            if (w.Result != null && sheet == w.ParsedSheet && string.Equals(w.ParsedToken, w.File.Token, StringComparison.Ordinal))
                return w.Result;

            try
            {
                w.Result = Converter.Convert(w.File.Path, sheet);
                w.ParsedToken = w.File.Token;
                w.ParsedSheet = sheet;
            }
            catch (Exception ex)
            {
                ResetParse(ws, w);
                RequestNotices.Warning("Грешка", "Файлът не можа да бъде прочетен:\n\n" + ex.Message);
                return null;
            }
            return w.Result;
        }

        // ===== btnTest_Click =====

        public static object Test(Workspace ws)
        {
            var w = MicroWork.Of(ws);
            var result = EnsureParsed(ws, w);
            if (result == null)
            {
                w.Status = "Проверката не успя.";
                return State(ws);
            }

            w.Previewed = true;                       // ShowPreview(result)
            w.Status = BuildSummary(result);
            w.ConvertEnabled = result.HasExportableInvoices;

            if (result.InvalidInvoices.Count > 0)
                RequestNotices.Warning("Невалидни документи", Lf(result.BuildErrorLog()));
            return State(ws);
        }

        // ===== per-row „Основание" (btnSetReason_Click) =====

        public static object SetReason(Workspace ws, List<int> rowIds, string value)
        {
            var w = MicroWork.Of(ws);
            var live = LiveRows(w);
            var wanted = new HashSet<int>(rowIds ?? new List<int>());
            var rows = live.Where(op => wanted.Contains(ws.Rows.IdOf(op))).ToList();   // grid order

            if (rows.Count == 0)
            {
                RequestNotices.Info("Основание", "Изберете поне един ред в прегледа.");
                return new { rows = (object)null, status = w.Status };
            }

            string v = (value ?? "").Trim();
            foreach (var op in rows) op.Reason = v;

            w.Status = (w.Result != null ? BuildSummary(w.Result) : string.Empty) + "\n"
                     + "→ «Основание» променено за " + rows.Count + (rows.Count == 1 ? " ред." : " реда.");

            var byId = new HashSet<OperationRow>(rows);
            return new
            {
                rows = Rows(ws, w).Where(r => byId.Contains(ws.Rows.Find<OperationRow>(r.Id))).ToList(),
                status = w.Status,
            };
        }

        // ===== btnConvert_Click =====

        public static object Convert(Workspace ws, string target)
        {
            var w = MicroWork.Of(ws);
            if (target != null) w.Target = target;

            var result = EnsureParsed(ws, w);
            if (result == null) return new { state = State(ws) };

            if (!result.HasExportableInvoices)
            {
                RequestNotices.Info(Caption, "Няма валидни документи за експортиране.");
                return new { state = State(ws) };
            }

            string name = EnsureXlsExtension((w.Target ?? "").Trim());
            if (name.Length == 0)
            {
                RequestNotices.Info(Caption, "Посочете къде да бъде записан резултатът.");
                return new { state = State(ws) };
            }
            name = Formats.DownloadName(name, "Microinvest.xls", ".xls");
            w.Target = name;

            // The engine's own BIFF8 writer, which writes to a path — through a
            // private temp file, never re-implemented.
            byte[] bytes;
            string tmp = Path.Combine(Path.GetTempPath(), "scheti-micro-" + Guid.NewGuid().ToString("N") + ".xls");
            try
            {
                MicroinvestWorkbookWriter.Write(result, tmp);
                bytes = File.ReadAllBytes(tmp);
            }
            catch (Exception ex)
            {
                RequestNotices.Warning("Грешка", "Записът не успя:\n\n" + ex.Message);
                return new { state = State(ws) };
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }

            w.Status = BuildSummary(result) + "\n" + "→ Записан файл: " + name;
            RequestNotices.Info("Готово",
                "Експортирани " + result.ValidInvoices.Count + " документа (" +
                result.OutputRowCount + " реда).\n\n" + name);

            return new
            {
                state = State(ws, withRows: false),
                file = new { fileName = name, mime = XlsMime, base64 = System.Convert.ToBase64String(bytes) },
            };
        }

        // Microinvest Делта Pro imports BIFF8 only — never let this become .xlsx.
        private static string EnsureXlsExtension(string path)
        {
            if (path.Length == 0) return path;
            string extension = Path.GetExtension(path);
            return extension.Equals(".xls", StringComparison.OrdinalIgnoreCase)
                ? path
                : Path.ChangeExtension(path, ".xls");
        }

        // ===== the preview grid (ShowPreview) =====

        // The OperationRow instances the writer will emit, in grid order —
        // ToOperationRows() is cached, so these ARE the file's lines.
        private static List<OperationRow> LiveRows(MicroWork w)
        {
            var list = new List<OperationRow>();
            if (!w.Previewed || w.Result == null) return list;
            foreach (var invoice in w.Result.ValidInvoices)
                foreach (var op in invoice.ToOperationRows())
                    list.Add(op);
            return list;
        }

        private static List<GridColumnDto> Columns(MicroWork w)
        {
            var cols = new List<GridColumnDto>();
            if (!w.Previewed || w.Result == null) return cols;

            var headers = OutputLayout.BuildSettings(0).Where(s => s.IsTitle).ToList();
            var widths = new int[headers.Count + 1];
            widths[0] = TextWidth("Документ");
            for (int i = 0; i < headers.Count; i++)
                widths[i + 1] = TextWidth(headers[i].FieldValue + "  " + headers[i].TitleView);

            // AutoSizeColumnsMode.AllCells — every column as wide as its content.
            foreach (var invoice in w.Result.ValidInvoices)
            {
                widths[0] = Math.Max(widths[0], TextWidth(invoice.SourceId.ToString()));
                foreach (var op in invoice.ToOperationRows())
                {
                    var cells = op.ToCells();
                    for (int i = 0; i < cells.Length && i < headers.Count; i++)
                        widths[i + 1] = Math.Max(widths[i + 1], TextWidth(cells[i]));
                }
            }

            cols.Add(new GridColumnDto { Key = "doc", Header = "Документ", Kind = "text", Align = "right", ReadOnly = true, Width = widths[0] });
            for (int i = 0; i < headers.Count; i++)
            {
                cols.Add(new GridColumnDto
                {
                    Key = headers[i].FieldValue,
                    Header = headers[i].FieldValue + "  " + headers[i].TitleView,
                    ToolTip = headers[i].FieldValue + " — " + headers[i].TitleView,
                    Kind = "text",
                    Align = "left",
                    ReadOnly = true,
                    Width = widths[i + 1],
                });
            }
            return cols;
        }

        private static int TextWidth(string s)
        {
            int n = string.IsNullOrEmpty(s) ? 0 : s.Length;
            return Math.Max(56, Math.Min(420, (int)Math.Round(n * 7.1 + 22)));
        }

        private static List<GridRowDto> Rows(Workspace ws, MicroWork w)
        {
            var list = new List<GridRowDto>();
            var live = new List<object>();
            if (!w.Previewed || w.Result == null)
            {
                ws.Rows.Retain(live);
                return list;
            }

            var headers = OutputLayout.BuildSettings(0).Where(s => s.IsTitle).ToList();
            foreach (var invoice in w.Result.ValidInvoices)
            {
                foreach (var operation in invoice.ToOperationRows())
                {
                    live.Add(operation);
                    var cells = operation.ToCells();
                    var dto = new GridRowDto
                    {
                        Id = ws.Rows.IdOf(operation),
                        V = new Dictionary<string, object> { { "doc", invoice.SourceId.ToString() } },
                        K = new Dictionary<string, double?> { { "doc", invoice.SourceId } },
                    };
                    for (int i = 0; i < cells.Length && i < headers.Count; i++)
                        dto.V[headers[i].FieldValue] = cells[i] ?? "";
                    dto.S = string.Join("\u0001", cells).ToLowerInvariant();
                    list.Add(dto);
                }
            }
            ws.Rows.Retain(live);
            return list;
        }

        // ===== the log (BuildSummary) =====

        public static string BuildSummary(ConversionResult result)
        {
            var sb = new StringBuilder();
            Line(sb, "Работен лист:          " + result.SheetName);
            Line(sb, "Прочетени редове:      " + result.ParsedRows.Count);
            Line(sb, "Пропуснати редове:     " + result.SkippedRows.Count);
            Line(sb, "Разпознати документи:  " + result.AllInvoices.Count);
            Line(sb, "  валидни:             " + result.ValidInvoices.Count);
            Line(sb, "  невалидни:           " + result.InvalidInvoices.Count);
            Line(sb, "Редове за експорт:     " + result.OutputRowCount);

            var byType = result.ValidInvoices
                .GroupBy(i => EnumMapper.ToMicroinvestDocType(i.EnumDoc))
                .OrderBy(g => g.Key);
            foreach (var group in byType)
                Line(sb, "  " + group.Key.PadRight(6) + " " + group.Count());

            if (result.InvalidInvoices.Count > 0)
            {
                Line(sb, "");
                Line(sb, Lf(result.BuildErrorLog()));
            }

            if (result.SkippedRows.Count > 0)
            {
                Line(sb, "");
                Line(sb, "Пропуснати редове (заглавия, празни, невалидни):");
                foreach (var skipped in result.SkippedRows)
                    Line(sb, "  ред " + skipped.RowNumber.ToString().PadLeft(4) + ": " + skipped.Reason);
            }

            return sb.ToString();
        }

        private static void Line(StringBuilder sb, string text) => sb.Append(text).Append('\n');

        private static string Lf(string s) => (s ?? "").Replace("\r\n", "\n");
    }
}
