// The checks for Markets and Coinbase (1.4), run with the rest of --selftest. The Coinbase key here is made on
// the spot and every reply is made up: nothing goes over the network.
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Glance;

static partial class SelfTest
{
    // Stands in for Coinbase and Finnhub, and remembers every request it was sent.
    sealed class FakeExchange : HttpMessageHandler
    {
        public readonly List<(string Method, string Url, bool Bearer, string StockKey)> Sent = new();
        public string Permissions = "{\"can_view\":true,\"can_trade\":false,\"can_transfer\":false,\"portfolio_uuid\":\"11111111-2222-3333-4444-555555555555\"}";
        public HttpStatusCode Status = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            string url = request.RequestUri.ToString();
            lock (Sent) Sent.Add((request.Method.Method, url, request.Headers.Authorization?.Scheme == "Bearer",
                                  request.Headers.TryGetValues(Finnhub.KeyHeader, out var v) ? v.First() : null));
            string body = url.Contains("key_permissions") ? Permissions
                        : url.Contains("/portfolios/") ? PortfolioJson
                        : url.Contains("/candles") ? CandlesJson
                        : url.Contains("finnhub.io") ? StockJson
                        : ProductsJson;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    const string ProductsJson = "{\"products\":[{\"product_id\":\"BTC-USD\",\"price\":\"50000\",\"price_percentage_change_24h\":\"25\",\"base_name\":\"Bitcoin\"}," +
                                "{\"product_id\":\"ETH-USD\",\"price\":\"1500.5\",\"price_percentage_change_24h\":\"-2.5\",\"base_name\":\"Ethereum\"}]}";
    const string CandlesJson = "{\"candles\":[{\"start\":\"300\",\"close\":\"30\"},{\"start\":\"100\",\"close\":\"10\"},{\"start\":\"200\",\"close\":\"20\"}]}";
    const string StockJson = "{\"c\":230,\"d\":1,\"dp\":0.5,\"h\":232,\"l\":228,\"o\":229,\"pc\":229,\"t\":1}";
    const string PortfolioJson = "{\"breakdown\":{\"portfolio_balances\":{\"total_balance\":{\"value\":\"10000\",\"currency\":\"USD\"}}," +
        "\"spot_positions\":[{\"asset\":\"ETH\",\"total_balance_fiat\":1500,\"is_cash\":false},{\"asset\":\"BTC\",\"total_balance_fiat\":4000,\"is_cash\":false}," +
        "{\"asset\":\"BTC\",\"total_balance_fiat\":1000,\"is_cash\":false},{\"asset\":\"USD\",\"total_balance_fiat\":2000,\"is_cash\":true},{\"asset\":\"ZZZ\",\"total_balance_fiat\":0,\"is_cash\":false}]," +
        "\"equity_positions\":[{\"total_balance_fiat\":{\"value\":\"1500\",\"currency\":\"USD\"}}]}}";

    static void MarketsChecks(Action<string, bool> Check)
    {
        DateTime now = new(2026, 11, 18, 14, 0, 0, DateTimeKind.Local), utc = now.ToUniversalTime();

        Check("symbols: typed any way, and nonsense refused",
            MarketsSetting.Symbol(" btc-usd ") == "BTC" && MarketsSetting.Symbol("brk.b") == "BRK.B" && MarketsSetting.Symbol("") == null &&
            MarketsSetting.Symbol("<b>") == null && MarketsSetting.Symbol("A/B") == null);
        Settings s = Settings.Parse("{}");
        Check("public defaults: Markets off, three coins listed, amounts hidden, no privacy blur",
            !s.Markets.Enabled && string.Join(",", s.Markets.Watch.Select(w => w.Id)) == "crypto:BTC,crypto:ETH,crypto:SOL" && s.Markets.HideAmounts && !s.PrivacyBlur);
        Settings messy = Settings.Parse("{\"markets\":{\"watch\":[{\"symbol\":\"btc\"},{\"symbol\":\"BTC-USD\"},{\"symbol\":\"aapl\",\"kind\":\"stock\",\"above\":-5,\"below\":100}," +
                                        "{\"symbol\":\"??\"},{\"symbol\":\"a\"},{\"symbol\":\"b\"},{\"symbol\":\"c\"},{\"symbol\":\"d\"},{\"symbol\":\"e\"},{\"symbol\":\"f\"},{\"symbol\":\"g\"}]}}");
        Check("a messy watchlist is cleaned: no repeats, eight at most, no negative lines",
            messy.Markets.Watch.Count == 8 && messy.Markets.Watch[1] is { Id: "stock:AAPL", Above: null, Below: 100 });
        Check("an empty watchlist stays empty", Settings.Parse("{\"markets\":{\"watch\":[]}}").Markets.Watch.Count == 0);

        Check("prices read well, big and tiny", Money.Price(49330.12) == "$49,330" && Money.Price(1579.48) == "$1,579.48" && Money.Price(0.0871) == "$0.0871" &&
            Money.Price(-12.5) == "−$12.50" && Money.Price(5, "EUR") == "5.00 EUR" && Money.Percent(1.1) == "+1.10%" && Money.Percent(-0.82) == "−0.82%" && Money.Percent(0.001) == "0.00%");

        List<Quote> quotes = CoinbaseMarket.ParseProducts(ProductsJson);
        Check("Coinbase prices and history are read", quotes.Count == 2 && quotes[0] is { Symbol: "BTC", Name: "Bitcoin", Price: 50000, ChangePct: 25 } &&
            quotes[1].Price == 1500.5 && CoinbaseMarket.ParseCandles(CandlesJson).SequenceEqual(new double[] { 10, 20, 30 }) &&
            CoinbaseMarket.ProductsUrl(new[] { "BTC", "ETH" }).EndsWith("products?product_ids=BTC-USD&product_ids=ETH-USD"));
        Quote stock = Finnhub.ParseQuote(StockJson, "AAPL");
        Check("a stock quote is read, and an unknown symbol comes back empty",
            stock is { Price: 230, ChangePct: 0.5, Low: 228, High: 232, Stock: true } && Finnhub.ParseQuote("{\"c\":0,\"d\":null,\"dp\":null}", "NOPE").Price == 0);

        // ---- the key
        using ECDsa ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = ec.ExportECPrivateKeyPem(), name = "organizations/o/apiKeys/k";
        string file = JsonSerializer.Serialize(new Dictionary<string, string> { ["name"] = name, ["privateKey"] = pem });
        var parsed = CoinbaseKey.Parse(file);
        Check("the key file is read", parsed.Error == null && parsed.Name == name && parsed.Pem.StartsWith("-----BEGIN"));
        Check("an Ed25519 key, or something else, says what to do instead",
            CoinbaseKey.Parse("{\"id\":\"x\",\"privateKey\":\"abc\"}").Error.Contains("ECDSA") && CoinbaseKey.Parse("hello").Error != null &&
            CoinbaseKey.Parse("{\"name\":\"n\",\"privateKey\":\"not a key\"}").Error != null && CoinbaseKey.Parse("[]").Error != null && CoinbaseKey.Parse(null).Error != null);
        string[] jwt = CoinbaseKey.Token(name, pem, "/api/v3/brokerage/key_permissions", utc).Split('.');
        static byte[] Bytes(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
        using JsonDocument head = JsonDocument.Parse(Bytes(jwt[0])), body = JsonDocument.Parse(Bytes(jwt[1]));
        Check("the pass for one request is signed with the key, good for two minutes and for that GET only",
            jwt.Length == 3 && ec.VerifyData(Encoding.ASCII.GetBytes(jwt[0] + "." + jwt[1]), Bytes(jwt[2]), HashAlgorithmName.SHA256) &&
            head.RootElement.GetProperty("alg").GetString() == "ES256" && head.RootElement.GetProperty("kid").GetString() == name &&
            body.RootElement.GetProperty("iss").GetString() == "cdp" && body.RootElement.GetProperty("uri").GetString() == "GET api.coinbase.com/api/v3/brokerage/key_permissions" &&
            body.RootElement.GetProperty("exp").GetInt64() - body.RootElement.GetProperty("nbf").GetInt64() == 120);

        string Refused(string json) => CoinbaseKey.Permissions(json).Problem;
        const string Id = ",\"portfolio_uuid\":\"11111111-2222-3333-4444-555555555555\"}";
        Check("only a view-only key is accepted",
            Refused("{\"can_view\":true,\"can_trade\":false,\"can_transfer\":false" + Id) == null &&
            Refused("{\"can_view\":true,\"can_trade\":true,\"can_transfer\":false" + Id).Contains("trade") &&
            Refused("{\"can_view\":true,\"can_trade\":false,\"can_transfer\":true" + Id).Contains("move money") &&
            Refused("{\"can_view\":false,\"can_trade\":false,\"can_transfer\":false" + Id) != null &&
            Refused("{\"can_view\":true,\"can_transfer\":false" + Id) != null &&
            Refused("{\"can_view\":true,\"can_trade\":false,\"can_transfer\":false,\"can_spend\":true" + Id) != null &&
            Refused("{\"can_view\":true,\"can_trade\":false,\"can_transfer\":false,\"portfolio_uuid\":\"../x\"}") != null);

        PortfolioData p = CoinbaseKey.ParsePortfolio(PortfolioJson);
        Check("the portfolio is read: one line per asset, biggest first, stocks together",
            p.Total == 10000 && string.Join(",", p.Holdings.Select(h => h.Asset + " " + h.Value)) == "BTC 5000,USD 2000,ETH 1500,Stocks 1500");
        CoinbaseKey.ApplyChanges(p, quotes); // BTC +25% of 5,000 = +1,000; ETH -2.5% of 1,500 = about -38.46
        Check("the day's change comes from the coins' prices", Math.Abs(p.Change.Value - 961.54) < 0.01 && Math.Abs(p.ChangePct.Value - 961.54 / (10000 - 961.54) * 100) < 0.01);

        // ---- price lines
        var watch = new List<WatchItem> { new() { Symbol = "BTC", Above = 50000 }, new() { Symbol = "ETH", Below = 1000 } };
        Dictionary<string, Quote> At(double btc) => new() { ["crypto:BTC"] = new Quote("BTC", false, "Bitcoin", btc, 2), ["crypto:ETH"] = new Quote("ETH", false, "Ethereum", 1500, 0) };
        var fired = new List<string>();
        List<PriceHit> Hits(double btc) => PriceAlerts.Check(watch, At(btc), fired, out _);
        List<PriceHit> first = Hits(50100);
        Check("a price line speaks when the price gets there, once",
            first.Count == 1 && first[0].Title == "BTC is above $50,000" && first[0].Body == "Now $50,100  ·  +2.00% in 24 hours" && Hits(50200).Count == 0);
        Check("it speaks again only after the price has really gone back", Hits(49900).Count == 0 && Hits(50100).Count == 0 && Hits(49000).Count == 0 && Hits(50000).Count == 1);
        watch[0].Above = null;
        PriceAlerts.Check(watch, At(50000), fired, out bool pruned);
        Check("a removed line is forgotten", pruned && fired.Count == 0);

        // ---- the views
        s.Markets.Enabled = true;
        s.Markets.Watch.Add(new WatchItem { Symbol = "AAPL", Kind = "stock" });
        var live = new Dictionary<string, Quote>
        {
            ["crypto:BTC"] = quotes[0] with { Spark = new double[] { 10, 30, 20 }, AtUtc = utc },
            ["crypto:ETH"] = new Quote("ETH", false, null, 0, 0),
            ["stock:AAPL"] = stock with { AtUtc = utc },
        };
        var snapshot = new MarketsNow(live, p, true);
        ViewModel Build(MarketsNow m, ViewKind kind) => Views.Build(s, now, null, null, markets: m).FirstOrDefault(v => v.Kind == kind);
        List<MarketRow> rows = Build(snapshot, ViewKind.Markets).Market;
        Check("Markets rows: price, change and line; a stock's day range; what isn't found or in yet",
            rows.Count == 4 && rows[0] is { Symbol: "BTC", Price: "$50,000", Change: "+25.00%", Trend: 1, Range: -1 } && rows[0].Spark.SequenceEqual(new float[] { 0, 1, 0.5f }) &&
            rows[1].Name == "not found" && rows[2].Price == "—" && rows[3] is { Symbol: "AAPL", Range: 0.5f, Spark: null } &&
            rows[0].Url == "https://www.coinbase.com/price/bitcoin");
        Check("old prices say how old", Build(snapshot with { Quotes = new Dictionary<string, Quote> { ["crypto:BTC"] = quotes[0] with { AtUtc = utc.AddHours(-1) } } }, ViewKind.Markets)
              .Footer == "PRICES FROM 1:00 PM");
        ViewModel hidden = Build(snapshot, ViewKind.Portfolio), shown = Build(snapshot with { Reveal = true }, ViewKind.Portfolio);
        Check("amounts hide until you point at the panel; shares and percent stay",
            hidden.Big == MarketViews.Hidden && hidden.Holdings.All(h => h.Value == MarketViews.Hidden) && hidden.Holdings[0].Share == "50%" &&
            !hidden.Footer.Contains('$') && hidden.Footer.Contains('%') && shown.Big == "$10,000" && shown.Holdings[0].Value == "$5,000.00" && shown.Footer.Contains('$') &&
            hidden.StaticKey != shown.StaticKey);
        p.Holdings.Add(new Holding("SOL", 10, false));
        ViewModel many = Build(snapshot with { Reveal = true }, ViewKind.Portfolio);
        Check("more than four holdings fold into Other", many.Holdings.Count == 4 && many.Holdings[3] is { Asset: "Other", Value: "$1,510.00" });
        Check("no key, no Coinbase view; switched off, no views",
            Build(snapshot with { Connected = false }, ViewKind.Portfolio) == null && Build(snapshot with { Portfolio = null, PortfolioProblem = "why" }, ViewKind.Portfolio).Detail == "why" &&
            Views.Build(Settings.Parse("{}"), now, null, null, markets: new MarketsNow(live)).All(v => v.Kind is not (ViewKind.Markets or ViewKind.Portfolio)));
        var recent = new[] { first[0] with { AtUtc = utc.AddMinutes(-10) } };
        Check("a price that just passed a line shows on Home for half an hour",
            Views.Build(s, now, null, null, markets: snapshot with { Recent = recent })[0].Lines.Any(l => l.Label == "PRICE" && l.Target == "markets") &&
            Views.Build(s, now.AddHours(1), null, null, markets: snapshot with { Recent = recent })[0].Lines.All(l => l.Label != "PRICE"));

        // ---- privacy blur
        s.PrivacyBlur = true;
        s.Countdowns.Add(new CountdownSetting { Name = "Secret trip", At = "2026-11-25", AtLocal = now.Date.AddDays(7), Valid = true });
        var book = new TimerBook();
        book.Start(TimerKind.Timer, "Secret tea", 600, utc);
        var day = new AgendaData
        {
            Events = new List<AgendaItem> { new() { Source = AgendaSource.Calendar, Id = "e", Title = "Secret meeting", Where = "Secret place", HasTime = true, Start = now.AddHours(1), End = now.AddHours(2) } },
            Tasks = new List<AgendaItem> { new() { Source = AgendaSource.Todoist, Id = "t", Title = "Secret task", Start = now.Date } },
            CalendarOn = true, TodoistConnected = true, CalendarUtc = utc,
        };
        s.Agenda.Enabled = s.Agenda.Todoist = true;
        List<ViewModel> blurred = Views.Build(s, now, null, null, day, timers: book, markets: snapshot with { Reveal = true });
        string text = string.Join("|", blurred.Select(v => v.Title + "|" + v.Detail + "|" + v.Footer + "|" + v.Big + "|" +
            string.Join("|", (v.Lines ?? new()).Select(l => l.Text)) + "|" + string.Join("|", (v.Rows ?? new()).Select(r => r.Title + " " + r.Right))));
        Check("privacy blur keeps names and amounts off the panel, even while you point at it",
            !text.Contains("Secret", StringComparison.OrdinalIgnoreCase) && !text.Contains('$') && text.Contains("Busy") &&
            blurred.First(v => v.Kind == ViewKind.Portfolio).Big == MarketViews.Hidden && day.Events[0].Title == "Secret meeting");
        s.PrivacyBlur = false;

        // ---- the service, against the made-up exchange
        var exchange = new FakeExchange();
        var service = new MarketsService(exchange) { Keys = () => (name, pem), StockKey = () => "stock-key" };
        service.Tick(s.Markets, false, utc).Wait(5000);
        Check("the service fetches prices, the stock and the portfolio",
            service.Quotes.Count == 4 && service.Quotes["crypto:BTC"].Spark.Length == 3 && service.Portfolio?.Total == 10000 && service.Portfolio.Change != null && service.Connected);
        Check("it only ever sends GET, the Coinbase pass only to the account and the stock key only to Finnhub",
            exchange.Sent.Count > 4 && exchange.Sent.All(r => r.Method == "GET") &&
            exchange.Sent.All(r => r.Bearer == (r.Url.Contains("key_permissions") || r.Url.Contains("/portfolios/"))) &&
            exchange.Sent.All(r => (r.StockKey != null) == r.Url.StartsWith("https://finnhub.io/")) && exchange.Sent.All(r => !r.Url.Contains("stock-key")));
        int sent = exchange.Sent.Count;
        service.Tick(s.Markets, false, utc.AddSeconds(30)).Wait(5000);
        Check("nothing is asked again before it's due", exchange.Sent.Count == sent);

        var trader = new FakeExchange { Permissions = "{\"can_view\":true,\"can_trade\":true,\"can_transfer\":false,\"portfolio_uuid\":\"11111111-2222-3333-4444-555555555555\"}" };
        var refused = new MarketsService(trader) { Keys = () => (name, pem) };
        refused.Tick(new MarketsSetting { Watch = new() }, false, utc).Wait(5000);
        Check("a key that can trade is refused before the account is read",
            refused.Portfolio == null && refused.PortfolioProblem.Contains("trade") && trader.Sent.Count == 1 && trader.Sent[0].Url.EndsWith("key_permissions"));
        var denied = new MarketsService(new FakeExchange { Status = HttpStatusCode.Unauthorized }) { Keys = () => (name, pem) };
        denied.Tick(new MarketsSetting { Watch = new() }, false, utc).Wait(5000);
        Check("a key Coinbase rejects says so", denied.PortfolioProblem == MarketsService.CoinbaseRefused && denied.Portfolio == null);
        var idle = new FakeExchange();
        new MarketsService(idle).Tick(new MarketsSetting(), false, utc).Wait(5000);
        Check("Markets off and no key: nothing is asked of anyone", idle.Sent.Count == 0);
    }
}
