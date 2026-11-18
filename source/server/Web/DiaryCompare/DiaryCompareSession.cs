using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SchetiSalesConvertor.Web.Infrastructure;

namespace SchetiSalesConvertor.Web.Diaries
{
    using global::DiaryCompare.Core;
    using global::DiaryCompare.Core.Comparison;
    using global::DiaryCompare.Core.Model;
    using global::DiaryCompare.Core.Parsing;

    // ViewModels.FileEntry — a file the user added. The importer reads the upload's
    // temp copy (Uploads); the name is the one the user's file had.
    public sealed class DcFile
    {
        public int Id { get; set; }
        public string Path { get; set; }
        public string FileName { get; set; }
        public long Size { get; set; }
        public string Hash { get; set; }
        public ImportResult Result { get; set; }
        public bool IsOk => Result != null && !Result.Failed;
    }

    // One uploaded file, before it joins a list.
    public sealed class DcUpload
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public long Size { get; set; }
        public string Hash { get; set; }
    }

    // What the browser needs after files were added: the desktop showed a
    // warning for unreadable files, then offered to move the ones that belong in
    // the other list, then wrote a line in the status bar.
    public sealed class DcAddOutcome
    {
        public string Status { get; set; }
        public string FailedTitle { get; set; }
        public string FailedText { get; set; }
        public List<int> MisplacedIds { get; set; } = new List<int>();
        public string MisplacedText { get; set; }
    }

    // The comparison options of the sidebar and „Още настройки" (AppSettings) —
    // kept in the browser, sent with every „Сравни".
    public sealed class DcOptions
    {
        public decimal Tolerance { get; set; }
        public bool CompareNames { get; set; } = true;
        public bool CompareDescriptions { get; set; }
        public bool WeakMatching { get; set; } = true;
        public int WeakMatchMaxDays { get; set; } = 20;
        public string Col8aMode { get; set; } = "auto";
        // web edition (2026-11-17): months after the document's date the books may take it (sidebar, 0 … 24)
        public int PeriodDelayMonths { get; set; } = 12;
        // web edition (2026-11-17): „Не се очакват в НАП“ set apart – „Още настройки“, off by default
        public bool SetApartNotInReport { get; set; }

        public Col8aMode Mode8a =>
            string.Equals(Col8aMode, "code", StringComparison.OrdinalIgnoreCase) ? global::DiaryCompare.Core.Model.Col8aMode.Code
            : string.Equals(Col8aMode, "amount", StringComparison.OrdinalIgnoreCase) ? global::DiaryCompare.Core.Model.Col8aMode.Amount
            : global::DiaryCompare.Core.Model.Col8aMode.Auto;

        // the desktop's controls: NumericUpDown 0 … 1000 with 2 decimals, 1 … 90 days
        public void Normalize()
        {
            Tolerance = Math.Round(Math.Clamp(Tolerance, 0m, 1000m), 2, MidpointRounding.AwayFromZero);
            WeakMatchMaxDays = Math.Clamp(WeakMatchMaxDays, 1, 90);
            PeriodDelayMonths = Math.Clamp(PeriodDelayMonths, 0, 24);
            Col8aMode = Mode8a == global::DiaryCompare.Core.Model.Col8aMode.Code ? "code"
                      : Mode8a == global::DiaryCompare.Core.Model.Col8aMode.Amount ? "amount" : "auto";
        }
    }

    // The working set of one browser tab — what the standalone app's MainForm held:
    // the two file lists, the period window and the last comparison. Ported from
    // MainForm (method names in the comments); the engine itself is
    // Domain/DiaryCompare, unchanged. Lives in the workspace bag, so it is gone with
    // the workspace (36 h idle for an account, 8 h for a visitor) — nothing is
    // written to the database.
    public sealed class DcSession
    {
        public const string BagKey = "diarycompare.session";

        public readonly List<DcFile> Nap = new List<DcFile>();
        public readonly List<DcFile> Acc = new List<DcFile>();

        public ComparisonResult Result { get; private set; }
        public DcOptions ResultOptions { get; private set; }
        // FilesVersion at the time of the last comparison (the stale banner)
        public int ResultFilesVersion { get; private set; }

        public YearMonth From { get; private set; }
        public YearMonth To { get; private set; }
        public bool WindowSetByUser { get; private set; }

        // Bumped by every OnFilesChanged — the desktop's MarkStale and its
        // refresh of „Всички записи".
        public int FilesVersion { get; private set; }

        private int _nextId = 1;

        public static DcSession Of(Workspace ws) => ws.GetOrAdd(BagKey, () => new DcSession());

        public DcSession()
        {
            // MainForm(): SetWindow(new YearMonth(now.Year, 1), YearMonth.From(now), byUser: false)
            var now = DateTime.Today;
            From = new YearMonth(now.Year, 1);
            To = YearMonth.From(now);
        }

        public List<DcFile> ListOf(DiarySide side) => side == DiarySide.Nap ? Nap : Acc;

        // ===================================================================== files

        // AddFilesAsync. The desktop skipped a path that was already in either list;
        // an upload has no path of its own, so "the same file" is the same name and
        // the same bytes.
        public DcAddOutcome AddFiles(DiarySide side, IReadOnlyList<DcUpload> uploads)
        {
            var list = ListOf(side);
            var added = new List<DcFile>();
            foreach (var u in uploads)
            {
                if (Nap.Concat(Acc).Any(e => SameFile(e, u))) continue;
                var entry = new DcFile { Id = _nextId++, Path = u.Path, FileName = u.FileName, Size = u.Size, Hash = u.Hash };
                list.Add(entry);
                added.Add(entry);
            }
            var outcome = new DcAddOutcome();
            if (added.Count == 0)
            {
                outcome.Status = "Избраните файлове вече са добавени.";
                return outcome;
            }

            Import(added, side);
            SortFiles(list);

            var failed = added.Where(e => e.Result?.Failed == true).ToList();
            if (failed.Count > 0) ReportFailedFiles(failed, outcome);
            OfferToMoveMisplaced(added.Where(e => e.IsOk).ToList(), side, outcome);

            int ok = added.Count(e => e.IsOk);
            int warned = added.Count(e => e.Result != null && !e.Result.Failed && e.Result.WarningCount > 0);
            outcome.Status = failed.Count > 0
                ? $"{failed.Count} от {added.Count} файла не бяха прочетени – подробности в раздел „Файлове“."
                : warned > 0
                    ? $"Прочетени {ok} файл(а); {warned} със забележки – вижте раздел „Файлове“."
                    : $"Прочетени {ok} файл(а) – {Fmt.Count(added.Sum(e => e.Result?.Records.Count ?? 0))} записа.";
            return outcome;
        }

        private static bool SameFile(DcFile e, DcUpload u) =>
            e.Size == u.Size && string.Equals(e.Hash, u.Hash, StringComparison.Ordinal) &&
            string.Equals(e.FileName, u.FileName, StringComparison.OrdinalIgnoreCase);

        // ImportAsync — one file at a time: every API request already runs under the
        // engine lock (ApiPipeline).
        private static void Import(IEnumerable<DcFile> entries, DiarySide side)
        {
            foreach (var e in entries) e.Result = DiaryImporter.Import(e.Path, side);
        }

        // ReportFailedFiles
        private static void ReportFailedFiles(IReadOnlyList<DcFile> failed, DcAddOutcome outcome)
        {
            outcome.FailedTitle = failed.Count == 1 ? "Файлът не може да бъде прочетен" : $"{failed.Count} файла не могат да бъдат прочетени";
            outcome.FailedText = string.Join("\n\n", failed.Select(e => $"• {e.FileName}\n{e.Result.FailureReason}")) +
                                 "\n\nФайлът остава в списъка, оцветен в червено. Премахнете го с „Премахни“, след като отстраните проблема, и го добавете отново.";
        }

        // OfferToMoveMisplacedAsync, first half: the question. The answer comes back as Move().
        private static void OfferToMoveMisplaced(IReadOnlyList<DcFile> entries, DiarySide side, DcAddOutcome outcome)
        {
            var misplaced = entries.Where(e => e.Result?.TypicalSide is DiarySide typical && typical != side).ToList();
            if (misplaced.Count == 0) return;
            var names = string.Join("\n", misplaced.Select(e => "• " + e.FileName));
            outcome.MisplacedText = side == DiarySide.Nap
                ? $"Следните файлове изглеждат като експорт от счетоводната програма, а са добавени в „Справка от НАП“:\n\n{names}\n\nДа ги преместя ли в „Дневник от счетоводството“?"
                : $"Следните файлове изглеждат като справка от НАП, а са добавени в „Дневник от счетоводството“:\n\n{names}\n\nДа ги преместя ли в „Справка от НАП“?";
            outcome.MisplacedIds = misplaced.Select(e => e.Id).ToList();
        }

        // OfferToMoveMisplacedAsync, second half: „Премести".
        public void Move(IEnumerable<int> ids)
        {
            var wanted = new HashSet<int>(ids ?? Enumerable.Empty<int>());
            foreach (var side in new[] { DiarySide.Nap, DiarySide.Accounting })
            {
                var source = ListOf(side);
                var other = side == DiarySide.Nap ? DiarySide.Accounting : DiarySide.Nap;
                var target = ListOf(other);
                var moved = new List<DcFile>();
                foreach (var e in source.Where(f => wanted.Contains(f.Id)).ToList())
                {
                    source.Remove(e);
                    var entry = new DcFile { Id = _nextId++, Path = e.Path, FileName = e.FileName, Size = e.Size, Hash = e.Hash };
                    target.Add(entry);
                    moved.Add(entry);
                    wanted.Remove(e.Id);
                }
                if (moved.Count == 0) continue;
                OnFilesChanged();
                Import(moved, other);
                SortFiles(target);
            }
        }

        // RemoveSelected
        public int Remove(IEnumerable<int> ids)
        {
            var set = new HashSet<int>(ids ?? Enumerable.Empty<int>());
            int n = Nap.RemoveAll(f => set.Contains(f.Id)) + Acc.RemoveAll(f => set.Contains(f.Id));
            if (n > 0) OnFilesChanged();
            return n;
        }

        // SortFiles
        public void SortFiles(List<DcFile> list)
        {
            var sorted = list
                .OrderBy(e => e.Result?.MinPeriod?.Index ?? int.MaxValue)
                .ThenBy(e => e.FileName, StringComparer.Create(Fmt.Bg, ignoreCase: true))
                .ToList();
            list.Clear();
            list.AddRange(sorted);
            OnFilesChanged();
        }

        public static List<DiaryRecord> Records(IEnumerable<DcFile> files) =>
            files.Where(f => f.IsOk).SelectMany(f => f.Result.Records).ToList();

        public List<ImportResult> Imports() =>
            Nap.Concat(Acc).Where(f => f.Result != null).Select(f => f.Result).ToList();

        public static Dictionary<YearMonth, int> CountByPeriod(IEnumerable<DcFile> files)
        {
            var counts = new Dictionary<YearMonth, int>();
            foreach (var r in Records(files))
            {
                if (r.EffectivePeriod is YearMonth p) counts[p] = counts.GetValueOrDefault(p) + 1;
            }
            return counts;
        }

        // OnFilesChanged — the part that is state, not painting.
        private void OnFilesChanged()
        {
            var range = CommonRange();
            if (!WindowSetByUser && range.From is YearMonth from && range.To is YearMonth to) SetWindow(from, to, byUser: false);
            FilesVersion++;
        }

        // ===================================================================== period window

        public (YearMonth? From, YearMonth? To) FullRange()
        {
            var all = Records(Nap).Concat(Records(Acc)).Select(r => r.EffectivePeriod).OfType<YearMonth>().ToList();
            return all.Count == 0 ? ((YearMonth?)null, (YearMonth?)null) : (all.Min(), all.Max());
        }

        public (YearMonth? From, YearMonth? To) CommonRange()
        {
            var nap = Records(Nap).Select(r => r.EffectivePeriod).OfType<YearMonth>().ToList();
            var acc = Records(Acc).Select(r => r.EffectivePeriod).OfType<YearMonth>().ToList();
            if (nap.Count == 0 || acc.Count == 0) return FullRange();
            var from = YearMonth.Max(nap.Min(), acc.Min());
            var to = YearMonth.Min(nap.Max(), acc.Max());
            return from <= to ? (from, to) : FullRange();
        }

        // SetWindowTo — „Общ период" / „Всички месеци". Returns the status line when there is nothing to choose from.
        public string SetWindowTo((YearMonth? From, YearMonth? To) range)
        {
            if (range.From is YearMonth from && range.To is YearMonth to)
            {
                SetWindow(from, to, byUser: true);
                return null;
            }
            return "Първо добавете файлове – тогава програмата ще знае кои месеци има.";
        }

        // SetWindow
        public void SetWindow(YearMonth from, YearMonth to, bool byUser)
        {
            if (from > to) (from, to) = (to, from);
            From = from;
            To = to;
            if (byUser) WindowSetByUser = true;
        }

        // OnPickerChanged — the month pickers „От" / „До".
        public void OnPickerChanged(YearMonth from, YearMonth to, bool fromChanged)
        {
            if (from > to)
            {
                if (fromChanged) to = from;
                else from = to;
            }
            SetWindow(from, to, byUser: true);
        }

        // ===================================================================== compare

        // RunCompareAsync (the confirmations happen in the browser first).
        public ComparisonResult Compare(DcOptions o)
        {
            var nap = Records(Nap);
            var acc = Records(Acc);
            if (nap.Count == 0 && acc.Count == 0)
                throw new ApiException("Първо добавете справката от НАП (поле 1) и дневника от счетоводството (поле 2).\n\nМоже да ги плъзнете с мишката в полетата вляво.",
                                       "Няма какво да се сравни");
            o.Normalize();
            var options = new ComparisonOptions
            {
                From = From,
                To = To,
                Tolerance = o.Tolerance,
                CompareNames = o.CompareNames,
                CompareDescriptions = o.CompareDescriptions,
                WeakMatching = o.WeakMatching,
                WeakMatchMaxDays = o.WeakMatchMaxDays,
                Col8aMode = o.Mode8a,
                PeriodDelayMonths = o.PeriodDelayMonths,
                SetApartNotInReport = o.SetApartNotInReport,
            };
            Result = new DiaryComparer().Compare(nap, acc, options);
            ResultOptions = o;
            ResultFilesVersion = FilesVersion;
            return Result;
        }

        // NewCheck
        public void NewCheck()
        {
            Nap.Clear();
            Acc.Clear();
            Result = null;
            ResultOptions = null;
            WindowSetByUser = false;
            OnFilesChanged();
        }

        // ===================================================================== export helpers

        // WindowFileLabel
        public string WindowFileLabel()
        {
            var o = Result.Options;
            return o.From is YearMonth f && o.To is YearMonth t
                ? $"{f.Year}-{f.Month.ToString("00", CultureInfo.InvariantCulture)} - {t.Year}-{t.Month.ToString("00", CultureInfo.InvariantCulture)}"
                : "";
        }

        // ClientCompanyName
        public string ClientCompanyName() =>
            Imports().Where(i => !i.Failed && !string.IsNullOrWhiteSpace(i.CompanyName)).OrderBy(i => i.Side).Select(i => i.CompanyName).FirstOrDefault();
    }
}
