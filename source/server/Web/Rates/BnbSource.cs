using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace SchetiSalesConvertor.Web.Rates
{
    // The tables of the Bulgarian National Bank, from its own site (2026-12-07,
    // the owner: the rates are taken from the official source, bnb.bg). Its page
    // „Валутни курсове на чуждестранни валути" has a search by date, and the
    // search's own download (type=XML) is one small file per day: since
    // 01.01.2026 the ECB's reference rates of the euro, before that the rates of
    // the lev (back to 2000 and further). Anonymous: the only thing sent is the
    // day.
    //
    // BNB answers only for a day it published a table on. A weekend, a holiday
    // (02.01.2026, 03.03, the Orthodox Easter, a holiday moved to a Monday…) and
    // a day whose table is not out yet get a page „Няма данни по избраните
    // критерии" instead of the file. The engine wants the table IN FORCE on a
    // day (on a Sunday Friday's; in the morning yesterday's), so on that answer
    // the day before is asked, back to MaxBack days.
    //
    // One request at a time, a second apart: the site's protection refuses a
    // burst. On 2026-12-07 four at a time — about 13 a second — were refused
    // after some 270 files, the whole site for this server for a while, with a
    // page „This page can't be displayed … incident ID"; one at a time, a few
    // tenths of a second apart, never were (340 in a row). The updater's four
    // workers wait for each other here. A year is about 260 requests, some five
    // minutes; the daily update a handful.
    //
    // After a refusal the site is left alone for RestAfterRefusal: every page
    // the running download still wants fails at once, without a request. The
    // daily update tries again at its next check (every 30 minutes), with one
    // request first.
    //
    // Checked on 2026-12-07 against the 233 tables of 01.01–06.12.2026 the
    // engine had taken before: every date, currency, unit and rate the same, and
    // no table on any of the weekends or on the nine weekday holidays.
    public sealed class BnbSource : IRateSource, IDisposable
    {
        public const string SiteName = "БНБ (bnb.bg)";
        internal const string Site = "Сайтът на БНБ (bnb.bg)";
        private const string Page = "https://www.bnb.bg/Statistics/StExternalSector/StExchangeRates/StERForeignCurrencies/index.htm";
        private const string Client = "Mozilla/5.0 (compatible; currency-rates)";

        // Days in a row without a table: Christmas with a weekend and a holiday
        // moved to the Monday is six.
        private const int MaxBack = 14;

        private static readonly TimeSpan Gap = TimeSpan.FromSeconds(1);                 // from one answer to the next request
        private static readonly TimeSpan RestAfterRefusal = TimeSpan.FromMinutes(20);

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly HttpClient _http;
        private readonly SemaphoreSlim _one = new SemaphoreSlim(1, 1);
        private DateTime _next = DateTime.MinValue;           // UTC: the earliest the next request may go
        private DateTime _refusedUntil = DateTime.MinValue;   // UTC: no request before it

        public string Name => SiteName;

        public BnbSource(HttpMessageHandler handler = null)
        {
            _http = new HttpClient(handler ?? new SocketsHttpHandler
            {
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(10),
            })
            {
                Timeout = TimeSpan.FromSeconds(25),
                MaxResponseContentBufferSize = 4_000_000,   // the file is 9 KB, the page "no data" 100 KB
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(Client);
        }

        // The address of one day's file — the search form's own download.
        public static string Address(DateTime day)
        {
            return Page + "?downloadOper=true&group1=first" +
                   "&firstDays=" + day.ToString("dd", Inv) + "&firstMonths=" + day.ToString("MM", Inv) + "&firstYear=" + day.ToString("yyyy", Inv) +
                   "&search=true&showChart=false&showChartButton=false&type=XML";
        }

        public async Task<RateTable> GetAsync(DateTime day, CancellationToken cancel)
        {
            for (int back = 0; back <= MaxBack; back++)
            {
                var table = await PublishedOnAsync(day.Date.AddDays(-back), cancel).ConfigureAwait(false);
                if (table != null) return table;
            }
            throw new RateException(RateFailure.BadPage, Site + " не дава курсове за нито един от " + (MaxBack + 1) + " дни до " +
                                                         day.ToString("dd.MM.yyyy", Inv) + " — може търсенето по дата на сайта да е променено.");
        }

        // The table published on that very day; null when BNB says there is none.
        private async Task<RateTable> PublishedOnAsync(DateTime day, CancellationToken cancel)
        {
            var table = BnbFile.Parse(await FetchAsync(Address(day), cancel).ConfigureAwait(false));
            // The search by one date gives that date's table or none — anything else is not understood.
            if (table != null && table.Date != day.Date)
                throw new RateException(RateFailure.BadPage, Site + " отговори с курсове за " + table.Date.ToString("dd.MM.yyyy", Inv) +
                                                             ", а са поискани за " + day.ToString("dd.MM.yyyy", Inv) + ".");
            return table;
        }

        // One request, when its turn has come.
        private async Task<string> FetchAsync(string address, CancellationToken cancel)
        {
            await _one.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (DateTime.UtcNow < _refusedUntil) throw Refused();
                var wait = _next - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel).ConfigureAwait(false);

                string text;
                try
                {
                    using (var response = await _http.GetAsync(address, cancel).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                            throw new RateException(RateFailure.SiteDown, Site + " отговори с грешка " + (int)response.StatusCode + ". Опитайте отново по-късно.");
                        text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
                    }
                }
                catch (HttpRequestException ex)
                {
                    throw Why(ex);
                }
                catch (TaskCanceledException ex) when (!cancel.IsCancellationRequested)
                {
                    throw Why(ex);   // it took too long
                }
                finally
                {
                    _next = DateTime.UtcNow + Gap;
                }

                if (BnbFile.IsRefusal(text))
                {
                    _refusedUntil = DateTime.UtcNow + RestAfterRefusal;
                    throw Refused();
                }
                return text;
            }
            finally
            {
                _one.Release();
            }
        }

        private static RateException Refused()
        {
            return new RateException(RateFailure.SiteDown, Site + " временно отказва заявките на този сървър (защитата на сайта срещу много заявки). " +
                                                           "Опитайте отново по-късно — изтеглените дотук курсове са запазени.");
        }

        private static RateException Why(Exception ex)
        {
            return NetworkInterface.GetIsNetworkAvailable()
                ? new RateException(RateFailure.SiteDown, Site + " не отговаря. Опитайте отново по-късно.", ex)
                : new RateException(RateFailure.NoInternet, "Сървърът няма връзка с интернет — курсовете не могат да бъдат изтеглени.", ex);
        }

        public void Dispose()
        {
            _http.Dispose();
            _one.Dispose();
        }
    }

    // Reads bnb.bg's file of one day: ROWSET of ROW, UTF-8. The first ROW
    // (GOLD 0) is the header — the title with the date and the words over the
    // columns; every currency is a ROW with GOLD 1 (CODE, NAME_, RATE,
    // REVERSERATE, and RATIO — the units — in the tables of the lev); GOLD 2 is
    // the gold. Which way round the rates are, the header says: „Лева (BGN)"
    // over RATE — leva for the units, before 2026; „Чуждестранна валута за едно
    // евро" — units for one euro, since. A file that is not certainly
    // understood is refused — a wrong rate is worse than none.
    public static class BnbFile
    {
        // BNB's page for a day without a table.
        public const string NoData = "Няма данни по избраните критерии";

        // The first table in euro.
        public static readonly DateTime EuroSince = new DateTime(2026, 1, 1);

        private const int FewestRows = 5;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly Regex TitleDate = new Regex(@"(\d{1,2}\.\d{1,2}\.\d{4})\s*$", RegexOptions.Compiled);
        private static readonly Regex PageTitle = new Regex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        // The site's protection refusing the request (a small page, HTTP 200):
        // „This page can't be displayed. Contact support for additional
        // information. The incident ID is: …".
        public static bool IsRefusal(string text)
        {
            string body = text ?? "";
            return body.IndexOf("incident ID", StringComparison.OrdinalIgnoreCase) >= 0
                || body.IndexOf("can't be displayed", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The table in the file; null for BNB's page "no data on that day".
        public static RateTable Parse(string text)
        {
            string body = (text ?? "").TrimStart('﻿', ' ', '\t', '\r', '\n');
            if (!body.StartsWith("<?xml", StringComparison.Ordinal) && !body.StartsWith("<ROWSET", StringComparison.Ordinal))
            {
                if (body.IndexOf(NoData, StringComparison.Ordinal) >= 0) return null;
                var pageTitle = PageTitle.Match(body);
                string name = pageTitle.Success ? RateText.Clean(WebUtility.HtmlDecode(pageTitle.Groups[1].Value)) : "";
                if (name.Length > 80) name = name.Substring(0, 80) + "…";
                throw Refuse("вместо файла с курсове дойде друга страница" + (name.Length > 0 ? " („" + name + "“)" : ""));
            }

            XElement root;
            try
            {
                // Nothing in the file is followed: no DTD, no outside entities.
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
                using (var reader = XmlReader.Create(new StringReader(body), settings))
                    root = XDocument.Load(reader).Root;
            }
            catch (XmlException)
            {
                throw Refuse("файлът не се чете");
            }

            var rows = root != null && root.Name.LocalName == "ROWSET" ? root.Elements("ROW").ToList() : new List<XElement>();
            if (rows.Count < 2 || Field(rows[0], "GOLD") != "0") throw Refuse("във файла няма таблица с курсове");

            var head = rows[0];
            DateTime date;
            var title = TitleDate.Match(Field(head, "TITLE"));
            if (!title.Success || !DateTime.TryParseExact(title.Groups[1].Value, "d.M.yyyy", Inv, DateTimeStyles.None, out date))
                throw Refuse("в заглавието няма дата");

            string currency = CurrencyOf(Field(head, "RATE"));
            if (currency == null) throw Refuse("не е ясно в лева или за едно евро са курсовете");
            if ((currency == Currencies.Euro) != (date >= EuroSince))
                throw Refuse((currency == Currencies.Euro ? "курсове за едно евро" : "курсове в лева") + " за " + date.ToString("dd.MM.yyyy", Inv));

            var read = new List<RateRow>();
            foreach (var row in rows.Skip(1))
            {
                if (Field(row, "GOLD") != "1") continue;   // 2: the gold
                string code = Field(row, "CODE").ToUpperInvariant();
                if (!Currencies.IsCode(code)) continue;

                DateTime rowDate;
                if (!DateTime.TryParseExact(Field(row, "CURR_DATE"), "d.M.yyyy", Inv, DateTimeStyles.None, out rowDate) || rowDate != date)
                    throw Refuse("курсът на " + code + " е с друга дата");

                // No RATIO in the tables in euro: the rate is for one unit.
                decimal? units = row.Element("RATIO") == null ? 1m : Number(Field(row, "RATIO"));
                decimal? rate = Number(Field(row, "RATE")), reverse = Number(Field(row, "REVERSERATE"));
                if (units > 0m && rate > 0m && reverse != null)
                    read.Add(new RateRow(code, Field(row, "NAME_"), units.Value, rate.Value, reverse.Value));
            }
            read = read.GroupBy(r => r.Code).Select(g => g.First()).ToList();

            string doubt = Doubt(currency, read);
            if (doubt != null) throw Refuse(doubt);
            return new RateTable(date, currency, read);
        }

        private static RateException Refuse(string why)
        {
            return new RateException(RateFailure.BadPage, BnbSource.Site + " отговори, но файлът с курсовете не е в очаквания вид: " + why +
                                                          ". Курсовете, които вече са изтеглени, не са променени.");
        }

        private static string Field(XElement row, string name)
        {
            return RateText.Clean(row.Element(name)?.Value ?? "");
        }

        // The words over RATE.
        private static string CurrencyOf(string rateHeader)
        {
            string h = rateHeader.ToLowerInvariant();
            if (h.Contains("(bgn)") || h.StartsWith("лева", StringComparison.Ordinal)) return Currencies.Lev;
            if (h.Contains("за едно евро")) return Currencies.Euro;
            return null;
        }

        // A currency that is not quoted on a day has no numbers there.
        private static decimal? Number(string text)
        {
            decimal n;
            return decimal.TryParse(text.Replace(" ", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, Inv, out n)
                ? n
                : (decimal?)null;
        }

        // Currencies that say whether a table is the right way round: units for
        // one euro — in a table of the lev through its fixed rate, 1.95583
        // (since 1999; the tables of BNB have no row for the euro then).
        private static readonly Dictionary<string, (decimal Least, decimal Most)> PerEuro = new Dictionary<string, (decimal, decimal)>
        {
            ["DKK"] = (6.5m, 8.5m),   // tied to the euro
            ["CZK"] = (10m, 100m),
            ["HUF"] = (100m, 2000m),
            ["JPY"] = (20m, 1000m),
        };

        private static string Doubt(string currency, List<RateRow> rows)
        {
            if (rows.Count < FewestRows) return "таблицата е празна";

            // The reverse rate has few digits (0.00005122 for a rupiah), so the difference may be bigger there.
            foreach (var row in rows)
                if (row.Reverse > 0m && Math.Abs(row.Rate * row.Reverse / row.Units - 1m) > 0.02m + 0.000001m / row.Reverse)
                    return "курсът и обратният курс на " + row.Code + " не си съответстват";

            var known = rows.Where(r => PerEuro.ContainsKey(r.Code)).ToList();
            bool right = known.Count > 0 && known.TrueForAll(r =>
            {
                decimal perEuro = r.PerEuro(currency);
                return perEuro >= PerEuro[r.Code].Least && perEuro <= PerEuro[r.Code].Most;
            });
            return right ? null : currency == Currencies.Euro ? "курсовете не са за едно евро" : "курсовете не са в лева за единици валута";
        }
    }
}
