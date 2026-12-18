// The "Connect iCloud" window (Settings > Calendar & tasks): your Apple ID and an app-specific password you make
// at account.apple.com. The window checks them with iCloud, then keeps them in Windows Credential Manager and
// tells the running widget to fetch. The password never touches a file, a log or the screen (the box hides it).
using System.Diagnostics;
using System.Drawing;

namespace Glance;

sealed class ConnectICloudForm : Form
{
    const string AppleAccount = "https://account.apple.com/account/manage";
    static readonly Color Back = Color.FromArgb(14, 17, 22), Field = Color.FromArgb(26, 31, 38), Text1 = Color.FromArgb(240, 240, 240),
                          Text2 = Color.FromArgb(180, 182, 185), Accent = Color.FromArgb(61, 139, 255), Error = Color.FromArgb(255, 120, 110);
    readonly TextBox appleId, password;
    readonly Button connect, disconnect, cancel;
    readonly Label status;

    public ConnectICloudForm()
    {
        Text = "Connect iCloud Calendar";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        BackColor = Back;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 10.5f);
        ClientSize = new Size(520, 352);

        var title = new Label { Text = "Connect iCloud Calendar", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Location = new Point(24, 20) };
        var help = new Label
        {
            Text = "Your iCloud calendars show in the agenda without Spark. Apple doesn't let apps use your Apple ID password: " +
                   "make an app-specific password at account.apple.com (Sign-In and Security → App-Specific Passwords) and paste it here.",
            ForeColor = Text2, AutoSize = true, MaximumSize = new Size(472, 0), Location = new Point(24, 58),
        };
        var link = new LinkLabel
        {
            Text = "Open account.apple.com", AutoSize = true, Location = new Point(24, 126),
            LinkColor = Accent, ActiveLinkColor = Text1, VisitedLinkColor = Accent,
        };
        link.LinkClicked += (s, e) => { try { Process.Start(new ProcessStartInfo(AppleAccount) { UseShellExecute = true }); } catch { } };
        appleId = new TextBox
        {
            BorderStyle = BorderStyle.FixedSingle, BackColor = Field, ForeColor = Text1,
            Location = new Point(24, 160), Width = 472, PlaceholderText = "Apple ID (your iCloud e-mail address)",
        };
        password = new TextBox
        {
            UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Field, ForeColor = Text1,
            Location = new Point(24, 198), Width = 472, PlaceholderText = "App-specific password (xxxx-xxxx-xxxx-xxxx)",
        };
        status = new Label { ForeColor = Text2, AutoSize = true, MaximumSize = new Size(472, 0), Location = new Point(24, 238) };
        connect = MakeButton("Connect", Accent, new Point(396, 298));
        cancel = MakeButton("Cancel", Field, new Point(288, 298));
        disconnect = MakeButton("Disconnect", Field, new Point(24, 298));
        var (user, secret) = Credentials.ReadWithUser(ICloud.Target);
        disconnect.Visible = secret != null;
        if (disconnect.Visible)
        {
            appleId.Text = user ?? "";
            status.Text = "iCloud is connected. Paste a new app-specific password to replace it.";
        }

        connect.Click += async (s, e) => await ConnectAsync();
        cancel.Click += (s, e) => Close();
        disconnect.Click += (s, e) =>
        {
            Credentials.Delete(ICloud.Target);
            try { File.Delete(FeedService.ICloudListFile); } catch { }
            ConnectTodoistForm.SignalWidget();
            disconnect.Visible = false;
            Say("Disconnected. The password was removed from Credential Manager (you can also revoke it at account.apple.com).", false);
        };
        AcceptButton = connect;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { title, help, link, appleId, password, status, connect, cancel, disconnect });
    }

    Button MakeButton(string text, Color back, Point at)
    {
        var b = new Button
        {
            Text = text, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = Text1,
            Size = new Size(100, 34), Location = at, UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    async Task ConnectAsync()
    {
        string id = appleId.Text.Trim(), pass = password.Text.Trim();
        if (!id.Contains('@')) { Say("Type your Apple ID: the e-mail address you sign in to iCloud with.", true); return; }
        if (pass.Replace("-", "").Length < 16) { Say("Paste the app-specific password (16 letters, like abcd-efgh-ijkl-mnop). Your normal Apple ID password won't work.", true); return; }
        connect.Enabled = appleId.Enabled = password.Enabled = false;
        Say("Checking with iCloud…", false);
        try
        {
            List<CalendarInfo> calendars = await ICloud.Check(id, pass);
            if (!Credentials.Write(pass, ICloud.Target, id, "C.A.R.S. Glance: iCloud app-specific password")) { Say("Couldn't save it to Credential Manager.", true); return; }
            password.Text = "";
            ConnectTodoistForm.SignalWidget();
            disconnect.Visible = true;
            string names = string.Join(", ", calendars.Take(4).Select(c => c.Name)) + (calendars.Count > 4 ? "…" : "");
            Say($"Connected: {calendars.Count} calendar{(calendars.Count == 1 ? "" : "s")} ({names}). Turn any off in Settings. You can close this window.", false);
            connect.Text = "Done";
            connect.Enabled = true;
            connect.Click += (s, e) => Close();
        }
        catch (UnauthorizedAccessException)
        {
            Say("iCloud didn't accept that. Check the Apple ID, and use an app-specific password (not your Apple ID password).", true);
        }
        catch (Exception)
        {
            Say("Couldn't reach iCloud. Check the connection and try again.", true);
        }
        finally
        {
            if (connect.Text != "Done") { connect.Enabled = appleId.Enabled = password.Enabled = true; password.Focus(); }
        }
    }

    void Say(string text, bool error)
    {
        status.ForeColor = error ? Error : Text2;
        status.Text = text;
    }

    public static int Run()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.Run(new ConnectICloudForm());
        return 0;
    }
}
