// Markets (1.4): a watchlist with 24-hour sparklines (Coinbase's public prices; stocks with your own free
// Finnhub key), price lines that notify you, and the two views. The Coinbase account side is in Coinbase.cs.
// Nothing here or there can trade: Glance only ever reads.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Glance;

sealed class WatchItem
{
    public string Symbol { get; set; } = "";
    public string Kind { get; set; } = "crypto";   // crypto (Coinbase, in US dollars) or stock (Finnhub)
    public double? Above { get; set; }             // tell me when the price reaches this
    public double? Below { get; set; }             // ... or drops to this
    [JsonIgnore] public bool Stock => Kind == "stock";
    [JsonIgnore] public string Id => Kind + ":" + Symbol;
}

sealed class MarketsSetting
{
    public const int Most = 8;
    public bool Enabled { get; set; }               // the Markets view (off until you turn it on)
    public List<WatchItem> Watch { get; set; } = new() { new() { Symbol = "BTC" }, new() { Symbol = "ETH" }, new() { Symbol = "SOL" } };
    public bool Portfolio { get; set; } = true;     // the Coinbase view, once a key is connected
    public bool HideAmounts { get; set; } = true;   // amounts show only while you point at the panel
    public bool Notify { get; set; } = true;        // a notification when a price passes your line

    // "btc", "BTC-USD" and " Btc " all mean BTC; null when it can't be a symbol.
    public static string Symbol(string typed)
    {
        string s = (typed ?? "").Trim().ToUpperInvariant();
        if (s.EndsWith("-USD")) s = s[..^4];
        return Regex.IsMatch(s, "^[A-Z0-9]{1,10}([.-][A-Z]{1,2})?$") ? s : null;
    }

    public void Clean()
    {
        var list = new List<WatchItem>();
        foreach (WatchItem w in Watch ?? new List<WatchItem>())
        {
            string symbol = Symbol(w?.Symbol);
            if (symbol == null) continue;
            w.Symbol = symbol;
            w.Kind = w.Kind == "stock" ? "stock" : "crypto";
            if (w.Above is not > 0 || double.IsInfinity(w.Above.Value)) w.Above = null;
            if (w.Below is not > 0 || double.IsInfinity(w.Below.Value)) w.Below = null;
            if (list.Count < Most && list.All(x => x.Id != w.Id)) list.Add(w);
        }
        Watch = list;
    }
}

static class Money
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string Price(double v, string currency = "USD")
    {
        double a = Math.Abs(v);
        string n = a.ToString(a >= 10000 ? "N0" : a >= 1 || a == 0 ? "N2" : a >= 0.01 ? "0.0000" : "0.00000000", En);
        string sign = v < 0 ? "−" : "";
        return currency == "USD" ? sign + "$" + n : sign + n + " " + currency;
    }

    public static int Trend(double pct) => pct >= 0.005 ? 1 : pct <= -0.005 ? -1 : 0;

    public static string Percent(double pct) =>
        (Trend(pct) > 0 ? "+" : Trend(pct) < 0 ? "−" : "") + Math.Abs(pct).ToString("0.00", En) + "%";

    public static string Signed(double v, string currency = "USD") => (v > 0 ? "+" : "") + Price(v, currency);
}

// One price, as last fetched. Price 0 = the exchange doesn't know the symbol.
sealed record Quote(string Symbol, bool Stock, string Name, double Price, double ChangePct)
{
    public double Low { get; init; }
    public double High { get; init; }
    public double[] Spark { get; init; }     // the last 24 hours, oldest first (crypto)
    public DateTime AtUtc { get; init; }
    public string Url => Stock ? "https://finance.yahoo.com/quote/" + Uri.EscapeDataString(Symbol)
                               : "https://www.coinbase.com/price/" + Uri.EscapeDataString((Name ?? Symbol).Trim().ToLowerInvariant().Replace(' ', '-'));
}

// Coinbase's public market data: no account and no key.
static class CoinbaseMarket
{
    const string Base = "https://api.coinbase.com/api/v3/brokerage/market";

    public static string ProductsUrl(IEnumerable<string> symbols) =>
        Base + "/products?" + string.Join("&", symbols.Select(s => "product_ids=" + Uri.EscapeDataString(s + "-USD")));

    public static string CandlesUrl(string symbol, DateTime utc)
    {
        long end = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();
        return Base + "/products/" + Uri.EscapeDataString(symbol + "-USD") + "/candles?start=" + (end - 86400) + "&end=" + end + "&granularity=FIFTEEN_MINUTE";
    }

    static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) &&
        double.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    public static List<Quote> ParseProducts(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        var list = new List<Quote>();
        foreach (JsonElement p in doc.RootElement.GetProperty("products").EnumerateArray())
        {
            string id = p.GetProperty("product_id").GetString() ?? "";
            double price = Number(p, "price");
            if (!id.EndsWith("-USD") || price <= 0) continue;
            string name = p.TryGetProperty("base_name", out JsonElement n) ? n.GetString() : null;
            list.Add(new Quote(id[..^4], false, name, price, Number(p, "price_percentage_change_24h")));
        }
        return list;
    }

    public static double[] ParseCandles(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("candles").EnumerateArray()
                  .Select(c => (Start: Number(c, "start"), Close: Number(c, "close")))
                  .Where(c => c.Close > 0).OrderBy(c => c.Start).Select(c => c.Close).ToArray();
    }
}

// Stocks, with the free key you make at finnhub.io. The free plan has no history, so a stock shows where the
// price sits between the day's low and high instead of a sparkline.
static class Finnhub
{
    public const string KeyHeader = "X-Finnhub-Token"; // a header, so the key is never part of an address

    public static string QuoteUrl(string symbol) => "https://finnhub.io/api/v1/quote?symbol=" + Uri.EscapeDataString(symbol.Replace('-', '.'));

    public static Quote ParseQuote(string json, string symbol)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement r = doc.RootElement;
        double Get(string name) => r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        double price = Get("c");
        return new Quote(symbol, true, null, price, Get("dp")) { Low = Get("l"), High = Get("h") };
    }
}

// A price that passed one of your lines.
sealed record PriceHit(string Symbol, bool Stock, bool Above, double Line, double Price, double ChangePct, string Url)
{
    public string Title => Symbol + " is " + (Above ? "above " : "below ") + Money.Price(Line);
    public string Body => "Now " + Money.Price(Price) + "  ·  " + Money.Percent(ChangePct) + (Stock ? " today" : " in 24 hours");
    public DateTime AtUtc { get; init; }
}

static class PriceAlerts
{
    public const double Rearm = 0.005; // back past the line by this share before it can speak again

    // Each line speaks once when the price reaches it. fired remembers which already did (across restarts).
    public static List<PriceHit> Check(IEnumerable<WatchItem> watch, IReadOnlyDictionary<string, Quote> quotes, List<string> fired, out bool changed)
    {
        var hits = new List<PriceHit>();
        var lines = new HashSet<string>();
        changed = false;
        foreach (WatchItem w in watch)
        {
            foreach (var (line, above) in new[] { (w.Above, true), (w.Below, false) })
            {
                if (line is not double at) continue;
                string key = w.Id + (above ? ">" : "<") + at.ToString("R", CultureInfo.InvariantCulture);
                lines.Add(key);
                if (!quotes.TryGetValue(w.Id, out Quote q) || q.Price <= 0) continue;
                bool passed = above ? q.Price >= at : q.Price <= at;
                bool back = above ? q.Price < at * (1 - Rearm) : q.Price > at * (1 + Rearm);
                if (passed && !fired.Contains(key))
                {
                    fired.Add(key);
                    changed = true;
                    hits.Add(new PriceHit(w.Symbol, w.Stock, above, at, q.Price, q.ChangePct, q.Url));
                }
                else if (back && fired.Remove(key)) changed = true;
            }
        }
        if (fired.RemoveAll(k => !lines.Contains(k)) > 0) changed = true; // a line you removed or moved
        return hits;
    }
}

// ------------------------------------------------------------------ what the views draw

// Spark: 0..1 heights, oldest first. Range: where a stock's price sits between the day's low and high (-1 = none).
sealed record MarketRow(string Symbol, string Name, string Price, string Change, int Trend, float[] Spark, float Range, string Url)
{
    public string Key => string.Join("\u0002", Symbol, Name, Price, Change, Trend,
        Spark == null ? "" : Spark.Length + ":" + Spark.Sum().ToString("0.000", CultureInfo.InvariantCulture) + ":" + Spark[^1], Range, Url);
}

sealed record HoldingRow(string Asset, string Value, string Share, float Weight)
{
    public string Key => string.Join("\u0002", Asset, Value, Share, Weight);
}

// Everything the views need from the service, for one frame. Reveal: you're pointing at the panel.
sealed record MarketsNow(IReadOnlyDictionary<string, Quote> Quotes, PortfolioData Portfolio = null, bool Connected = false,
                         string PortfolioProblem = null, string StockProblem = null, bool Reveal = false, IReadOnlyList<PriceHit> Recent = null);

static class MarketViews
{
    public const string Hidden = "••••••";
    static readonly TimeSpan Stale = TimeSpan.FromMinutes(12);

    public static float[] Normalize(double[] values)
    {
        if (values == null || values.Length < 2) return null;
        double min = values.Min(), max = values.Max(), span = max - min;
        return values.Select(v => span <= 0 ? 0.5f : (float)((v - min) / span)).ToArray();
    }

    public static ViewModel Markets(MarketsSetting ms, MarketsNow now, DateTime nowLocal)
    {
        var vm = new ViewModel { Id = "markets", Kind = ViewKind.Markets, Title = "MARKETS", Market = new List<MarketRow>() };
        DateTime oldest = DateTime.MaxValue;
        foreach (WatchItem w in ms.Watch)
        {
            if (now.Quotes == null || !now.Quotes.TryGetValue(w.Id, out Quote q))
            {
                vm.Market.Add(new MarketRow(w.Symbol, "", "—", "", 0, null, -1, null));
                continue;
            }
            if (q.Price <= 0)
            {
                vm.Market.Add(new MarketRow(w.Symbol, "not found", "—", "", 0, null, -1, null));
                continue;
            }
            if (q.AtUtc != default && q.AtUtc < oldest) oldest = q.AtUtc;
            float range = w.Stock && q.High > q.Low ? (float)Math.Clamp((q.Price - q.Low) / (q.High - q.Low), 0, 1) : -1;
            vm.Market.Add(new MarketRow(w.Symbol, w.Stock ? "today" : q.Name ?? "", Money.Price(q.Price), Money.Percent(q.ChangePct),
                                        Money.Trend(q.ChangePct), Normalize(q.Spark), range, q.Url));
        }
        if (vm.Market.Count == 0) vm.Detail = "Add coins or stocks in Settings › Markets";
        vm.Footer = ms.Watch.Any(w => w.Stock) && now.StockProblem != null ? now.StockProblem
                  : oldest != DateTime.MaxValue && nowLocal.ToUniversalTime() - oldest > Stale
                      ? "PRICES FROM " + oldest.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture) : "";
        return vm;
    }

    // blur: amounts stay hidden even while you point at the panel.
    public static ViewModel Portfolio(MarketsSetting ms, MarketsNow now, DateTime nowLocal, bool blur)
    {
        var vm = new ViewModel { Id = "portfolio", Kind = ViewKind.Portfolio, Title = "COINBASE", LinkUrl = "https://www.coinbase.com/" };
        PortfolioData p = now.Portfolio;
        if (p == null)
        {
            vm.Detail = now.PortfolioProblem ?? "Getting your portfolio…";
            return vm;
        }
        bool shown = !blur && (!ms.HideAmounts || now.Reveal);
        string Amount(double v) => shown ? Money.Price(v, p.Currency) : Hidden;
        vm.Big = Amount(p.Total);
        vm.Holdings = new List<HoldingRow>();
        var list = p.Holdings.Where(h => h.Value >= 0.01).ToList();
        int take = list.Count > 4 ? 3 : list.Count;
        for (int i = 0; i < take; i++) vm.Holdings.Add(Row(list[i].Asset, list[i].Value));
        if (list.Count > take) vm.Holdings.Add(Row("Other", list.Skip(take).Sum(h => h.Value)));
        HoldingRow Row(string asset, double value)
        {
            double share = p.Total > 0 ? Math.Clamp(value / p.Total, 0, 1) : 0;
            string pct = share >= 0.995 ? "100%" : share < 0.01 ? "<1%" : Math.Round(share * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
            return new HoldingRow(asset, Amount(value), pct, (float)share);
        }
        if (p.ChangePct is double pc)
        {
            vm.Trend = Money.Trend(pc);
            vm.Footer = (shown && p.Change is double c ? Money.Signed(c, p.Currency) + "  ·  " : "") + Money.Percent(pc) + "  ·  24 H";
        }
        vm.Note = blur ? "HIDDEN BY PRIVACY BLUR"
                : !shown ? "POINT HERE TO SHOW AMOUNTS"
                : p.AtUtc != default && nowLocal.ToUniversalTime() - p.AtUtc > Stale ? "FROM " + p.AtUtc.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture) : "";
        return vm;
    }
}

// "Privacy blur": for when others can see the screen. The names of events, tasks, countdowns and timers, the
// city and the money amounts stay off the panel until you turn it off.
static class Privacy
{
    public static List<AgendaItem> Items(List<AgendaItem> items) => items?.Select(i => new AgendaItem
    {
        Source = i.Source, Id = i.Id, Start = i.Start, End = i.End, AllDay = i.AllDay, HasTime = i.HasTime,
        Priority = i.Priority, Color = i.Color, AlsoInTodoist = i.AlsoInTodoist, Recurring = i.Recurring,
        Title = i.Source == AgendaSource.Todoist ? "Task" : "Busy", Where = "", Group = "", Notes = "",
    }).ToList();

    // The views that don't build from the items above (timers leave their names out in Timers.cs).
    public static void Blur(List<ViewModel> views)
    {
        foreach (ViewModel v in views)
        {
            if (v.Kind == ViewKind.Countdown)
            {
                v.Title = "COUNTDOWN";
                if (v.Big != null) v.Big = "IT'S TIME";
            }
            else if (v.Kind == ViewKind.Forecast && v.Forecast is { StatusLevel: null }) v.Forecast.Status = "";
        }
    }
}
