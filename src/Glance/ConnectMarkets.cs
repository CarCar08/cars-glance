// The two connect windows for Markets (1.4). Coinbase: a view-only key, read from its file or the clipboard and
// never shown on screen; a key that can trade or move money is refused. Stocks: your free Finnhub key.
// Keys are kept in Windows Credential Manager, never in a file or a log.
using System.Diagnostics;
using System.Drawing;

namespace Glance;

sealed class ConnectMarketsForm : Form
{
    static readonly Color Back = Color.FromArgb(14, 17, 22), Field = Color.FromArgb(26, 31, 38), Text1 = Color.FromArgb(240, 240, 240),
                          Text2 = Color.FromArgb(180, 182, 185), Accent = Color.FromArgb(61, 139, 255), Error = Color.FromArgb(255, 120, 110);
    readonly bool stocks;
    readonly TextBox token;
    readonly Button connect, paste, choose, disconnect, close;
    readonly Label status;

    ConnectMarketsForm(bool stocks)
    {
        this.stocks = stocks;
        string title = stocks ? "Connect Finnhub (stock prices)" : "Connect Coinbase (view only)";
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        BackColor = Back;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 10.5f);
        ClientSize = new Size(540, 372);

        var heading = new Label { Text = title, Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Location = new Point(24, 20) };
        var help = new Label
        {
            Text = stocks
                ? "Coin prices need no account. For stocks, make a free account at finnhub.io, copy the API key from its dashboard and paste it here."
                : "Glance only looks. On the Coinbase Developer Platform, make an API key with View permission only and, under " +
                  "Advanced settings, the ECDSA signature. Then give Glance the key file it offers to download, or copy " +
                  "the file's text and press Paste. A key that can trade or move money is refused.",
            ForeColor = Text2, AutoSize = true, MaximumSize = new Size(492, 0), Location = new Point(24, 58),
        };
        string url = stocks ? "https://finnhub.io/dashboard" : "https://portal.cdp.coinbase.com/api-keys/secret";
        var link = new LinkLabel
        {
            Text = stocks ? "Open finnhub.io" : "Open the Coinbase Developer Platform", AutoSize = true, Location = new Point(24, 148),
            LinkColor = Accent, ActiveLinkColor = Text1, VisitedLinkColor = Accent,
        };
        link.LinkClicked += (s, e) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } };

        token = new TextBox
        {
            UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Field, ForeColor = Text1,
            Location = new Point(24, 182), Width = 492, PlaceholderText = "Finnhub API key", Visible = stocks,
        };
        choose = MakeButton("Choose key file…", Accent, new Point(24, 182), 170);
        paste = MakeButton("Paste", Field, new Point(204, 182), 100);
        choose.Visible = paste.Visible = !stocks;
        status = new Label { ForeColor = Text2, AutoSize = true, MaximumSize = new Size(492, 0), Location = new Point(24, 232) };
        connect = MakeButton("Connect", Accent, new Point(416, 318), 100);
        connect.Visible = stocks;
        close = MakeButton("Close", Field, new Point(stocks ? 308 : 416, 318), 100);
        disconnect = MakeButton("Disconnect", Field, new Point(24, 318), 110);
        disconnect.Visible = Credentials.Read(Target) != null;
        if (disconnect.Visible) status.Text = (stocks ? "Finnhub" : "Coinbase") + " is connected. Give a new key to replace it.";

        connect.Click += async (s, e) =>
        {
            string key = token.Text.Trim();
            if (key.Length < 10) { Say("Paste your Finnhub API key first.", true); return; }
            await StocksAsync(key);
        };
        choose.Click += async (s, e) =>
        {
            using var pick = new OpenFileDialog
            {
                Title = "Choose the key file", Filter = "Key file (*.json)|*.json|All files|*.*",
                InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            };
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            string text = null;
            try { if (new FileInfo(pick.FileName).Length < 20_000) text = File.ReadAllText(pick.FileName); } catch { }
            if (text == null) { Say("That file couldn't be read as a key file.", true); return; }
            await CoinbaseAsync(text, fromFile: true);
        };
        paste.Click += async (s, e) =>
        {
            string text = null;
            try { text = Clipboard.GetText(); } catch { }
            if (string.IsNullOrWhiteSpace(text)) { Say("The clipboard is empty. Copy the key file's text first.", true); return; }
            await CoinbaseAsync(text, fromFile: false);
        };
        close.Click += (s, e) => Close();
        disconnect.Click += (s, e) =>
        {
            Credentials.Delete(Target);
            ConnectTodoistForm.SignalWidget();
            disconnect.Visible = false;
            Say("Disconnected. The key was removed from Credential Manager" + (stocks ? "." : " (you can also delete it on the Developer Platform)."), false);
        };
        if (stocks) AcceptButton = connect;
        CancelButton = close;
        Controls.AddRange(new Control[] { heading, help, link, token, choose, paste, status, connect, close, disconnect });
    }

    string Target => stocks ? Credentials.StocksTarget : Credentials.CoinbaseTarget;

    Button MakeButton(string text, Color back, Point at, int width)
    {
        var b = new Button
        {
            Text = text, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = Text1,
            Size = new Size(width, 34), Location = at, UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    void Busy(bool busy) => connect.Enabled = choose.Enabled = paste.Enabled = token.Enabled = !busy;

    async Task StocksAsync(string key)
    {
        Busy(true);
        Say("Checking with Finnhub…", false);
        string problem = await new MarketsService().CheckStockKey(key);
        if (problem == null && !Credentials.Write(key, Target, "finnhub", "C.A.R.S. Glance: Finnhub API key")) problem = "Couldn't save it to Credential Manager.";
        Busy(false);
        if (problem != null) { Say(problem, true); return; }
        token.Text = "";
        ConnectTodoistForm.SignalWidget();
        disconnect.Visible = true;
        Say("Connected. Add stock symbols in Settings › Markets. You can close this window.", false);
    }

    async Task CoinbaseAsync(string text, bool fromFile)
    {
        var (name, pem, problem) = CoinbaseKey.Parse(text);
        if (problem != null) { Say(problem, true); return; }
        Busy(true);
        Say("Checking the key with Coinbase…", false);
        problem = await new MarketsService().CheckCoinbaseKey(name, pem);
        if (problem == null && !Credentials.Write(pem, Target, name, "C.A.R.S. Glance: Coinbase view-only key")) problem = "Couldn't save it to Credential Manager.";
        Busy(false);
        if (problem != null) { Say(problem, true); return; }
        ConnectTodoistForm.SignalWidget();
        disconnect.Visible = true;
        Say("Connected, view only. Your portfolio appears on the panel in a moment. " +
            (fromFile ? "Now delete the key file you downloaded: Glance doesn't need it any more." : "Copy something else so the key leaves your clipboard."), false);
    }

    void Say(string text, bool error)
    {
        status.ForeColor = error ? Error : Text2;
        status.Text = text;
    }

    public static int Run(bool stocks)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.Run(new ConnectMarketsForm(stocks));
        return 0;
    }
}
