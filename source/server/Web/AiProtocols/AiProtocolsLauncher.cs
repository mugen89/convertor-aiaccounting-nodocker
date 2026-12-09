using System;
using System.IO;
using System.Linq;
using System.Text;
using SchetiSalesConvertor.AiAccounting;
using SchetiSalesConvertor.AiAccounting.Protocols;
using SchetiSalesConvertor.DB;
using SchetiSalesConvertor.Web.AiCommon;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.AiProtocols
{
    // The launcher (desktop AiProtocolHubForm) as endpoints. Every method body
    // is the matching form handler, in the same order, with the same message
    // texts; a MessageBox became a notice, the status text box became
    // AiProtocolWork.Status and SetActions() became Actions().
    internal static class AiProtocolsLauncher
    {
        public const string Caption = "Счетоводство Плюс - Протоколи";   // AI Accounting in the interface's words

        // ===== what the page shows =====

        public static object Work(AiProtocolWork w)
        {
            bool parsed = w.Tested && w.Batch != null && w.Batch.Rows.Count > 0;
            object counts = null;
            if (parsed)
            {
                int included = w.Batch.IncludedCount;
                int issues = w.Batch.IssueRowCount;
                counts = new
                {
                    rows = w.Batch.Rows.Count,
                    regular = included - issues,       // BuildSummary's „редовни"
                    issues,
                    warnings = w.Batch.WarningRowCount,
                    excluded = w.Batch.Rows.Count - included,
                };
            }
            return new
            {
                fileName = w.File?.FileName,
                status = w.Status,
                tested = w.Tested,
                // SetActions(): Провери → Преглед after any successful parse;
                // Конвертирай only clean.
                canFix = parsed,
                canConvert = parsed && !w.Batch.HasIssues && w.Batch.IncludedCount > 0,
                canLedger = parsed,
                client = new { read = w.ClientRead, eik = w.FileEik, name = w.FileClientName },
                counts,
            };
        }

        // The launcher opened: LoadSettings(AiProtocolSettingsStore.Load()) —
        // the lazy CREATE TABLE IF NOT EXISTS happens inside Load(). A visitor
        // without an account gets theirs from memory (AiProtocolSettingsSource).
        public static object State(Workspace ws)
        {
            var w = AiProtocolWork.Of(ws);
            var settings = AiProtocolSettingsSource.Load(ws.GuestId);
            return new
            {
                settings = AiProtocolSettingsMap.ToDto(settings),
                work = Work(w),
                options = Options(),
            };
        }

        public static object Options()
        {
            return new
            {
                pokCells = AiProtocolValidator.PokCellKeys.ToList(),
                prodCells = AiProtocolValidator.ProdCellKeys.ToList(),
                nameMaxLength = AiProtocolOperationRule.NameMaxLength,
            };
        }

        // btnBrowse_Click — a new file drops the batch, the client hint and the
        // test; nothing is read until Провери.
        public static object SelectFile(Workspace ws, UploadedFile file)
        {
            var w = AiProtocolWork.Of(ws);
            w.File = file;
            w.Batch = null;
            w.ParsedToken = null;
            w.FileEik = w.FileClientName = null;
            w.ClientRead = false;
            w.Tested = false;
            w.Status = "Файл избран. Натиснете «Провери».";
            ws.Rows.Retain(null);
            return Work(w);
        }

        // EnsureParsed — re-reading the file would discard every fix made in the
        // review, so an unchanged file keeps the batch already in memory.
        private static AiProtocolBatch EnsureParsed(AiProtocolWork w, ref AiProtocolSettings s, out bool justParsed)
        {
            justParsed = false;
            if (w.File == null || !File.Exists(w.File.Path))
            {
                RequestNotices.Info(Caption, "Първо изберете валиден файл.");
                return null;
            }
            if (w.Batch != null && string.Equals(w.ParsedToken, w.File.Token, StringComparison.Ordinal))
                return w.Batch;

            try
            {
                w.Batch = AiProtocolParser.Parse(w.File.Path);
                w.ParsedToken = w.File.Token;
                justParsed = true;
                ApplyClientFromFile(w, w.Batch, ref s);
            }
            catch (Exception ex)
            {
                w.Batch = null;
                w.ParsedToken = null;
                RequestNotices.Warning("Грешка", "Файлът не можа да бъде прочетен:\n\n" + ex.Message);
                return null;
            }
            return w.Batch;
        }

        // ApplyClientFromFile — the file names its client: the ЕИК replaces the
        // field (the browser updates it from `bulstat` in the answer), the name
        // goes into the hint beside it.
        private static void ApplyClientFromFile(AiProtocolWork w, AiProtocolBatch batch, ref AiProtocolSettings s)
        {
            w.FileEik = batch?.ClientEik;
            w.FileClientName = batch?.ClientName;
            w.ClientRead = true;
            if (w.FileEik != null) s.Bulstat = w.FileEik;
        }

        // btnTest_Click
        public static object Test(Workspace ws, AiProtocolSettings s)
        {
            var w = AiProtocolWork.Of(ws);
            w.Tested = false;

            bool justParsed;
            var batch = EnsureParsed(w, ref s, out justParsed);
            if (batch == null)
            {
                w.Status = "Проверката не успя.";
                return new { work = Work(w), bulstat = (string)null };
            }

            AiProtocolValidator.Validate(batch, s);
            w.Tested = true;
            w.Status = BuildSummary(batch, s);
            return new { work = Work(w), bulstat = justParsed && w.FileEik != null ? w.FileEik : null };
        }

        // SettingChanged — the settings that feed validation (сч. дата, к.9,
        // numbering) take effect at once, but only on a tested batch.
        public static object Revalidate(Workspace ws, AiProtocolSettings s)
        {
            var w = AiProtocolWork.Of(ws);
            if (w.Tested && w.Batch != null)
            {
                AiProtocolValidator.Validate(w.Batch, s);
                w.Status = BuildSummary(w.Batch, s);
            }
            return Work(w);
        }

        // The review window closed (btnFix_Click after ShowDialog).
        public static object AfterReview(Workspace ws, AiProtocolSettings s)
        {
            var w = AiProtocolWork.Of(ws);
            if (w.Batch != null)
            {
                AiProtocolValidator.Validate(w.Batch, s);
                w.Status = BuildSummary(w.Batch, s);
            }
            return Work(w);
        }

        // btnConvert_Click
        public static object Convert(Workspace ws, AiProtocolSettings s)
        {
            var w = AiProtocolWork.Of(ws);
            if (w.Batch == null) return new { work = Work(w) };

            AiProtocolValidator.Validate(w.Batch, s);
            w.Status = BuildSummary(w.Batch, s);

            if (w.Batch.HasIssues)
            {
                RequestNotices.Warning(Caption, "Има редове с проблеми. Поправете ги или ги изключете в «Преглед / Поправи».");
                return new { work = Work(w) };
            }

            string bulstat = CoreParser.ExtractDigits(s.Bulstat);
            if (bulstat.Length != 9 && bulstat.Length != 13)
            {
                RequestNotices.Info(Caption, "Въведете ЕИК на клиента (9 или 13 цифри).");
                return new { work = Work(w), focusBulstat = true };
            }
            if (AiAccParse.Norm(s.TaxDebitAccount) == null || AiAccParse.Norm(s.TaxCreditAccount) == null)
            {
                RequestNotices.Info(Caption, "Попълнете сметките Дт / Кт.");
                return new { work = Work(w), expandSettings = true };
            }

            int written;
            string content = AiProtocolOutput.Generate(w.Batch, s, out written);
            if (written == 0)
            {
                RequestNotices.Info(Caption, "Няма протоколи за запис.");
                return new { work = Work(w) };
            }

            AiProtocolSettingsSource.Save(ws.GuestId, s);   // a converted file proves the settings

            string fileName = Formats.DownloadName(SuggestName(w), "protocols_protokoli.txt", ".txt");
            w.Status = BuildSummary(w.Batch, s) + "\n"
                     + "→ Записани " + written + " протокола (" + (s.V3 ? "V3.0" : "V2.0") + ").";

            // Advance „Последен използван №" only on a yes (asked by the browser
            // after the download): a file that is then not imported would
            // otherwise burn the block.
            object ask = null;
            if (s.Sequential)
            {
                string lastWritten = LastOutputNo(w.Batch, s);
                if (lastWritten != null)
                    ask = new
                    {
                        lastWritten,
                        text = "Да запиша ли " + lastWritten + " като последен използван № протокол?\n\n"
                             + "Следващият файл ще започне от "
                             + AiProtocolValidator.FormatNo(long.Parse(lastWritten) + 1) + ".",
                    };
            }

            return new
            {
                work = Work(w),
                written,
                file = new
                {
                    fileName,
                    mime = "text/plain",
                    base64 = System.Convert.ToBase64String(Formats.Cp1251.GetBytes(content)),
                },
                askLastNo = ask,
            };
        }

        // The „yes" to the question above: the field takes the number WITHOUT a
        // re-validation (the batch keeps the numbers it was written with), the
        // settings are saved and the test is reset, so the same batch cannot be
        // renumbered by accident.
        public static object AcceptLastNo(Workspace ws, AiProtocolSettingsDto dto, string lastWritten)
        {
            var w = AiProtocolWork.Of(ws);
            string padded = AiProtocolSettingsMap.PadLastNo(lastWritten);
            if (padded.Length == 0) throw new ApiException("Невалиден номер.");
            dto.LastProtocolNo = padded;
            AiProtocolSettingsSource.Save(ws.GuestId, AiProtocolSettingsMap.Read(dto));
            w.Tested = false;
            w.Status += "\n→ Последен използван №: " + padded + ". Натиснете «Провери» за нов файл.";
            return new { work = Work(w), lastProtocolNo = padded };
        }

        private static string LastOutputNo(AiProtocolBatch batch, AiProtocolSettings s)
        {
            var rows = AiProtocolValidator.OutputOrder(batch, s);
            return rows.Count == 0 ? null : rows[rows.Count - 1].OutputNo;
        }

        // PreviewSettings — each ledger button re-validates with the settings on
        // screen first, so the preview follows a changed № / сч. дата.
        public static AiProtocolBatch ForPreview(Workspace ws, AiProtocolSettings s)
        {
            var w = AiProtocolWork.Of(ws);
            if (w.Batch == null) throw new ApiException("Първо заредете и проверете файл.", Caption);
            AiProtocolValidator.Validate(w.Batch, s);
            w.Status = BuildSummary(w.Batch, s);
            return w.Batch;
        }

        // guestId: the visitor of this request, or null for a signed-in user.
        public static void SaveSettings(string guestId, AiProtocolSettings s)
        {
            AiProtocolSettingsSource.Save(guestId, s);
        }

        // SuggestName
        private static string SuggestName(AiProtocolWork w)
        {
            string baseName = w.File == null || string.IsNullOrWhiteSpace(w.File.FileName)
                ? "protocols"
                : Path.GetFileNameWithoutExtension(w.File.FileName);
            return baseName + "_protokoli.txt";
        }

        // BuildSummary — verbatim, AppendLine → "\n".
        public static string BuildSummary(AiProtocolBatch batch, AiProtocolSettings s)
        {
            int included = batch.IncludedCount;
            int excluded = batch.Rows.Count - included;
            int issues = batch.IssueRowCount;
            int warnings = batch.WarningRowCount;
            int grossed = 0, noEik = 0;
            foreach (var r in batch.Rows)
            {
                if (!r.Included) continue;
                if (r.Pok9Grossed) grossed++;
                if (r.Identifier == null) noEik++;
            }

            var L = batch.Layout;
            var sb = new StringBuilder();
            Line(sb, "Лист: " + batch.SheetName + "   —   клетки покупки: колона "
                + AiProtocolLayout.ColumnLetter(L.ColPokCells) + " (" + L.PokAmounts.Count + " колони със стойности), "
                + "продажби: колона " + AiProtocolLayout.ColumnLetter(L.ColProdCells)
                + " (" + L.ProdAmounts.Count + ")");
            if (L.ColEik < 0)
                Line(sb, "Във файла няма колона „ЕИК“ — използва се „VAT Number“; липсващите се въвеждат в прегледа.");
            Line(sb, "Протоколи: " + batch.Rows.Count
                + (excluded > 0 ? "  (изключени: " + excluded + ")" : "")
                + "   —   редовни: " + (included - issues) + ",  с проблеми: " + issues
                + ",  с предупреждения: " + warnings);
            if (noEik > 0) Line(sb, "Без ЕИК / ДДС №: " + noEik);
            if (grossed > 0) Line(sb, "к.9 (без ДК) увеличена с ДДС: " + grossed);
            string greek = GreekLine(batch);
            if (greek != null) Line(sb, greek);

            var order = AiProtocolValidator.OutputOrder(batch, s);
            if (s.Sequential && order.Count > 0)
                Line(sb, "Номера: " + order[0].OutputNo + " – " + order[order.Count - 1].OutputNo
                    + (s.NumberByDate ? " (по дата на протокола)" : " (по реда във файла)")
                    + " — колона E не се използва.");

            if (issues > 0)
                Line(sb, "Натиснете «Преглед / Поправи», за да поправите или изключите проблемните редове.");
            else if (included > 0)
                Line(sb, "Няма блокиращи проблеми — готови за конвертиране.");
            return sb.ToString();
        }

        // Web, 2026-12-03 — the included rows whose invoice or protocol № came
        // with Greek letters, in one line (null when there are none).
        private static string GreekLine(AiProtocolBatch batch)
        {
            int n = 0;
            AiProtocolRow first = null;
            foreach (var r in batch.Rows)
            {
                if (!r.Included || (r.InvoiceNoGreek == null && r.ProtocolNoGreek == null)) continue;
                n++;
                if (first == null) first = r;
            }
            if (n == 0) return null;
            bool invoice = first.InvoiceNoGreek != null;
            return AiLaneText.GreekNumbers("№ на фактура / протокол", n, "ред", "реда",
                AiAccParse.Norm(invoice ? first.InvoiceNoGreek : first.ProtocolNoGreek),
                AiAccParse.Norm(invoice ? first.InvoiceNo : first.ProtocolNo), "В «Преглед / Поправи»");
        }

        private static void Line(StringBuilder sb, string text)
        {
            sb.Append(text).Append('\n');
        }
    }
}
