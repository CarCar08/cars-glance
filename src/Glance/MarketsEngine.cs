// Markets and Coinbase (1.4) in the running widget: fetch on a schedule, tell you when a price passes one of your
// lines, and hand the views what they draw.
namespace Glance;

sealed partial class WidgetContext
{
    readonly MarketsService markets = new()
    {
        Keys = () => Credentials.ReadWithUser(Credentials.CoinbaseTarget),
        StockKey = () => Credentials.Read(Credentials.StocksTarget),
    };
    readonly List<PriceHit> recentPrices = new();   // shown on Home for half an hour
    readonly List<PriceHit> waitingPrices = new();  // held until a game or video is out of the way

    void CheckMarkets()
    {
        _ = markets.Tick(settings.Markets, inGame || Native.BatterySaverOn(), DateTime.UtcNow);

        List<PriceHit> hits = PriceAlerts.Check(settings.Markets.Watch, markets.Quotes, state.PriceLines, out bool changed);
        if (changed) state.Save();
        foreach (PriceHit hit in hits)
        {
            Log.Write("price line: " + hit.Symbol);
            PriceHit told = hit with { AtUtc = DateTime.UtcNow };
            recentPrices.Add(told);
            waitingPrices.Add(told);
        }
        recentPrices.RemoveAll(p => DateTime.UtcNow - p.AtUtc > TimeSpan.FromMinutes(30));

        if (waitingPrices.Count == 0 || Reminders.HeldByGame(settings.Notifications, inGame, false)) return;
        bool notify = settings.Markets.Notify && Reminders.Allowed(settings.Notifications, panelVisible, inGame);
        foreach (PriceHit hit in waitingPrices)
            if (notify && DateTime.UtcNow - hit.AtUtc < TimeSpan.FromHours(1)) Notify.Show(hit.Title, hit.Body, hit.Url, DateTime.Now.AddHours(2));
        waitingPrices.Clear();
    }

    // What the views draw. Reveal: you're pointing at the panel, so amounts may show.
    MarketsNow MarketsSnapshot() => new(markets.Quotes, markets.Portfolio, markets.Connected, markets.PortfolioProblem, markets.StockProblem,
                                        overlays.Any(o => o.Hovered), recentPrices);

    void MarketsMenu(Action<string, Action> item, ViewModel vm)
    {
        item(vm.Kind == ViewKind.Portfolio ? "Open Coinbase" : "Open Coinbase prices",
             () => Open.Url(vm.Kind == ViewKind.Portfolio ? "https://www.coinbase.com/" : "https://www.coinbase.com/explore"));
        item("Refresh prices", () => markets.Force());
        item("Markets settings…", () => OpenSettings("markets"));
    }

    // Right-click › Privacy blur: saved, so it stays on until you turn it off.
    void TogglePrivacyBlur()
    {
        Settings s = Settings.Load() ?? settings;
        s.PrivacyBlur = !settings.PrivacyBlur;
        if (Settings.Save(s)) settings = s;
    }
}
