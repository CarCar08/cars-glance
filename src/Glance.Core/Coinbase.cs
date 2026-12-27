// Your Coinbase portfolio (1.4), through a key that can only look. The key's permissions are checked first and a
// key that can trade or move money is refused. There is one kind of request in here: GET.
// Also the service that fetches prices and the portfolio on a schedule.
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Glance;

sealed record Holding(string Asset, double Value, bool Cash);

sealed class PortfolioData
{
    public string Currency = "USD";
    public double Total;
    public List<Holding> Holdings = new();   // biggest first, one per asset
    public double? Change, ChangePct;        // the last 24 hours of the coins (from public prices)
    public DateTime AtUtc;
}

static class CoinbaseKey
{
    public const string Host = "api.coinbase.com";

    // The key file you download (or copy) from the Coinbase Developer Platform: {"name": ..., "privateKey": ...}.
    public static (string Name, string Pem, string Error) Parse(string text)
    {
        string name = null, pem = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse((text ?? "").Trim());
            JsonElement r = doc.RootElement;
            if (r.TryGetProperty("name", out JsonElement n)) name = n.GetString();
            if (r.TryGetProperty("privateKey", out JsonElement p)) pem = p.GetString();
            if (name == null && r.TryGetProperty("id", out _) && pem != null)
                return (null, null, "That's an Ed25519 key, which this part of Coinbase doesn't take. Make a new key and pick ECDSA under Advanced settings.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (null, null, "Paste the whole key file: it starts with { and has \"name\" and \"privateKey\".");
        }
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(pem))
            return (null, null, "That file has no \"name\" and \"privateKey\". Use the key file from the Coinbase Developer Platform.");
        pem = pem.Replace("\\n", "\n").Trim();
        try
        {
            using ECDsa ec = ECDsa.Create();
            ec.ImportFromPem(pem);
            if (ec.KeySize != 256) throw new CryptographicException("not P-256");
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return (null, null, "The private key in that file can't be read. Make a new key and pick ECDSA under Advanced settings.");
        }
        return (name.Trim(), pem, null);
    }

    static string Url64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // The two-minute pass Coinbase wants with each request (a JSON Web Token signed with the private key).
    // path has no query string.
    public static string Token(string name, string pem, string path, DateTime utc)
    {
        using ECDsa ec = ECDsa.Create();
        ec.ImportFromPem(pem);
        long now = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();
        string head = Url64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["alg"] = "ES256", ["kid"] = name, ["nonce"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), ["typ"] = "JWT",
        }));
        string body = Url64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["sub"] = name, ["iss"] = "cdp", ["nbf"] = now, ["exp"] = now + 120, ["uri"] = "GET " + Host + path,
        }));
        byte[] signature = ec.SignData(Encoding.ASCII.GetBytes(head + "." + body), HashAlgorithmName.SHA256);
        return head + "." + body + "." + Url64(signature);
    }

    // View only, or a reason to refuse. Anything Coinbase might add later that the key "can" do counts against it.
    public static (string Portfolio, string Problem) Permissions(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement r = doc.RootElement;
        bool Is(string name, JsonValueKind kind) => r.TryGetProperty(name, out JsonElement v) && v.ValueKind == kind;
        if (Is("can_trade", JsonValueKind.True)) return (null, "This key can trade. Glance only takes a key with View permission.");
        if (Is("can_transfer", JsonValueKind.True)) return (null, "This key can move money. Glance only takes a key with View permission.");
        if (!Is("can_view", JsonValueKind.True)) return (null, "This key can't view your account. Give it View permission.");
        bool extra = r.EnumerateObject().Any(p => p.Name.StartsWith("can_") && p.Name != "can_view" && p.Value.ValueKind == JsonValueKind.True);
        if (!Is("can_trade", JsonValueKind.False) || !Is("can_transfer", JsonValueKind.False) || extra)
            return (null, "Glance couldn't confirm this key only views, so it won't use it.");
        string portfolio = r.TryGetProperty("portfolio_uuid", out JsonElement u) ? u.GetString() : null;
        return Guid.TryParse(portfolio, out Guid g) ? (g.ToString("D"), null) : (null, "Coinbase didn't say which portfolio this key belongs to.");
    }

    public static PortfolioData ParsePortfolio(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement b = doc.RootElement.GetProperty("breakdown");
        static double Number(JsonElement v) =>
            v.ValueKind == JsonValueKind.Number ? v.GetDouble()
            : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d
            : v.ValueKind == JsonValueKind.Object && v.TryGetProperty("value", out JsonElement inner) ? Number(inner) : 0;
        var data = new PortfolioData();
        JsonElement total = b.GetProperty("portfolio_balances").GetProperty("total_balance");
        data.Total = Number(total);
        if (total.TryGetProperty("currency", out JsonElement c) && c.GetString() is { Length: > 0 } currency) data.Currency = currency;

        var sums = new Dictionary<string, (double Value, bool Cash)>();
        if (b.TryGetProperty("spot_positions", out JsonElement spot))
            foreach (JsonElement p in spot.EnumerateArray())
            {
                string asset = p.TryGetProperty("asset", out JsonElement a) ? a.GetString() : null;
                if (string.IsNullOrEmpty(asset) || !p.TryGetProperty("total_balance_fiat", out JsonElement v)) continue;
                bool cash = p.TryGetProperty("is_cash", out JsonElement ic) && ic.ValueKind == JsonValueKind.True;
                sums[asset] = (sums.GetValueOrDefault(asset).Value + Number(v), cash);
            }
        if (b.TryGetProperty("equity_positions", out JsonElement equities))
        {
            double stocks = equities.EnumerateArray().Sum(p => p.TryGetProperty("total_balance_fiat", out JsonElement v) ? Number(v) : 0);
            if (stocks > 0) sums["Stocks"] = (stocks, true); // no public price to follow here
        }
        data.Holdings = sums.Where(x => x.Value.Value > 0).Select(x => new Holding(x.Key, x.Value.Value, x.Value.Cash))
                            .OrderByDescending(h => h.Value).ToList();
        return data;
    }

    // The last 24 hours of what moved: value now minus what the same coins were worth a day ago.
    public static void ApplyChanges(PortfolioData p, IEnumerable<Quote> quotes)
    {
        var pct = quotes.ToDictionary(q => q.Symbol, q => q.ChangePct);
        double change = 0;
        bool any = false;
        foreach (Holding h in p.Holdings.Where(h => !h.Cash))
        {
            if (!pct.TryGetValue(h.Asset, out double c) || c <= -100) continue;
            change += h.Value - h.Value / (1 + c / 100);
            any = true;
        }
        if (!any || p.Total - change <= 0) return;
        p.Change = change;
        p.ChangePct = change / (p.Total - change) * 100;
    }
}

// Fetches prices and the portfolio in the background, on a schedule, and only what something on screen or a
// price line needs. The keys are asked for when they're used and never kept longer than a request.
sealed class MarketsService
{
    static readonly TimeSpan QuoteEvery = TimeSpan.FromSeconds(60), SlowEvery = TimeSpan.FromMinutes(5),
                             CandleEvery = TimeSpan.FromMinutes(5), PortfolioEvery = TimeSpan.FromMinutes(5), PermissionsEvery = TimeSpan.FromHours(6);
    public const string FinnhubRefused = "Finnhub didn't accept the key (Settings › Markets)",
                        NoStockKey = "Stocks need your free Finnhub key (Settings › Markets)",
                        CoinbaseRefused = "Coinbase didn't accept the saved key. Connect it again in Settings.";
    readonly HttpClient http;
    public Func<(string Name, string Pem)> Keys = () => default;   // the Coinbase key (Windows Credential Manager)
    public Func<string> StockKey = () => null;                     // the Finnhub key

    volatile IReadOnlyDictionary<string, Quote> quotes = new Dictionary<string, Quote>();
    volatile PortfolioData portfolio;
    volatile string stockProblem, portfolioProblem;
    volatile bool connected, busyPrices, busyPortfolio;
    DateTime nextQuotes, nextCandles, nextPortfolio, permittedUntil;
    string watching, permittedKey, permittedPortfolio;
    readonly Dictionary<string, double[]> sparks = new(); // touched only by the price task

    public MarketsService(HttpMessageHandler handler = null)
    {
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(WeatherService.UserAgent);
    }

    public IReadOnlyDictionary<string, Quote> Quotes => quotes;
    public PortfolioData Portfolio => portfolio;
    public bool Connected => connected;
    public string StockProblem => stockProblem;
    public string PortfolioProblem => portfolioProblem;

    // After sleep, a settings change or a new key: fetch on the next tick.
    public void Force()
    {
        nextQuotes = nextCandles = nextPortfolio = DateTime.MinValue;
        permittedKey = null;
    }

    // slow: battery saver or a full-screen game. Returns the work it started (the checks wait for it).
    public Task Tick(MarketsSetting ms, bool slow, DateTime utc)
    {
        var work = new List<Task>();
        List<WatchItem> watch = ms.Watch.ToList();
        bool prices = watch.Count > 0 && (ms.Enabled || watch.Any(w => w.Above != null || w.Below != null));
        if (!prices) { quotes = new Dictionary<string, Quote>(); watching = null; }
        else
        {
            string list = string.Join(",", watch.Select(w => w.Id));
            if (list != watching) { watching = list; nextQuotes = nextCandles = DateTime.MinValue; }
            if (!busyPrices && utc >= nextQuotes)
            {
                busyPrices = true;
                nextQuotes = utc + (slow ? SlowEvery : QuoteEvery);
                bool history = ms.Enabled && utc >= nextCandles;
                if (history) nextCandles = utc + CandleEvery;
                work.Add(Task.Run(() => Prices(watch, history, utc)));
            }
        }

        if (!ms.Portfolio) { connected = false; portfolio = null; portfolioProblem = null; nextPortfolio = DateTime.MinValue; }
        else if (!busyPortfolio && utc >= nextPortfolio)
        {
            nextPortfolio = utc + PortfolioEvery;
            var key = Keys();
            if (string.IsNullOrEmpty(key.Name) || string.IsNullOrEmpty(key.Pem)) { connected = false; portfolio = null; portfolioProblem = null; permittedKey = null; }
            else
            {
                connected = true;
                busyPortfolio = true;
                work.Add(Task.Run(() => Account(key, utc)));
            }
        }
        return Task.WhenAll(work);
    }

    async Task Prices(List<WatchItem> watch, bool history, DateTime utc)
    {
        try
        {
            var next = new Dictionary<string, Quote>();
            var old = quotes;
            var coins = watch.Where(w => !w.Stock).ToList();
            if (coins.Count > 0)
            {
                var found = CoinbaseMarket.ParseProducts(await http.GetStringAsync(CoinbaseMarket.ProductsUrl(coins.Select(w => w.Symbol))))
                                          .ToDictionary(q => q.Symbol);
                foreach (WatchItem w in coins)
                {
                    if (!found.TryGetValue(w.Symbol, out Quote q)) { next[w.Id] = new Quote(w.Symbol, false, null, 0, 0); continue; }
                    if (history || !sparks.ContainsKey(w.Symbol))
                    {
                        try { sparks[w.Symbol] = CoinbaseMarket.ParseCandles(await http.GetStringAsync(CoinbaseMarket.CandlesUrl(w.Symbol, utc))); }
                        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { Log.Write("markets: history " + ex.Message); }
                    }
                    next[w.Id] = q with { Spark = sparks.GetValueOrDefault(w.Symbol), AtUtc = utc };
                }
            }
            var stocks = watch.Where(w => w.Stock).ToList();
            if (stocks.Count > 0) await Stocks(stocks, next, old, utc);
            else stockProblem = null;
            quotes = next;
        }
        catch (Exception ex)
        {
            Log.Write("markets: " + ex.Message);
            nextQuotes = utc.AddMinutes(2);
        }
        finally { busyPrices = false; }
    }

    async Task Stocks(List<WatchItem> stocks, Dictionary<string, Quote> next, IReadOnlyDictionary<string, Quote> old, DateTime utc)
    {
        string key = StockKey();
        if (string.IsNullOrEmpty(key)) { stockProblem = NoStockKey; return; }
        try
        {
            foreach (WatchItem w in stocks)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Finnhub.QuoteUrl(w.Symbol));
                request.Headers.TryAddWithoutValidation(Finnhub.KeyHeader, key);
                using HttpResponseMessage reply = await http.SendAsync(request);
                reply.EnsureSuccessStatusCode();
                next[w.Id] = Finnhub.ParseQuote(await reply.Content.ReadAsStringAsync(), w.Symbol) with { AtUtc = utc };
            }
            stockProblem = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            bool refused = ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
            stockProblem = refused ? FinnhubRefused : null;
            Log.Write("markets: stocks " + ex.Message);
            foreach (WatchItem w in stocks) // keep the last prices
                if (!next.ContainsKey(w.Id) && old.TryGetValue(w.Id, out Quote q)) next[w.Id] = q;
        }
    }

    // For the connect windows: null when the key is fine, else why not.
    public async Task<string> CheckCoinbaseKey(string name, string pem)
    {
        try { return CoinbaseKey.Permissions(await Get((name, pem), "/api/v3/brokerage/key_permissions", DateTime.UtcNow)).Problem; }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return "Coinbase didn't accept that key. Make a new one (ECDSA, View only) and try again.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return "Couldn't reach Coinbase. Check the connection and try again.";
        }
    }

    public async Task<string> CheckStockKey(string key)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Finnhub.QuoteUrl("AAPL"));
            if (!request.Headers.TryAddWithoutValidation(Finnhub.KeyHeader, key)) return "That doesn't look like a Finnhub key.";
            using HttpResponseMessage reply = await http.SendAsync(request);
            reply.EnsureSuccessStatusCode();
            return null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return "Finnhub didn't accept that key. Copy it again from finnhub.io.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException)
        {
            return "Couldn't reach Finnhub. Check the connection and try again.";
        }
    }

    async Task<string> Get((string Name, string Pem) key, string path, DateTime utc)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://" + CoinbaseKey.Host + path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CoinbaseKey.Token(key.Name, key.Pem, path, utc));
        using HttpResponseMessage reply = await http.SendAsync(request);
        reply.EnsureSuccessStatusCode();
        return await reply.Content.ReadAsStringAsync();
    }

    async Task Account((string Name, string Pem) key, DateTime utc)
    {
        try
        {
            if (permittedKey != key.Name || utc >= permittedUntil)
            {
                var (id, problem) = CoinbaseKey.Permissions(await Get(key, "/api/v3/brokerage/key_permissions", utc));
                if (problem != null)
                {
                    portfolio = null;
                    portfolioProblem = problem;
                    permittedKey = null;
                    nextPortfolio = utc.AddHours(1);
                    Log.Write("coinbase: " + problem);
                    return;
                }
                (permittedKey, permittedPortfolio, permittedUntil) = (key.Name, id, utc + PermissionsEvery);
            }
            PortfolioData data = CoinbaseKey.ParsePortfolio(await Get(key, "/api/v3/brokerage/portfolios/" + permittedPortfolio, utc));
            var coins = data.Holdings.Where(h => !h.Cash).Select(h => h.Asset).Take(40).ToList();
            if (coins.Count > 0)
            {
                try { CoinbaseKey.ApplyChanges(data, CoinbaseMarket.ParseProducts(await http.GetStringAsync(CoinbaseMarket.ProductsUrl(coins)))); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { Log.Write("coinbase: prices " + ex.Message); }
            }
            data.AtUtc = utc;
            portfolio = data;
            portfolioProblem = null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            portfolio = null;
            portfolioProblem = CoinbaseRefused;
            permittedKey = null;
            nextPortfolio = utc.AddHours(1);
            Log.Write("coinbase: " + ex.Message);
        }
        catch (Exception ex)
        {
            Log.Write("coinbase: " + ex.Message);
            nextPortfolio = utc.AddMinutes(2);
        }
        finally { busyPortfolio = false; }
    }
}
