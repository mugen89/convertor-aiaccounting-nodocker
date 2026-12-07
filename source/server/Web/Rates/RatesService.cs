using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SchetiSalesConvertor.Web.Auth;

namespace SchetiSalesConvertor.Web.Rates
{
    // When the rates are downloaded, and what came of it (2026-12-06, the owner):
    //
    //  * a starting date — 01.01.2026 by default; everything from it until today
    //    that is not there yet is downloaded;
    //  * „Пълно изтегляне" — the admin's button, for when the starting date was
    //    moved back: it runs at once, in the background;
    //  * the daily update — on by default, at 05:00 (Bulgarian time; a setting).
    //    A check every 30 minutes: when the time has come and today's update has
    //    not run yet, it runs. Whether it ran is kept as the day it ran for
    //    (rates_daily_done — "today's update done" is that day being today): a
    //    check that finds it done does nothing else, no page and no database
    //    query (the settings are cached). A failed update leaves it undone, so
    //    the next check tries again.
    //
    // One download at a time, outside the API's lock (ApiPipeline lets one
    // request through at a time; a full year is ~250 pages, a minute or two).
    // The admin's page asks for the progress. At 05:00 today's table is not
    // published yet (the ECB's rates come in the afternoon), so the daily
    // update brings everything up to yesterday; today's comes the next morning
    // — or with the button.
    public static class RatesService
    {
        public const string FromKey = "rates_from";
        public const string AutoKey = "rates_auto";
        public const string TimeKey = "rates_time";
        public const string DailyDoneKey = "rates_daily_done";   // yyyy-MM-dd: the day the daily update ran for
        public const string DailyAtKey = "rates_daily_at";       // when it ran, dd.MM.yyyy HH:mm
        public const string LastKey = "rates_last";              // the last download: when, how, what came of it

        public static readonly DateTime DefaultFrom = new DateTime(2026, 1, 1);
        public static readonly TimeSpan DefaultTime = new TimeSpan(5, 0, 0);
        public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly object Gate = new object();
        private static CancellationTokenSource _running;
        private static RateProgress _progress;
        private static string _runningWhat = "";
        private static DateTime? _lastCheck;
        private static ILogger _log;

        public static IRateSource Source { get; set; } = new KikInfoSource();
        public static IRateStore Store => RateStore.Instance;

        // ----- Bulgarian time -----

        private static readonly TimeZoneInfo Sofia = FindSofia();

        private static TimeZoneInfo FindSofia()
        {
            foreach (string id in new[] { "Europe/Sofia", "FLE Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (Exception) { }
            }
            return TimeZoneInfo.Local;
        }

        public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Sofia);
        public static DateTime Today => Now.Date;

        // ----- settings -----

        public static DateTime From
        {
            get
            {
                DateTime d;
                return DateTime.TryParseExact(CoreSettings.Get(FromKey, ""), "yyyy-MM-dd", Inv, DateTimeStyles.None, out d) ? d : DefaultFrom;
            }
        }

        public static bool Auto => CoreSettings.Get(AutoKey, "1") != "0";

        public static TimeSpan Time
        {
            get
            {
                TimeSpan t;
                return TimeSpan.TryParseExact(CoreSettings.Get(TimeKey, ""), @"hh\:mm", Inv, out t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1)
                    ? t
                    : DefaultTime;
            }
        }

        // Today's update has run (the boolean the half-hourly check looks at).
        public static bool DailyDone => CoreSettings.Get(DailyDoneKey, "") == Today.ToString("yyyy-MM-dd", Inv);

        public static string DailyAt => CoreSettings.Get(DailyAtKey, "");
        public static string LastResult => CoreSettings.Get(LastKey, "");

        public static void Save(DateTime from, bool auto, TimeSpan time)
        {
            CoreSettings.Set(FromKey, from.ToString("yyyy-MM-dd", Inv));
            CoreSettings.Set(AutoKey, auto ? "1" : "0");
            CoreSettings.Set(TimeKey, time.ToString(@"hh\:mm", Inv));
        }

        // ----- what there is -----

        public static bool IsRunning
        {
            get { lock (Gate) return _running != null; }
        }

        public static RateProgress Progress
        {
            get { lock (Gate) return _progress; }
        }

        public static string RunningWhat
        {
            get { lock (Gate) return _runningWhat; }
        }

        public static DateTime? LastCheck
        {
            get { lock (Gate) return _lastCheck; }
        }

        // ----- by itself -----

        // Program.cs: a minute after the start, then every 30 minutes.
        public static void Start(ILogger log)
        {
            _log = log;
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                while (true)
                {
                    try
                    {
                        await CheckDailyAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _log?.LogWarning("Exchange rates: {Message}", ex.Message);
                    }
                    await Task.Delay(CheckEvery).ConfigureAwait(false);
                }
            });
        }

        // The half-hourly check. Returns whether it started the update.
        public static async Task<bool> CheckDailyAsync()
        {
            lock (Gate) _lastCheck = Now;
            if (!Auto || DailyDone) return false;            // the boolean: nothing to do, nothing asked
            if (Now.TimeOfDay < Time) return false;
            var run = Begin("ежедневно обновяване", daily: true);
            if (run == null) return false;                    // the admin's download is running
            await RunAsync(run).ConfigureAwait(false);
            return true;
        }

        // ----- with the button -----

        // „Пълно изтегляне": everything from the starting date until today that
        // is not there. False when a download is running already.
        public static bool StartFull()
        {
            var run = Begin("пълно изтегляне");
            if (run == null) return false;
            _ = Task.Run(() => RunAsync(run));
            return true;
        }

        // What has been taken so far stays.
        public static void Stop()
        {
            lock (Gate) _running?.Cancel();
        }

        // ----- the download -----

        private sealed class RunTicket
        {
            public CancellationTokenSource Cancel;
            public string What;
            public bool Daily;   // the daily update: a success marks today as done
        }

        private static RunTicket Begin(string what, bool daily = false)
        {
            lock (Gate)
            {
                if (_running != null) return null;
                _running = new CancellationTokenSource();
                _progress = default;
                _runningWhat = what;
                return new RunTicket { Cancel = _running, What = what, Daily = daily };
            }
        }

        private static async Task<RateUpdate> RunAsync(RunTicket run)
        {
            RateUpdate result = null;
            DateTime started = Now;
            string error = null;
            try
            {
                var progress = new SyncProgress(p =>
                {
                    lock (Gate) _progress = p;
                });
                var updater = new RateUpdater(Source, Store);
                result = await updater.RunAsync(RateCalendar.Days(From, Today), Today, progress, run.Cancel.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // the database, most likely: what was kept before that is there all the same
                error = ex.Message;
                _log?.LogWarning("Exchange rates: {Message}", ex.Message);
            }

            // What came of it is written before the download counts as ended, so
            // whoever sees it ended sees its result (and today's mark) too.
            try
            {
                string text = started.ToString("dd.MM.yyyy HH:mm", Inv) + " (" + run.What + "): " + (error != null ? "грешка — " + error : Text(result));
                _log?.LogInformation("Exchange rates — {Text}", text);
                CoreSettings.Set(LastKey, text);
                if (run.Daily && error == null && result.Failure == null && !result.Cancelled)
                {
                    CoreSettings.Set(DailyDoneKey, Today.ToString("yyyy-MM-dd", Inv));
                    CoreSettings.Set(DailyAtKey, Now.ToString("dd.MM.yyyy HH:mm", Inv));
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning("Exchange rates: {Message}", ex.Message);
            }
            finally
            {
                lock (Gate)
                {
                    _running = null;
                    _runningWhat = "";
                }
                run.Cancel.Dispose();
            }
            return error != null ? null : result;
        }

        // What came of a download, in a line.
        public static string Text(RateUpdate r)
        {
            string text = r.Added > 0 ? "изтеглени курсове за " + r.Added + (r.Added == 1 ? " ден" : " дни") : "няма нови курсове";
            if (r.Missing > 0 && r.Failure == null && !r.Cancelled)
                text += r.Missing == 1 && !Store.Days().Contains(Today)
                    ? "; днешните още не са публикувани"
                    : "; без курс остават " + r.Missing + " дни — още не са публикувани";
            if (r.Cancelled) text += "; спряно — останалото ще се изтегли при следващото обновяване";
            if (r.Failure != null) text += "; спря: " + r.Failure.Message;
            return text;
        }

        // Progress<T> posts to a synchronisation context; a server has none that
        // matters, and the report must land before the next page.
        private sealed class SyncProgress : IProgress<RateProgress>
        {
            private readonly Action<RateProgress> _report;
            public SyncProgress(Action<RateProgress> report) { _report = report; }
            public void Report(RateProgress value) { _report(value); }
        }

        // The admin's page: settings, the days there are, the download.
        public static object Dto()
        {
            var store = RateStore.Instance;
            var ranges = RateCalendar.Ranges(store.Days());
            DateTime? latest = store.Latest();
            var p = Progress;
            return new
            {
                from = From.ToString("yyyy-MM-dd", Inv),
                auto = Auto,
                time = Time.ToString(@"hh\:mm", Inv),
                defaults = new { from = DefaultFrom.ToString("yyyy-MM-dd", Inv), time = DefaultTime.ToString(@"hh\:mm", Inv) },
                today = Today.ToString("yyyy-MM-dd", Inv),
                now = Now.ToString("dd.MM.yyyy HH:mm", Inv),
                dailyDone = DailyDone,
                dailyAt = DailyAt,
                lastCheck = LastCheck?.ToString("dd.MM.yyyy HH:mm", Inv),
                checkMinutes = (int)CheckEvery.TotalMinutes,
                running = IsRunning,
                runningWhat = RunningWhat,
                progress = new { done = p.Done, total = p.Total },
                last = LastResult,
                days = store.DayCount,
                daysText = RateCalendar.DaysText(ranges),
                first = store.FirstDay()?.ToString("yyyy-MM-dd", Inv),
                lastDay = store.LastDay()?.ToString("yyyy-MM-dd", Inv),
                latest = latest?.ToString("yyyy-MM-dd", Inv),
                missingFromStart = MissingDays(),
                source = Source.Name,
            };
        }

        // Days from the starting date until yesterday that have no rate yet —
        // what „Пълно изтегляне" would fetch (today's may not be out).
        public static int MissingDays()
        {
            var known = RateStore.Instance.Days();
            DateTime until = Today.AddDays(-1);
            if (until < From) return 0;
            return RateCalendar.Days(From, until).Count(d => !known.Contains(d));
        }
    }
}
