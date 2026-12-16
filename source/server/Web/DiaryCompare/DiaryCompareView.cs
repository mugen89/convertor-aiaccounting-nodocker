using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SchetiSalesConvertor.Web.Diaries
{
    using global::DiaryCompare.Core;
    using global::DiaryCompare.Core.Comparison;
    using global::DiaryCompare.Core.Model;
    using global::DiaryCompare.Core.Parsing;

    // What the browser shows, built from the session — the web counterpart of the
    // standalone app's controls being filled (MainForm.OnFilesChanged / ShowResult /
    // UpdateKpis, FileListPanel, DetailView, GettingStartedPanel). Texts are the
    // desktop's, character for character; numbers travel as numbers and the
    // browser formats them the way .NET formats "N2" for bg-BG.
    public static class DiaryCompareView
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ===================================================================== state (files, period, start screen)

        public static object State(DcSession s, string status = null)
        {
            var napOk = s.Nap.Where(f => f.IsOk).ToList();
            var accOk = s.Acc.Where(f => f.IsOk).ToList();
            int napRows = DcSession.Records(s.Nap).Count;
            int accRows = DcSession.Records(s.Acc).Count;
            var log = ImportLog(s);
            int problems = log.Count(r => r.Level != (int)MessageLevel.Info);
            int months = YearMonth.MonthsBetween(s.From, s.To) + 1;

            return new
            {
                nap = s.Nap.Select(FileRow).ToList(),
                acc = s.Acc.Select(FileRow).ToList(),
                filesVersion = s.FilesVersion,
                window = new { from = Month(s.From), to = Month(s.To), months, info = months == 1 ? "1 месец" : $"{months} месеца", setByUser = s.WindowSetByUser },
                coverage = Coverage(s),
                napOk = napOk.Count > 0,
                accOk = accOk.Count > 0,
                napRecords = napRows,
                accRecords = accRows,
                // OnFilesChanged: _statusRight
                statusRight = $"НАП: {s.Nap.Count} файл(а), {Fmt.Count(napRows)} реда   ·   Счетоводство: {s.Acc.Count} файл(а), {Fmt.Count(accRows)} реда",
                importLog = log,
                filesTab = problems > 0 ? $"Файлове ({problems})" : "Файлове",
                notice = Notice(s),
                steps = Steps(s, napOk, accOk),
                hasResult = s.Result != null,
                resultFilesVersion = s.ResultFilesVersion,
                resultWindow = s.Result == null ? null : new { from = Month(s.Result.Options.From), to = Month(s.Result.Options.To) },
                status,
            };
        }

        public sealed class MonthDto
        {
            public string Key { get; set; }     // 2025-05 (the browser's <input type=month>)
            public string Label { get; set; }   // 05.2025
            public string Short { get; set; }   // 05.25
            public int Year { get; set; }
            public int Month { get; set; }
            public int Index { get; set; }
        }

        public static MonthDto Month(YearMonth? ym)
        {
            if (!(ym is YearMonth m)) return null;
            return new MonthDto
            {
                Key = m.Year.ToString("0000", Inv) + "-" + m.Month.ToString("00", Inv),
                Label = m.ToString(),
                Short = m.ToShortString(),
                Year = m.Year,
                Month = m.Month,
                Index = m.Index,
            };
        }

        public static bool TryParseMonth(string key, out YearMonth value)
        {
            value = default;
            if (string.IsNullOrWhiteSpace(key)) return false;
            var parts = key.Trim().Split('-');
            return parts.Length == 2 &&
                   int.TryParse(parts[0], NumberStyles.None, Inv, out int y) &&
                   int.TryParse(parts[1], NumberStyles.None, Inv, out int mo) &&
                   YearMonth.TryCreate(y, mo, out value);
        }

        // FileListPanel.SetEntries + Tooltip (the web knows the file name, not a path)
        private static object FileRow(DcFile e)
        {
            var r = e.Result;
            string period, rows, tone;
            if (r == null) { period = "зарежда…"; rows = ""; tone = "muted"; }
            else if (r.Failed) { period = "грешка"; rows = "—"; tone = "error"; }
            else { period = r.PeriodLabel; rows = Fmt.Count(r.Records.Count); tone = r.WarningCount > 0 ? "warn" : ""; }
            return new { id = e.Id, fileName = e.FileName, period, rows, tone, tip = Tooltip(e) };
        }

        private static string Tooltip(DcFile e)
        {
            var sb = new StringBuilder(e.FileName);
            if (e.Result is ImportResult r)
            {
                sb.Append('\n').Append("Формат: ").Append(r.FormatName);
                if (CompanyLabel(r) is string company) sb.Append('\n').Append("Фирма: ").Append(company);
                if (!r.Failed) sb.Append('\n').Append($"Период: {r.PeriodLabel} · записи: {Fmt.Count(r.Records.Count)}");
                var problems = r.Messages.Where(m => m.Level != MessageLevel.Info).ToList();
                if (problems.Count > 0)
                {
                    sb.Append('\n').Append($"Забележки: {problems.Count} (вижте раздел „Файлове“)");
                    sb.Append('\n').Append("• ").Append(problems[0].Text);
                }
            }
            return sb.ToString();
        }

        // CoverageStrip.SetData: every month from the first to the last loaded one.
        private static object Coverage(DcSession s)
        {
            var nap = DcSession.CountByPeriod(s.Nap);
            var acc = DcSession.CountByPeriod(s.Acc);
            var all = nap.Keys.Concat(acc.Keys).ToList();
            if (all.Count == 0) return new List<object>();
            var min = all.Min();
            var max = all.Max();
            var list = new List<object>();
            for (var ym = min; ym <= max; ym = ym.AddMonths(1))
            {
                var m = Month(ym);
                list.Add(new { m.Key, m.Label, m.Short, m.Month, m.Index, nap = nap.GetValueOrDefault(ym), acc = acc.GetValueOrDefault(ym) });
            }
            return list;
        }

        public sealed class LogRowDto
        {
            public string Side { get; set; }
            public string File { get; set; }
            public int Level { get; set; }
            public string LevelText { get; set; }
            public int? Row { get; set; }
            public string Message { get; set; }
            public string Tip { get; set; }
        }

        // RefreshFilesLog
        private static List<LogRowDto> ImportLog(DcSession s)
        {
            var rows = new List<LogRowDto>();
            foreach (var m in ImportDiagnostics.CheckOverlaps(s.Imports()))
                rows.Add(Log(m.Side, "(няколко файла)", m.Level, null, m.Text, null));

            foreach (var (side, list) in new[] { (DiarySide.Nap, s.Nap), (DiarySide.Accounting, s.Acc) })
            {
                foreach (var f in list)
                {
                    if (!(f.Result is ImportResult r))
                    {
                        rows.Add(Log(side, f.FileName, MessageLevel.Info, null, "Чете се…", null));
                        continue;
                    }
                    if (!r.Failed)
                    {
                        var summary = $"Разпознат като: {r.FormatName} · фирма: {CompanyLabel(r) ?? "—"} · период: {r.PeriodLabel} · записи: {Fmt.Count(r.Records.Count)}";
                        rows.Add(Log(side, f.FileName, MessageLevel.Info, null, summary, null));
                    }
                    rows.AddRange(r.Messages.Select(m => Log(side, f.FileName, m.Level, m.Row, m.Text,
                        m.Level == MessageLevel.Error ? r.TechnicalDetails : null)));
                }
            }
            return rows;
        }

        // The company a file names: its name, or (ПОКУПКИ.TXT has none, 2026-11-30) its ИН по ЗДДС.
        private static string CompanyLabel(ImportResult r) =>
            r.CompanyName ?? (string.IsNullOrWhiteSpace(r.CompanyId) ? null : "ИН по ЗДДС " + r.CompanyId);

        private static LogRowDto Log(DiarySide side, string file, MessageLevel level, int? row, string message, string details) => new LogRowDto
        {
            Side = Fmt.Side(side),
            File = file,
            Level = (int)level,
            LevelText = LevelText(level),
            Row = row,
            Message = message,
            // BuildFilesPage: CellToolTip
            Tip = details == null ? message : message + "\n\nТехнически подробности: " + details,
        };

        // UpdateNotices
        private static string Notice(DcSession s)
        {
            var messages = ImportDiagnostics.CheckOverlaps(s.Imports());
            if (messages.Count == 0) return null;
            var first = messages[0].Text;
            return "⚠  " + first + (messages.Count > 1 ? $"  (и още {messages.Count - 1} – вижте „Файлове“)" : "") +
                   (first.Contains("различни фирми") ? "  Проверете дали сте избрали правилните файлове." : "");
        }

        // UpdateGettingStarted
        private static object Steps(DcSession s, List<DcFile> napOk, List<DcFile> accOk)
        {
            static string Files(List<DcFile> files) => files.Count == 1 ? files[0].FileName : $"{files.Count} файла";
            int months = YearMonth.MonthsBetween(s.From, s.To) + 1;
            return new[]
            {
                new { title = "Добавете справката от НАП",
                      status = napOk.Count > 0 ? $"{Files(napOk)} · {Fmt.Count(napOk.Sum(f => f.Result.Records.Count))} реда" : "Плъзнете файла в поле 1 вляво или натиснете „+ Добави…“.",
                      done = napOk.Count > 0 },
                new { title = "Добавете дневника от счетоводството",
                      status = accOk.Count > 0 ? $"{Files(accOk)} · {Fmt.Count(accOk.Sum(f => f.Result.Records.Count))} реда" : "Месечните Excel файлове от Счетоводство+ или Microinvest, натрупаният дневник (CSV) или файловете ПОКУПКИ.TXT за НАП – може да плъзнете и цяла папка в поле 2.",
                      done = accOk.Count > 0 },
                new { title = "Проверете периода",
                      status = $"{s.From} – {s.To} ({(months == 1 ? "1 месец" : $"{months} месеца")}) – променете го в поле 3, ако е нужно.",
                      done = napOk.Count > 0 && accOk.Count > 0 },
                new { title = "Натиснете „Сравни“", status = "Резултатите ще се покажат тук.", done = false },
            };
        }

        // ===================================================================== the comparison

        // ShowResult + UpdateKpis + UpdateChips, and every table of the six tabs but „Всички записи".
        public static object Result(DcSession s)
        {
            var r = s.Result;
            if (r == null) return null;
            return new
            {
                filesVersion = s.ResultFilesVersion,
                window = new { from = Month(r.Options.From), to = Month(r.Options.To) },
                options = s.ResultOptions,
                windowLabel = r.WindowLabel,
                overview = ResultText.Overview(r),
                status = $"Сравнението за {r.Options.WindowLabel} завърши – {Fmt.Count(r.IssueCount)} документа за преглед.",
                kpis = Kpis(r),
                chips = new Dictionary<string, int>
                {
                    ["issues"] = r.IssueCount,
                    ["all"] = r.Items.Count,
                    ["different"] = r.Count(ResultCategory.Different),
                    ["probable"] = r.Count(ResultCategory.Probable),
                    ["otherPeriod"] = r.Count(ResultCategory.OtherPeriod),
                    ["onlyNap"] = r.Count(ResultCategory.OnlyNap),
                    ["onlyAcc"] = r.Count(ResultCategory.OnlyAccounting),
                    ["notInReport"] = r.Count(ResultCategory.NotInReport),
                    ["periodOnly"] = r.Count(ResultCategory.PeriodOnly),
                    ["match"] = r.Count(ResultCategory.Match),
                    ["duplicates"] = r.DuplicateCount,
                    ["vatTreatment"] = r.Items.Count(i => i.DifferentVatTreatment),
                },
                categories = Enum.GetValues<ResultCategory>().Select(c => new { key = (int)c, text = ResultText.Category(c), longText = ResultText.CategoryLong(c) }).ToList(),
                items = r.Items.Select(ItemRow).ToList(),
                has8a = r.Has8aAmounts,
                periods = r.Periods.Select(PeriodRow).ToList(),
                counterparties = r.Counterparties.Select(CpRow).ToList(),
                issues = r.Issues.Select(IssueRow).ToList(),
                checksTab = r.Issues.Count > 0 ? $"Проверки на данните ({Fmt.Count(r.Issues.Count)})" : "Проверки на данните",
            };
        }

        // UpdateKpis — value, sub-text and the tooltip's details per tile.
        private static Dictionary<string, object> Kpis(ComparisonResult r)
        {
            int docs = Math.Max(1, r.Items.Count);
            string Share(int n) => (n * 100.0 / docs).ToString("0.#", CultureInfo.CurrentCulture) + "% от общо";
            decimal VatOf(ResultCategory c) => r.Items.Where(i => i.Category == c).Sum(i => i.WindowDeltaVat);
            string Effect(ResultCategory c) => "ДДС " + Fmt.Signed(VatOf(c));
            string Category(ResultCategory c) =>
                $"{ResultText.CategoryLong(c)} – {Fmt.Count(r.Count(c))} документа.\nЕфект върху ДДС кредита за периода (счетоводство − НАП): {Fmt.Signed(VatOf(c))}";
            object Tile(string value, string sub, string details) => new { value, sub, details };
            var notIn = r.Items.Where(i => i.Category == ResultCategory.NotInReport).ToList();

            return new Dictionary<string, object>
            {
                ["nap"] = Tile(Fmt.Count(r.NapInWindow.Count), $"заредени {Fmt.Count(r.NapLoadedCount)}",
                               $"Редове от НАП за {r.WindowLabel}; общо заредени {Fmt.Count(r.NapLoadedCount)}."),
                ["acc"] = Tile(Fmt.Count(r.AccInWindow.Count), $"заредени {Fmt.Count(r.AccLoadedCount)}",
                               $"Редове от счетоводството за {r.WindowLabel}; общо заредени {Fmt.Count(r.AccLoadedCount)}." +
                               (notIn.Count > 0 ? $"\nБез {Fmt.Count(notIn.Count)}, които не се очакват в справката на НАП." : "")),
                ["notInReport"] = Tile(Fmt.Count(notIn.Count), $"ДДС {Fmt.Money(notIn.Sum(i => i.Acc!.VatCredit))}",
                               "Протоколи за самоначисляване, митнически документи, документи от чуждестранни доставчици и документи от месеци, " +
                               "които справката на НАП не обхваща – тя съдържа само продажбите, обявени от регистрирани по ЗДДС доставчици " +
                               "в България за своите месеци. Не се сравняват и не са в сумите."),
                // web edition (2026-11-17): „Само период“ has no tile of its own – the match tile names it
                ["match"] = Tile(Fmt.Count(r.Count(ResultCategory.Match)),
                                 r.Count(ResultCategory.PeriodOnly) > 0 ? $"+ {Fmt.Count(r.Count(ResultCategory.PeriodOnly))} само период" : Share(r.Count(ResultCategory.Match)),
                                 Category(ResultCategory.Match) +
                                 (r.Count(ResultCategory.PeriodOnly) > 0
                                     ? $"\n\nОще {Fmt.Count(r.Count(ResultCategory.PeriodOnly))} съвпадат, но са в друг месец – в допустимото закъснение (филтър „Само период“)."
                                     : "")),
                ["diff"] = Tile(Fmt.Count(r.Count(ResultCategory.Different)), Effect(ResultCategory.Different), Category(ResultCategory.Different)),
                ["prob"] = Tile(Fmt.Count(r.Count(ResultCategory.Probable)), Effect(ResultCategory.Probable), Category(ResultCategory.Probable)),
                ["other"] = Tile(Fmt.Count(r.Count(ResultCategory.OtherPeriod)), Effect(ResultCategory.OtherPeriod), Category(ResultCategory.OtherPeriod)),
                ["onlyNap"] = Tile(Fmt.Count(r.Count(ResultCategory.OnlyNap)), Effect(ResultCategory.OnlyNap), Category(ResultCategory.OnlyNap)),
                ["onlyAcc"] = Tile(Fmt.Count(r.Count(ResultCategory.OnlyAccounting)), Effect(ResultCategory.OnlyAccounting), Category(ResultCategory.OnlyAccounting)),
                ["vat"] = Tile(Fmt.Signed(r.DeltaVat), $"НАП {Fmt.Money(r.NapVat)}",
                               $"ДДС кредит (кол. 11 + 13) за {r.WindowLabel}:\nНАП: {Fmt.Money(r.NapVat)}\nСчетоводство: {Fmt.Money(r.AccVat)}\nРазлика: {Fmt.Signed(r.DeltaVat)}"),
            };
        }

        // ResultColumns — one row of „Резултати".
        private static object ItemRow(ResultItem i)
        {
            var red = new List<string>();
            var soft = new List<string>();
            // web edition (2026-11-17): a month within the allowed delay is information – not red
            if (i.Differences.Any(d => d.Kind == DiffKind.Period && d.Severity >= DiffSeverity.Warning)) red.Add("period");
            else if (i.HasDiff(DiffKind.Period)) soft.Add("period");
            // a cash-accounting type on one side only is a different VAT treatment – information (2026-11-17)
            if (i.Differences.Any(d => d.Kind == DiffKind.DocType && d.Severity >= DiffSeverity.Warning)) red.Add("docType");
            else if (i.HasDiff(DiffKind.DocType)) soft.Add("docType");
            if (i.HasDiff(DiffKind.DocNo)) red.Add("docNo");
            if (i.HasDiff(DiffKind.DocDate)) red.Add("docDate");
            if (i.HasDiff(DiffKind.CounterpartyId)) red.Add("cpId");
            var date = i.Main.DocDate;
            return new
            {
                id = i.Id,
                cat = (int)i.Category,
                method = ResultText.Method(i.Method),
                napPeriod = i.Nap?.PeriodText,
                napPeriodKey = FirstPeriod(i.Nap),
                accPeriod = i.Acc?.PeriodText,
                accPeriodKey = FirstPeriod(i.Acc),
                docType = i.Reference.DocTypeText,
                docNo = DocNoText(i),
                date = Fmt.Date(date),
                dateKey = date?.DayNumber,
                cp = CounterpartyText(i),
                cpName = i.Reference.CounterpartyName,
                napTotal = i.Nap?.Total,
                accTotal = i.Acc?.Total,
                dTotal = i.DeltaTotal,
                napVat = i.Nap?.VatCredit,
                accVat = i.Acc?.VatCredit,
                dVat = i.DeltaVat,
                summary = i.Summary,
                red,
                soft,
                vat = i.DifferentVatTreatment,
                issue = i.IsIssue,
                dup = i.HasDuplicates,
                s = SearchBlob(i),
            };
        }

        private static int? FirstPeriod(DocGroup g) => g != null && g.Periods.Count > 0 ? g.Periods[0].Index : (int?)null;

        private static string DocNoText(ResultItem i) =>
            i.Nap is DocGroup n && i.Acc is DocGroup a && n.DocNoKey != a.DocNoKey ? $"{n.First.DocNo} → {a.First.DocNo}" : i.Reference.DocNo;

        private static string CounterpartyText(ResultItem i) =>
            i.Nap is DocGroup n && i.Acc is DocGroup a && n.CpMatchKey != a.CpMatchKey
                ? $"{n.First.CounterpartyId} → {a.First.CounterpartyId}"
                : i.Reference.CounterpartyId;

        // MatchesSearch looks in these fields of both sides and in the summary; the
        // browser matches the lower-cased query against each piece separately.
        private static string[] SearchBlob(ResultItem item)
        {
            var parts = new List<string>();
            foreach (var g in new[] { item.Nap, item.Acc })
            {
                if (g == null) continue;
                var f = g.First;
                parts.Add(f.DocNo);
                parts.Add(f.CounterpartyId);
                parts.Add(f.CounterpartyName);
                parts.Add(g.PeriodText);
                parts.Add(f.DocTypeText);
                parts.Add(Fmt.Date(f.DocDate));
                parts.Add(f.Description);
            }
            parts.Add(item.Summary);
            return parts.Where(p => !string.IsNullOrEmpty(p)).Select(p => p.ToLower(Fmt.Bg)).Distinct().ToArray();
        }

        // PeriodColumns
        private static object PeriodRow(PeriodSummaryRow r) => new
        {
            label = r.Label,
            key = r.Period?.Index ?? int.MaxValue,
            jump = r.Period?.ToString(),
            total = r.IsTotal,
            napCount = r.NapCount,
            accCount = r.AccCount,
            napBase = r.NapBase,
            accBase = r.AccBase,
            dBase = r.DeltaBase,
            napVat = r.NapVat,
            accVat = r.AccVat,
            dVat = r.DeltaVat,
            nap9 = r.Nap[(int)AmountCol.C9],
            acc9 = r.Acc[(int)AmountCol.C9],
            d9 = r.Delta(AmountCol.C9),
            nap8a = r.Nap8a,
            acc8a = r.Acc8a,
            d8a = r.Delta8a,
            napTotal = r.NapTotal,
            accTotal = r.AccTotal,
            dTotal = r.DeltaTotal,
            issues = r.Issues,
            different = r.Different,
            probable = r.Probable,
            otherPeriod = r.OtherPeriod,
            onlyNap = r.OnlyNap,
            onlyAcc = r.OnlyAccounting,
        };

        // BuildCounterpartiesPage
        private static object CpRow(CounterpartySummaryRow r) => new
        {
            key = r.Key,
            id = r.Id,
            name = r.Name,
            napCount = r.NapCount,
            accCount = r.AccCount,
            napTotal = r.NapTotal,
            accTotal = r.AccTotal,
            dTotal = r.DeltaTotal,
            napVat = r.NapVat,
            accVat = r.AccVat,
            dVat = r.DeltaVat,
            issues = r.Issues,
            // _cpGrid.ItemActivated
            jump = r.Id.Length > 0 && !r.Key.StartsWith('#') ? r.Id : r.Name,
        };

        // BuildChecksPage
        private static object IssueRow(RecordIssue i)
        {
            var rec = i.Record;
            return new
            {
                sev = (int)i.Severity,
                sevText = SeverityText(i.Severity),
                kind = i.KindText,
                side = Fmt.Side(rec.Side),
                period = rec.EffectivePeriod?.ToString(),
                periodKey = rec.EffectivePeriod?.Index,
                docType = rec.DocTypeText,
                docNo = rec.DocNo,
                date = Fmt.Date(rec.DocDate),
                dateKey = rec.DocDate?.DayNumber,
                cpId = rec.CounterpartyId,
                cpName = rec.CounterpartyName,
                total = rec.Total,
                message = i.Message,
                source = rec.SourceRef,
            };
        }

        // ===================================================================== „Всички записи"

        // BuildRecordsPage — every record read from both sides, whatever the period.
        public static object Records(DcSession s)
        {
            var rows = DcSession.Records(s.Nap).Concat(DcSession.Records(s.Acc)).Select(r => new
            {
                id = r.Id,
                nap = r.Side == DiarySide.Nap,
                side = Fmt.Side(r.Side),
                period = r.EffectivePeriod?.ToString(),
                periodKey = r.EffectivePeriod?.Index,
                lineNo = r.LineNo,
                docType = r.DocTypeText,
                docNo = r.DocNo,
                date = Fmt.Date(r.DocDate),
                dateKey = r.DocDate?.DayNumber,
                cpId = r.CounterpartyId,
                cpName = r.CounterpartyName,
                description = r.Description,
                col8a = r.Col8a,
                a = r.Amounts,
                total = r.Total,
                source = r.SourceRef,
                file = r.SourceFile,
            }).ToList();
            return new
            {
                filesVersion = s.FilesVersion,
                amountColumns = AmountCols.All.Select(c => new { label = AmountCols.Label(c), tip = AmountCols.Description(c) }).ToList(),
                rows,
            };
        }

        // ===================================================================== DetailView

        public sealed class DetailRowDto
        {
            public string Field { get; set; }
            public string Nap { get; set; }
            public string Acc { get; set; }
            public string Delta { get; set; }
            public int? Sev { get; set; }
            public bool Section { get; set; }
            public string Tip { get; set; }
        }

        public static object Detail(DcSession s, int id)
        {
            var r = s.Result;
            var item = r?.Items.FirstOrDefault(i => i.Id == id);
            if (item == null) return null;
            var exp = CorrectionAdvisor.Explain(item);
            var reference = item.Reference;
            return new
            {
                id = item.Id,
                cat = (int)item.Category,
                label = ResultText.CategoryLong(item.Category),
                title = $"{reference.DocTypeText} № {reference.DocNo} от {Fmt.Date(reference.DocDate)} · {reference.CounterpartyName} ({reference.CounterpartyId})",
                meaning = exp.Meaning,
                fixAccounting = exp.FixAccounting,
                fixNap = exp.FixNap,
                match = item.Category is ResultCategory.Match or ResultCategory.PeriodOnly or ResultCategory.NotInReport,
                // web edition (2026-11-17): OK, but worth a look – „Различно ДДС третиране“
                check = CorrectionAdvisor.VatTreatmentCheck(item),
                tip = $"{exp.Meaning}\n\nАко е грешно в счетоводството: {exp.FixAccounting}\n\n{(item.NapDeclared ? "Ако е грешно при доставчика" : "Ако е грешно в НАП")}: {exp.FixNap}",
                napDeclared = item.NapDeclared,
                rows = BuildRows(item, r.Options.Col8aMode),
            };
        }

        // DetailView.BuildRows
        private static List<DetailRowDto> BuildRows(ResultItem item, Col8aMode mode8a)
        {
            var n = item.Nap;
            var a = item.Acc;

            DiffSeverity? Sev(params DiffKind[] kinds) =>
                item.Differences.Where(d => kinds.Contains(d.Kind)).Select(d => (DiffSeverity?)d.Severity).DefaultIfEmpty().Max();

            DiffSeverity? SevCol(AmountCol c) =>
                item.Differences.Where(d => d.Kind == DiffKind.Amount && d.Column == c).Select(d => (DiffSeverity?)d.Severity).FirstOrDefault();

            static string V(DocGroup g, Func<DocGroup, string> f) => g == null ? "—" : f(g);

            static string M(decimal? v) => v == null ? "—" : Fmt.Money(v.Value);

            static string Delta(DocGroup n, DocGroup a, Func<DocGroup, decimal> f)
            {
                var d = (a == null ? 0m : f(a)) - (n == null ? 0m : f(n));
                return d == 0m ? "" : Fmt.Signed(d);
            }

            string DateDelta()
            {
                if (!(n?.DocDate is DateOnly dn) || !(a?.DocDate is DateOnly da) || dn == da) return "";
                int days = da.DayNumber - dn.DayNumber;
                return $"{(days > 0 ? "+" : "")}{days} дни";
            }

            string Show8a(DocGroup g)
            {
                var values = g.Lines.Select(l => l.Col8a.Trim()).Where(v => v.Length > 0).Distinct().ToList();
                if (values.Count == 0) return "";
                var kind = g.Lines.Select(l => Col8aValues.Effective(l, mode8a)).DefaultIfEmpty().Max();
                return string.Join(", ", values) + $"  ({Col8aValues.KindText(kind)})";
            }

            DetailRowDto Row(string field, string nap, string acc, string delta, DiffSeverity? severity, bool isSection = false, string tip = null) =>
                new DetailRowDto { Field = field, Nap = nap, Acc = acc, Delta = delta, Sev = severity.HasValue ? (int)severity.Value : (int?)null, Section = isSection, Tip = tip };

            var rows = new List<DetailRowDto>
            {
                Row("Период", V(n, g => g.PeriodText + (g.OutOfWindow ? " (извън избрания)" : "")),
                    V(a, g => g.PeriodText + (g.OutOfWindow ? " (извън избрания)" : "")), "", Sev(DiffKind.Period),
                    tip: "Месецът, в който документът е включен в дневника."),
                Row("Вид документ", V(n, g => g.First.DocTypeText), V(a, g => g.First.DocTypeText), "", Sev(DiffKind.DocType)),
                Row("Номер", V(n, g => g.First.DocNo), V(a, g => g.First.DocNo), "", Sev(DiffKind.DocNo)),
                Row("Дата", V(n, g => Fmt.Date(g.DocDate)), V(a, g => Fmt.Date(g.DocDate)), DateDelta(), Sev(DiffKind.DocDate)),
                Row("ИН по ЗДДС", V(n, g => g.First.CounterpartyId), V(a, g => g.First.CounterpartyId), "", Sev(DiffKind.CounterpartyId, DiffKind.CounterpartyIdFormat)),
                Row("Контрагент", V(n, g => g.First.CounterpartyName), V(a, g => g.First.CounterpartyName), "", Sev(DiffKind.Name)),
                Row("Вид стока / услуга", V(n, g => g.First.Description), V(a, g => g.First.Description), "", Sev(DiffKind.Description)),
            };

            // Rarely used fields are shown only when they carry something.
            static bool Blank(string s) => s.Trim().TrimStart('0').Length == 0;
            bool has8a = (n?.Lines.Any(l => !Blank(l.Col8a)) ?? false) || (a?.Lines.Any(l => !Blank(l.Col8a)) ?? false);
            if (Sev(DiffKind.Col8a) != null || has8a)
            {
                var diff8a = item.Differences.FirstOrDefault(d => d.Kind == DiffKind.Col8a);
                rows.Add(Row("Кол. 8а", V(n, Show8a), V(a, Show8a), diff8a?.Delta is decimal d8 ? Fmt.Signed(d8) : "", Sev(DiffKind.Col8a),
                    tip: "Попълва се рядко – напр. при доставки на зърно и метали. Може да съдържа код или сума."));
            }
            if (Sev(DiffKind.Branch) != null || !Blank(n?.First.Branch ?? "") || !Blank(a?.First.Branch ?? ""))
                rows.Add(Row("Клон", V(n, g => g.First.Branch), V(a, g => g.First.Branch), "", Sev(DiffKind.Branch)));
            rows.Add(Row("СУМИ", "", "", "", null, isSection: true));

            foreach (var c in AmountCols.All)
            {
                if ((n?[c] ?? 0m) == 0m && (a?[c] ?? 0m) == 0m && SevCol(c) == null) continue;
                rows.Add(Row($"Кол. {AmountCols.Label(c)} – {AmountCols.ShortDescription(c)}", M(n?[c]), M(a?[c]), Delta(n, a, g => g[c]), SevCol(c),
                    tip: AmountCols.Description(c)));
            }
            rows.Add(Row("Общо (кол. 9–15)", M(n?.Total), M(a?.Total), Delta(n, a, g => g.Total), Sev(DiffKind.Total)));
            rows.Add(Row("ДДС кредит (кол. 11 + 13)", M(n?.VatCredit), M(a?.VatCredit), Delta(n, a, g => g.VatCredit),
                item.Differences.Any(d => d.Column == AmountCol.C11 || d.Column == AmountCol.C13) ? DiffSeverity.Critical : (DiffSeverity?)null,
                tip: "Данъчният кредит, ползван за документа."));
            rows.Add(Row("Брой редове", V(n, g => g.Lines.Count.ToString(CultureInfo.CurrentCulture)), V(a, g => g.Lines.Count.ToString(CultureInfo.CurrentCulture)), "", Sev(DiffKind.LineCount),
                tip: "Повече от един ред означава, че документът е записан няколко пъти."));
            rows.Add(Row("ИЗТОЧНИК", "", "", "", null, isSection: true));
            rows.Add(Row("Файл : ред", V(n, Sources), V(a, Sources), "", null, tip: "Файлът и номерът на реда, от който е прочетен документът."));
            rows.Add(Row("№ в дневника", V(n, g => string.Join(", ", g.Lines.Select(l => l.LineNo))), V(a, g => string.Join(", ", g.Lines.Select(l => l.LineNo))), "", null));
            return rows;
        }

        private static string Sources(DocGroup g) => string.Join("; ", g.Lines.Select(l => $"{l.SourceFile} : {l.SourceRow}"));

        // ===================================================================== texts

        public static string SeverityText(DiffSeverity s) => s switch
        {
            DiffSeverity.Critical => "Критично",
            DiffSeverity.Warning => "Внимание",
            _ => "Инфо",
        };

        public static string LevelText(MessageLevel l) => l switch
        {
            MessageLevel.Error => "Грешка",
            MessageLevel.Warning => "Внимание",
            _ => "Инфо",
        };
    }
}
