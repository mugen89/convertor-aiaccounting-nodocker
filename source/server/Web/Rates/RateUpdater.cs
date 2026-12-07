using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SchetiSalesConvertor.Web.Rates
{
    // Pages taken / pages to take.
    public readonly record struct RateProgress(int Done, int Total);

    //   Added     — days that became known;
    //   Missing   — wanted days still not known: not published yet, or not taken;
    //   Failure   — what stopped it; null when nothing did;
    //   Cancelled — the admin stopped it.
    public sealed record RateUpdate(int Added, int Missing, RateException Failure = null, bool Cancelled = false);

    // Takes the tables of some days and keeps them. The newest day is asked for
    // first: it says whether the source answers and which table is its last.
    // Whatever was taken before a failure is kept, so the next time goes on from
    // there. (The spin-off's RateUpdater; a plain object for the lock — .NET 8.)
    public sealed class RateUpdater
    {
        private const int AtOnce = 4;   // polite to the site
        private const int Attempts = 3;
        private const int GiveUpAfter = 4;

        private readonly IRateSource _source;
        private readonly IRateStore _store;
        private readonly TimeSpan _pause;

        //   source — where the tables are taken from; store — where they are
        //   kept; pause — how long to wait before asking again for a page that
        //   failed, longer every time.
        public RateUpdater(IRateSource source, IRateStore store, TimeSpan? pause = null)
        {
            _source = source;
            _store = store;
            _pause = pause ?? TimeSpan.FromSeconds(1.5);
        }

        //   days — whose rates are wanted; today — no day after it is asked for;
        //   progress — told after every page; cancel — stops it, what was
        //   taken stays.
        public async Task<RateUpdate> RunAsync(IEnumerable<DateTime> days, DateTime today,
            IProgress<RateProgress> progress = null, CancellationToken cancel = default)
        {
            var wanted = days.Select(d => d.Date).Where(d => d >= RateCalendar.Earliest && d <= today.Date).ToHashSet();
            var run = new Run(_store, wanted);
            var ask = RateCalendar.ToAsk(wanted, run.Known);

            RateException failure = null;
            bool cancelled = false;
            try
            {
                if (ask.Count > 0)
                {
                    progress?.Report(new RateProgress(0, ask.Count));
                    var last = ask[ask.Count - 1];
                    run.Take(last, await GetAsync(last, cancel).ConfigureAwait(false));
                    progress?.Report(new RateProgress(1, ask.Count));

                    failure = await TakeRestAsync(ask.Take(ask.Count - 1), ask.Count, run, progress, cancel).ConfigureAwait(false);

                    // A holiday, and no later table among the answers: the page of today says whether there is one.
                    if (failure == null && run.IsUnsettled && last != today.Date)
                        run.Settle((await GetAsync(today.Date, cancel).ConfigureAwait(false)).Date);
                }
            }
            catch (RateException ex)
            {
                failure = ex;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                cancelled = true;
            }

            run.Finish();
            return new RateUpdate(run.Added, wanted.Count(d => !run.IsKnown(d)), failure, cancelled);
        }

        private async Task<RateException> TakeRestAsync(IEnumerable<DateTime> days, int total, Run run,
            IProgress<RateProgress> progress, CancellationToken cancel)
        {
            RateException failure = null;
            int done = 1, failuresInARow = 0;
            using (var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                try
                {
                    var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = giveUp.Token };
                    await Parallel.ForEachAsync(days, options, async (day, token) =>
                    {
                        giveUp.Token.ThrowIfCancellationRequested();   // the loop itself learns it a little later
                        try
                        {
                            run.Take(day, await GetAsync(day, token).ConfigureAwait(false));
                            Interlocked.Exchange(ref failuresInARow, 0);
                            progress?.Report(new RateProgress(Interlocked.Increment(ref done), total));
                        }
                        catch (RateException ex)
                        {
                            // One page is missed and asked for the next time; several in a row are the end.
                            failure = ex;
                            if (ex.Failure == RateFailure.NoInternet || Interlocked.Increment(ref failuresInARow) >= GiveUpAfter)
                                giveUp.Cancel();
                        }
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    // Given up.
                }
            }
            return failure;
        }

        private async Task<RateTable> GetAsync(DateTime day, CancellationToken cancel)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await _source.GetAsync(day, cancel).ConfigureAwait(false);
                }
                catch (RateException ex) when (ex.Failure != RateFailure.NoInternet && attempt < Attempts)
                {
                    await Task.Delay(TimeSpan.FromTicks(_pause.Ticks * attempt), cancel).ConfigureAwait(false);
                }
            }
        }

        // What one update has taken so far.
        private sealed class Run
        {
            private const int SaveEvery = 12;

            private readonly object _lock = new object();
            private readonly IRateStore _store;
            private readonly HashSet<DateTime> _wanted;
            private readonly Dictionary<DateTime, RateTable> _tables = new Dictionary<DateTime, RateTable>();    // not saved yet, by their own date
            private readonly Dictionary<DateTime, DateTime> _days = new Dictionary<DateTime, DateTime>();        // not saved yet: day → its table
            private readonly Dictionary<DateTime, DateTime> _unsettled = new Dictionary<DateTime, DateTime>();   // day → a table that may not be the last word
            private readonly Dictionary<DateTime, DateTime> _added = new Dictionary<DateTime, DateTime>();       // everything that became known: day → its table
            private DateTime? _latest;
            private bool _broken;

            public Run(IRateStore store, HashSet<DateTime> wanted)
            {
                _store = store;
                _wanted = wanted;
                _latest = store.Latest();
                Known = store.Days();
            }

            public IReadOnlySet<DateTime> Known { get; }
            public int Added => _added.Count;
            public bool IsKnown(DateTime day) => Known.Contains(day) || _added.ContainsKey(day);

            public bool IsUnsettled
            {
                get { lock (_lock) return _unsettled.Count > 0; }
            }

            public void Take(DateTime day, RateTable table)
            {
                lock (_lock)
                {
                    if (_broken) return;
                    _tables[table.Date] = table;
                    _unsettled[day] = table.Date;
                    Add(table.Date, table.Date);
                    SettleUpTo(table.Date);
                    if (_tables.Count >= SaveEvery) Save();
                }
            }

            // There is a table of that day, so the days before it have got theirs.
            public void Settle(DateTime latest)
            {
                lock (_lock) SettleUpTo(latest);
            }

            // The weekends get the table of their Friday, and everything is kept.
            public void Finish()
            {
                lock (_lock)
                {
                    foreach (var day in _wanted.Where(RateCalendar.IsWeekend).OrderBy(d => d).ToList())
                    {
                        if (IsKnown(day)) continue;
                        DateTime added;
                        DateTime? before = _added.TryGetValue(day.AddDays(-1), out added) ? added : _store.TableOf(day.AddDays(-1));
                        if (before != null) Add(day, before.Value);
                    }
                    Save();
                }
            }

            private void SettleUpTo(DateTime latest)
            {
                if (_latest == null || latest > _latest) _latest = latest;
                foreach (var pair in _unsettled.ToList())
                {
                    if (!RateCalendar.IsFinal(pair.Key, pair.Value, _latest.Value)) continue;
                    _unsettled.Remove(pair.Key);
                    foreach (var between in RateCalendar.Days(pair.Value, pair.Key)) Add(between, pair.Value);   // no other table since then
                }
            }

            private void Add(DateTime day, DateTime table)
            {
                if (IsKnown(day)) return;
                _days[day] = _added[day] = table;
            }

            private void Save()
            {
                if (_tables.Count == 0 && _days.Count == 0) return;
                _broken = true;   // until it succeeds: what cannot be kept once is not tried by every page after it
                _store.Save(_tables.Values.ToList(), new Dictionary<DateTime, DateTime>(_days));
                _broken = false;
                _tables.Clear();
                _days.Clear();
            }
        }
    }
}
