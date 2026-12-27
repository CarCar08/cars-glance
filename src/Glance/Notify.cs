// Windows notifications (1.1): event and task reminders and the morning briefing, shown under Glance's own name
// (the Start menu entry carries the app id CarCar08.CarsGlance). Buttons open links (Join, Directions, Todoist)
// straight from the notification, so nothing has to be running to handle a click.
using System.Security;
using System.Text;
using Glance.Setup;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Glance;

static class Notify
{
    static bool logged;

    public static bool Show(string title, string body, string openUrl = null, DateTime? expires = null, params (string Label, string Url)[] buttons) =>
        Send(title, body, openUrl, expires, null, buttons);

    // A timer or alarm (1.3): it stays up like a reminder, silent (Glance plays its own chime), and goes away once answered.
    public static bool Timer(string id, string title, string body, (string Label, string Url)[] buttons) =>
        Send(title, body, null, DateTime.Now.AddHours(12), id, buttons);

    public static void Remove(string id)
    {
        try { ToastNotificationManager.History.Remove(id, "timers", Product.Aumid); }
        catch (Exception) { /* none to remove */ }
    }

    static bool Send(string title, string body, string openUrl, DateTime? expires, string timer, (string Label, string Url)[] buttons)
    {
        try
        {
            var b = new StringBuilder("<toast");
            if (!string.IsNullOrEmpty(openUrl)) b.Append(" activationType=\"protocol\" launch=\"").Append(E(openUrl)).Append('"');
            if (timer != null) b.Append(" scenario=\"reminder\"");
            b.Append("><visual><binding template=\"ToastGeneric\"><text hint-maxLines=\"2\">").Append(E(title)).Append("</text>");
            if (!string.IsNullOrWhiteSpace(body)) b.Append("<text>").Append(E(body)).Append("</text>");
            b.Append("</binding></visual>");
            var actions = buttons.Where(x => !string.IsNullOrEmpty(x.Url)).Take(3).ToList();
            if (actions.Count > 0)
            {
                b.Append("<actions>");
                foreach (var (label, url) in actions)
                    b.Append("<action content=\"").Append(E(label)).Append("\" activationType=\"protocol\" arguments=\"").Append(E(url)).Append("\"/>");
                b.Append("</actions>");
            }
            if (timer != null) b.Append("<audio silent=\"true\"/>");
            b.Append("</toast>");
            var xml = new XmlDocument();
            xml.LoadXml(b.ToString());
            var toast = new ToastNotification(xml);
            if (timer != null) { toast.Tag = timer; toast.Group = "timers"; }
            if (expires is DateTime when && when > DateTime.Now) toast.ExpirationTime = new DateTimeOffset(when);
            ToastNotificationManager.CreateToastNotifier(Product.Aumid).Show(toast);
            return true;
        }
        catch (Exception ex)
        {
            if (!logged) { logged = true; Log.Write("notification: " + ex.Message); }
            return false;
        }
    }

    static string E(string s) => SecurityElement.Escape(s ?? "");

    // CarsGlance.exe --test-notification (Settings > Notifications > Send a test)
    public static int Test()
    {
        bool ok = Show("C.A.R.S. Glance", "Notifications work. Reminders for your events and tasks look like this.");
        Thread.Sleep(500);
        return ok ? 0 : 1;
    }
}
