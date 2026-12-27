// Settings › Markets & Coinbase (1.4): the watchlist with its price lines, the two keys, and privacy.
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glance.Setup;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Glance.SettingsApp;

sealed partial class Pages
{
    UIElement Markets()
    {
        MarketsSetting ms = s.Markets;
        StackPanel p = Page("Markets & Coinbase", "Prices for the coins and stocks you pick, and your Coinbase portfolio, each on its own view. " +
            "Glance only reads: it can't buy, sell or move anything.");
        p.Children.Add(Card(SymbolRegular.DataTrending24, "Markets view", "The price, the last 24 hours and the change. Coin prices come from Coinbase, in US dollars, with no account.",
            Toggle(ms.Enabled, v => ms.Enabled = v)));

        p.Children.Add(Section("Watchlist"));
        p.Children.Add(Note($"Up to {MarketsSetting.Most}. Fill in “above” or “below” to be told when a price gets there.", 13, new Thickness(2, 0, 0, 8)));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            if (ms.Watch.Count == 0) list.Children.Add(Note("Nothing on the list yet.", 14, new Thickness(2, 0, 0, 10)));
            foreach (WatchItem w in ms.Watch.ToList()) list.Children.Add(WatchRow(w, Fill));
        }
        Fill();
        p.Children.Add(list);

        var symbol = new TextBox { PlaceholderText = "Symbol, like DOGE or AAPL", MinWidth = 220, Margin = new Thickness(0, 0, 10, 0) };
        string kind = "crypto";
        ComboBox type = Choice(new[] { ("Coin", "crypto"), ("Stock", "stock") }, kind, v => kind = v, 110);
        type.Margin = new Thickness(0, 0, 10, 0);
        var problem = Note("", 12);
        var add = ActionButton("Add", SymbolRegular.Add24, () =>
        {
            string name = MarketsSetting.Symbol(symbol.Text);
            var item = new WatchItem { Symbol = name ?? "", Kind = kind };
            problem.Text = name == null ? "Type a symbol: letters and numbers, like BTC or AAPL."
                         : ms.Watch.Any(w => w.Id == item.Id) ? name + " is already on the list."
                         : ms.Watch.Count >= MarketsSetting.Most ? $"The list holds {MarketsSetting.Most}. Remove one first." : "";
            if (problem.Text.Length > 0) return;
            ms.Watch.Add(item);
            symbol.Text = "";
            changed();
            Fill();
        }, primary: true);
        p.Children.Add(Row(symbol, type, add));
        p.Children.Add(problem);
        var notify = Card(SymbolRegular.Alert24, "Notify me when a price gets there", "Following Settings › Reminders. The panel says so too.", Toggle(ms.Notify, v => ms.Notify = v));
        notify.Margin = new Thickness(0, 12, 0, 5);
        p.Children.Add(notify);

        p.Children.Add(Section("Stocks"));
        bool finnhub = Cred.Exists(Product.CredentialPrefix + "Finnhub");
        p.Children.Add(Card(SymbolRegular.Key24, "Finnhub key", finnhub ? "Connected." : "Only needed for stock prices: a free key from finnhub.io that you paste yourself.",
            KeyButtons("finnhub", finnhub, "Disconnect Finnhub? Glance forgets the key.")));

        p.Children.Add(Section("Your Coinbase portfolio"));
        bool coinbase = Cred.Exists(Product.CredentialPrefix + "Coinbase");
        p.Children.Add(Card(SymbolRegular.Wallet24, "Coinbase account", coinbase ? "Connected, view only." : "With an API key that can only view. A key that can trade or move money is refused.",
            KeyButtons("coinbase", coinbase, "Disconnect Coinbase? Glance forgets the key. You can also delete it on the Coinbase Developer Platform.")));
        p.Children.Add(Card(SymbolRegular.DataPie24, "Coinbase view", "Your total, the last 24 hours and your biggest holdings. Appears once connected.",
            Toggle(ms.Portfolio, v => ms.Portfolio = v)));
        p.Children.Add(Card(SymbolRegular.EyeOff24, "Hide amounts until you point at the panel", null, Toggle(ms.HideAmounts, v => ms.HideAmounts = v)));

        p.Children.Add(Section("Privacy"));
        p.Children.Add(Card(SymbolRegular.EyeOff24, "Privacy blur", "For when others can see your screen: names of events, tasks, countdowns and timers, your city and money amounts stay off the panel. " +
            "Also in the right-click menu.", Toggle(s.PrivacyBlur, v => s.PrivacyBlur = v)));
        return p;
    }

    UIElement WatchRow(WatchItem w, Action refill)
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var name = new TextBlock { Text = w.Symbol, FontSize = 16, FontWeight = FontWeights.SemiBold, MinWidth = 80, VerticalAlignment = VerticalAlignment.Center };
        TextBlock kind = Note(w.Stock ? "stock" : "coin", 12);
        kind.MinWidth = 46;
        kind.VerticalAlignment = VerticalAlignment.Center;
        TextBox Line(string label, double? value, Action<double?> set)
        {
            var box = new TextBox { Text = value?.ToString("0.########", en) ?? "", PlaceholderText = label, Width = 130, Margin = new Thickness(0, 0, 10, 0) };
            box.LostFocus += (o, e) =>
            {
                string typed = box.Text.Replace("$", "").Replace(",", "").Trim();
                double? now = double.TryParse(typed, NumberStyles.Float, en, out double d) && d > 0 ? d : null;
                box.Text = now?.ToString("0.########", en) ?? "";
                if (now == value) return;
                value = now;
                set(now);
                changed();
            };
            return box;
        }
        var remove = ActionButton("Remove", SymbolRegular.Delete24, () => { s.Markets.Watch.Remove(w); changed(); refill(); });
        var panel = Panel(Row(name, kind, Line("Above $", w.Above, v => w.Above = v), Line("Below $", w.Below, v => w.Below = v), remove));
        panel.Padding = new Thickness(18, 8, 18, 8);
        return panel;
    }

    UIElement KeyButtons(string which, bool connected, string ask)
    {
        if (!connected) return ActionButton("Connect", SymbolRegular.PlugConnected24, () => RunWidgetThen("--connect-" + which, () => window.Show("markets")), primary: true);
        Button change = ActionButton("Change key", SymbolRegular.Key24, () => RunWidgetThen("--connect-" + which, () => window.Show("markets")));
        Button off = ActionButton("Disconnect", SymbolRegular.PlugDisconnected24, () =>
        {
            var r = System.Windows.MessageBox.Show(ask, App.WindowTitle, System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question);
            if (r != System.Windows.MessageBoxResult.OK) return;
            RunWidgetThen("--disconnect-" + which, () => window.Show("markets"));
        });
        return Row(change, off);
    }
}
