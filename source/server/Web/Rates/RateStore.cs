using System;
using System.Collections.Generic;
using System.Linq;
using Npgsql;
using NpgsqlTypes;
using SchetiSalesConvertor.Web.Auth;

namespace SchetiSalesConvertor.Web.Rates
{
    // The exchange rates in the database — the core schema, shared by every
    // account (rates are the same for everybody):
    //
    //   rate_tables     — what the source published for one day (its own date)
    //                     and in which currency (EUR since 2026, BGN before);
    //   rates           — the currencies of a table: units, rate, reverse rate;
    //   rate_days       — every day whose rates are known, with the table it
    //                     takes them from (a Sunday: Friday's);
    //   rate_currencies — the codes and their Bulgarian names.
    //
    // Created with the account tables (CoreDb.Initialize), additive. What was
    // read stays in memory — a conversion asks for many documents' rates — and
    // a save refreshes it. Used from the background download and from requests
    // at the same time, hence the lock.
    public sealed class RateStore : IRateStore
    {
        public static readonly RateStore Instance = new RateStore();

        public const string Schema = @"
-- exchange rates (Web/Rates, 2026-12-06): БНБ's tables (bnb.bg) — since 2026 the ECB's reference rates of the euro
CREATE TABLE IF NOT EXISTS rate_tables (
    date     DATE        PRIMARY KEY,               -- the day the table itself says it is for
    currency TEXT        NOT NULL,                  -- EUR, or BGN before 2026
    fetched  TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS rates (
    date    DATE    NOT NULL REFERENCES rate_tables(date) ON DELETE CASCADE,
    code    TEXT    NOT NULL,
    units   NUMERIC NOT NULL,
    rate    NUMERIC NOT NULL,                       -- EUR table: units of the currency for 1 EUR; BGN table: leva for the units
    reverse NUMERIC NOT NULL,
    PRIMARY KEY (date, code)
);
-- every day whose rates are known, and the table it takes them from: a Sunday has Friday's
CREATE TABLE IF NOT EXISTS rate_days (
    day  DATE PRIMARY KEY,
    date DATE NOT NULL REFERENCES rate_tables(date) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS rate_currencies (
    code TEXT PRIMARY KEY,
    name TEXT NOT NULL
);";

        private sealed class Table
        {
            public string Currency;
            public Dictionary<string, RateRow> Rows;
        }

        private readonly object _lock = new object();
        private readonly Dictionary<DateTime, Table> _tables = new Dictionary<DateTime, Table>();
        private Dictionary<DateTime, DateTime> _days;   // day → its table; replaced, never changed

        private RateStore()
        {
        }

        private static NpgsqlParameter DateParam(string name, DateTime value)
        {
            return new NpgsqlParameter(name, NpgsqlDbType.Date) { Value = value.Date };
        }

        // ----- what the rules and the pages ask -----

        // The rate of a currency on a day; null when it is not known.
        public ExchangeRate Find(string currency, DateTime day)
        {
            string code = Currencies.Normalise(currency);
            DateTime? published = TableOf(day);
            if (published == null) return null;
            var table = Load(published.Value);
            RateRow row;
            return table != null && table.Rows.TryGetValue(code, out row)
                ? new ExchangeRate(code, day.Date, published.Value, row.PerEuro(table.Currency))
                : null;
        }

        public bool Knows(DateTime day)
        {
            return Known().ContainsKey(day.Date);
        }

        public IReadOnlySet<DateTime> Days()
        {
            return Known().Keys.ToHashSet();
        }

        public DateTime? TableOf(DateTime day)
        {
            DateTime table;
            return Known().TryGetValue(day.Date, out table) ? table : (DateTime?)null;
        }

        public DateTime? Latest()
        {
            var days = Known();
            return days.Count > 0 ? days.Values.Max() : (DateTime?)null;
        }

        public DateTime? FirstDay()
        {
            var days = Known();
            return days.Count > 0 ? days.Keys.Min() : (DateTime?)null;
        }

        public DateTime? LastDay()
        {
            var days = Known();
            return days.Count > 0 ? days.Keys.Max() : (DateTime?)null;
        }

        public int DayCount => Known().Count;

        // The rates of a day, by code; none when it is not known.
        public IReadOnlyList<RateLine> RatesOf(DateTime day)
        {
            DateTime? published = TableOf(day);
            if (published == null) return new List<RateLine>();
            var table = Load(published.Value);
            if (table == null) return new List<RateLine>();
            return table.Rows.Values.OrderBy(r => r.Code, StringComparer.Ordinal)
                        .Select(r => new RateLine(day.Date, r.Code, r.Name, table.Currency, r.Units, r.Rate, r.Reverse, published.Value))
                        .ToList();
        }

        // Every currency there has been, by code.
        public IReadOnlyList<KeyValuePair<string, string>> CurrencyList()
        {
            var list = new List<KeyValuePair<string, string>>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT code, name FROM rate_currencies ORDER BY code;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) list.Add(new KeyValuePair<string, string>(r.GetString(0), r.GetString(1)));
            }
            return list;
        }

        // The rate of a currency on every known day in [from, to], the oldest first.
        public IReadOnlyList<RateLine> History(string currency, DateTime from, DateTime to)
        {
            string code = Currencies.Normalise(currency);
            var list = new List<RateLine>();
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
SELECT d.day, d.date, t.currency, r.units, r.rate, r.reverse, COALESCE(n.name, '')
FROM rate_days d
JOIN rate_tables t ON t.date = d.date
JOIN rates r ON r.date = d.date AND r.code = @code
LEFT JOIN rate_currencies n ON n.code = r.code
WHERE d.day BETWEEN @from AND @to
ORDER BY d.day;";
                cmd.Parameters.AddWithValue("@code", code);
                cmd.Parameters.Add(DateParam("@from", from));
                cmd.Parameters.Add(DateParam("@to", to));
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new RateLine(r.GetDateTime(0).Date, code, r.GetString(6), r.GetString(2),
                                              r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), r.GetDateTime(1).Date));
            }
            return list;
        }

        // The first and the last day a currency has a rate on.
        public DayRange? SpanOf(string currency)
        {
            using (var conn = CoreDb.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT MIN(d.day), MAX(d.day) FROM rate_days d JOIN rates r ON r.date = d.date AND r.code = @code;";
                cmd.Parameters.AddWithValue("@code", Currencies.Normalise(currency));
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read() || r.IsDBNull(0)) return null;
                    return new DayRange(r.GetDateTime(0).Date, r.GetDateTime(1).Date);
                }
            }
        }

        // ----- the download -----

        public void Save(IReadOnlyCollection<RateTable> tables, IReadOnlyDictionary<DateTime, DateTime> days)
        {
            using (var conn = CoreDb.Open())
            using (var tx = conn.BeginTransaction())
            {
                foreach (var table in tables)
                {
                    Exec(conn, tx, "INSERT INTO rate_tables (date, currency, fetched) VALUES (@date, @currency, now()) " +
                                   "ON CONFLICT (date) DO UPDATE SET currency = EXCLUDED.currency, fetched = now();",
                         DateParam("@date", table.Date), new NpgsqlParameter("@currency", table.Currency));
                    Exec(conn, tx, "DELETE FROM rates WHERE date = @date;", DateParam("@date", table.Date));
                    foreach (var row in table.Rows)
                    {
                        Exec(conn, tx, "INSERT INTO rates (date, code, units, rate, reverse) VALUES (@date, @code, @units, @rate, @reverse);",
                             DateParam("@date", table.Date), new NpgsqlParameter("@code", row.Code),
                             new NpgsqlParameter("@units", row.Units), new NpgsqlParameter("@rate", row.Rate),
                             new NpgsqlParameter("@reverse", row.Reverse));
                        if (!string.IsNullOrWhiteSpace(row.Name))
                            Exec(conn, tx, "INSERT INTO rate_currencies (code, name) VALUES (@code, @name) " +
                                           "ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name WHERE rate_currencies.name <> EXCLUDED.name;",
                                 new NpgsqlParameter("@code", row.Code), new NpgsqlParameter("@name", row.Name));
                    }
                }

                foreach (var pair in days)
                    Exec(conn, tx, "INSERT INTO rate_days (day, date) VALUES (@day, @date) ON CONFLICT (day) DO UPDATE SET date = EXCLUDED.date;",
                         DateParam("@day", pair.Key), DateParam("@date", pair.Value));
                tx.Commit();
            }

            lock (_lock)
            {
                foreach (var table in tables) _tables.Remove(table.Date);
                if (_days == null) return;
                var all = new Dictionary<DateTime, DateTime>(_days);
                foreach (var pair in days) all[pair.Key] = pair.Value;
                _days = all;
            }
        }

        private static void Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, params NpgsqlParameter[] ps)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                foreach (var p in ps) cmd.Parameters.Add(p);
                cmd.ExecuteNonQuery();
            }
        }

        // ----- what is in memory -----

        private Dictionary<DateTime, DateTime> Known()
        {
            lock (_lock)
            {
                if (_days != null) return _days;
                var map = new Dictionary<DateTime, DateTime>();
                using (var conn = CoreDb.Open())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT day, date FROM rate_days;";
                    using (var r = cmd.ExecuteReader())
                        while (r.Read()) map[r.GetDateTime(0).Date] = r.GetDateTime(1).Date;
                }
                _days = map;
                return map;
            }
        }

        private Table Load(DateTime published)
        {
            lock (_lock)
            {
                Table loaded;
                if (_tables.TryGetValue(published, out loaded)) return loaded;

                Table table = null;
                using (var conn = CoreDb.Open())
                {
                    string currency = null;
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT currency FROM rate_tables WHERE date = @date;";
                        cmd.Parameters.Add(DateParam("@date", published));
                        currency = cmd.ExecuteScalar() as string;
                    }
                    if (currency != null)
                    {
                        var rows = new Dictionary<string, RateRow>(StringComparer.Ordinal);
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = "SELECT r.code, COALESCE(n.name, ''), r.units, r.rate, r.reverse " +
                                              "FROM rates r LEFT JOIN rate_currencies n ON n.code = r.code WHERE r.date = @date;";
                            cmd.Parameters.Add(DateParam("@date", published));
                            using (var r = cmd.ExecuteReader())
                                while (r.Read())
                                    rows[r.GetString(0)] = new RateRow(r.GetString(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4));
                        }
                        table = new Table { Currency = currency, Rows = rows };
                    }
                }
                if (table != null) _tables[published] = table;
                return table;
            }
        }
    }

    // The rate of a currency on a day, as the pages and the export show it: in
    // the terms of its table, as БНБ published it (2026-12-07, the owner: the
    // euro came on 01.01.2026, the days before it are against the lev — the
    // page had shown them for one euro, worked out through 1.95583, numbers БНБ
    // never published). The conversions take ExchangeRate (Find), not this.
    //   Base      — EUR (since 2026) or BGN (before);
    //   Units     — how many units of the currency the rate is for (in euro: 1);
    //   Rate      — EUR: units of the currency for one euro; BGN: leva for the units;
    //   Reverse   — БНБ's reverse rate as published: BGN — units for one lev
    //               (the page shows it); EUR — euro for one unit (the page
    //               shows 1 / Rate, as before);
    //   Published — the day of the table it is from.
    public sealed record RateLine(DateTime Day, string Code, string Name, string Base, decimal Units, decimal Rate,
                                  decimal Reverse, DateTime Published)
    {
        public bool InLeva => Base == Currencies.Lev;
    }
}
