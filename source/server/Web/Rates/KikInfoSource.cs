using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SchetiSalesConvertor.Web.Rates
{
    // The tables of kik-info.com — the rates of БНБ (since 2026 the ECB's
    // reference rates of the euro), one page per day. Anonymous: the only thing
    // sent is the day (the spin-off's KikInfoSource; here no "is the internet
    // there" probe to a third site — a failure is reported as the site's).
    public sealed class KikInfoSource : IRateSource, IDisposable
    {
        public const string Host = "kik-info.com";
        private const string Page = "https://" + Host + "/spravochnik/currency-rates.php?date=";
        private const string Client = "Mozilla/5.0 (compatible; currency-rates)";

        private readonly HttpClient _http;

        public string Name => Host;

        public KikInfoSource(HttpMessageHandler handler = null)
        {
            _http = new HttpClient(handler ?? new SocketsHttpHandler
            {
                UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(10),
            })
            {
                Timeout = TimeSpan.FromSeconds(25),
                MaxResponseContentBufferSize = 4_000_000,   // the page is 100 KB
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(Client);
        }

        public async Task<RateTable> GetAsync(DateTime day, CancellationToken cancel)
        {
            RateTable table;
            try
            {
                using (var response = await _http.GetAsync(Page + day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new RateException(RateFailure.SiteDown, Host + " отговори с грешка " + (int)response.StatusCode + ". Опитайте отново по-късно.");
                    table = KikInfoPage.Parse(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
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

            // It shows the last table there is, never a later one.
            if (table.Date > day.Date)
                throw new RateException(RateFailure.BadPage, Host + " отговори с курсове за " + table.Date.ToString("dd.MM.yyyy") +
                                                             ", а са поискани за " + day.ToString("dd.MM.yyyy") + ".");
            return table;
        }

        private static RateException Why(Exception ex)
        {
            return NetworkInterface.GetIsNetworkAvailable()
                ? new RateException(RateFailure.SiteDown, Host + " не отговаря. Опитайте отново по-късно.", ex)
                : new RateException(RateFailure.NoInternet, "Сървърът няма връзка с интернет — курсовете не могат да бъдат изтеглени.", ex);
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }

    // Reads kik-info.com's page „Валутни курсове". The date is the one in its
    // title, not the one asked for: for a Sunday, for today before the
    // publication and for any day to come the page shows the last table there
    // is. A page that is not certainly understood is refused — a wrong rate is
    // worse than none. (The spin-off's KikInfoPage, unchanged in what it does.)
    public static class KikInfoPage
    {
        private const int FewestRows = 5;

        private static readonly Regex Title = new Regex(@"Валутни\s+курсове\s+за\s+(\d{1,2}\.\d{1,2}\.\d{4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Table = new Regex(@"<table\b.*?</table>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Row = new Regex(@"<tr\b.*?</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Cell = new Regex(@"<t[hd]\b([^>]*)>(.*?)</t[hd]>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex Tag = new Regex(@"<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex ColumnSpan = new Regex(@"colspan\s*=\s*[""']?(\d{1,2})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TableCurrency = new Regex(@"\((EUR|BGN)\)", RegexOptions.Compiled);

        public static RateTable Parse(string html)
        {
            var title = Title.Match(html ?? "");
            DateTime date;
            if (!title.Success || !DateTime.TryParseExact(title.Groups[1].Value, "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                throw Refuse("на нея няма дата");

            foreach (Match table in Table.Matches(html))
            {
                var rows = Row.Matches(table.Value).Cast<Match>().Select(r => Cells(r.Value)).ToList();
                int header = rows.FindIndex(r => Columns.Of(r) != null);
                if (header < 0) continue;

                var columns = Columns.Of(rows[header]);
                var read = rows.Skip(header + 1).Select(r => ReadRow(r, columns)).Where(r => r != null)
                               .GroupBy(r => r.Code).Select(g => g.First()).ToList();
                string doubt = Doubt(columns.Currency, read);
                if (doubt != null) throw Refuse(doubt);
                return new RateTable(date, columns.Currency, read);
            }

            throw Refuse("на нея няма таблица с курсове");
        }

        private static RateException Refuse(string why)
        {
            return new RateException(RateFailure.BadPage, KikInfoSource.Host + " отговори, но страницата не е в очаквания вид: " + why +
                                                          ". Курсовете, които вече са изтеглени, не са променени.");
        }

        // Where the columns are, by the words in the header.
        private sealed class Columns
        {
            public int Code, Rate, Reverse, Units;
            public string Currency;

            public static Columns Of(List<string> header)
            {
                int At(string word) => header.FindIndex(h => h.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

                int code = header.FindIndex(h => string.Equals(h, "код", StringComparison.OrdinalIgnoreCase));
                int rate = header.FindIndex(h => TableCurrency.IsMatch(h));
                int reverse = At("обратен"), units = At("единиц");
                if (code < 1 || rate < 0 || reverse < 0 || units < 0) return null;
                return new Columns
                {
                    Code = code, Rate = rate, Reverse = reverse, Units = units,
                    Currency = TableCurrency.Match(header[rate]).Groups[1].Value,
                };
            }
        }

        private static List<string> Cells(string row)
        {
            var cells = new List<string>();
            foreach (Match cell in Cell.Matches(row))
            {
                cells.Add(RateText.Clean(WebUtility.HtmlDecode(Tag.Replace(cell.Groups[2].Value, " "))));

                // „Валута" stands over two columns.
                var m = ColumnSpan.Match(cell.Groups[1].Value);
                int span = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
                for (int i = 1; i < span; i++) cells.Add("");
            }
            return cells;
        }

        // A currency that is not quoted any more is there with zeros.
        private static RateRow ReadRow(List<string> cells, Columns c)
        {
            if (cells.Count <= Math.Max(Math.Max(c.Code, c.Rate), Math.Max(c.Reverse, c.Units))) return null;
            string code = cells[c.Code].ToUpperInvariant();
            if (!Currencies.IsCode(code)) return null;

            decimal? units = Number(cells[c.Units]), rate = Number(cells[c.Rate]), reverse = Number(cells[c.Reverse]);
            return units > 0m && rate > 0m && reverse != null
                ? new RateRow(code, cells[c.Code - 1], units.Value, rate.Value, reverse.Value)
                : null;
        }

        private static decimal? Number(string text)
        {
            decimal n;
            return decimal.TryParse(text.Replace(" ", "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n) ? n : (decimal?)null;
        }

        // Currencies that say which way round a table in euro is.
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

            // The reverse rate has few digits (0.000050 for a rupiah), so the difference may be bigger there.
            foreach (var row in rows)
                if (row.Reverse > 0m && Math.Abs(row.Rate * row.Reverse / row.Units - 1m) > 0.02m + 0.000001m / row.Reverse)
                    return "курсът и обратният курс на " + row.Code + " не си съответстват";

            if (currency == Currencies.Lev)
                return rows.Any(r => r.Code == Currencies.Euro && r.Units == 1m && r.Rate == Currencies.LevaPerEuro) ? null : "курсът на еврото не е 1.95583";

            var known = rows.Where(r => PerEuro.ContainsKey(r.Code)).ToList();
            return known.Count > 0 && known.TrueForAll(r => r.Rate >= PerEuro[r.Code].Least && r.Rate <= PerEuro[r.Code].Most)
                ? null
                : "курсовете не са за едно евро";
        }
    }
}
