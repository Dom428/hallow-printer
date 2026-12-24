// Hallow Printer - the tray icon (always there while it runs): Open / Scan / Print queue / Check now / Quit, and one quiet balloon
// for each new thing that needs a look (ink low, out of paper ...) - never while a game runs (it waits until the game ends).
using System;
using System.Reflection;
using WF = System.Windows.Forms;

namespace HallowPrinter
{
    public class Tray : IDisposable
    {
        readonly Controller c; WF.NotifyIcon icon;
        public Tray(Controller controller)
        {
            c = controller;
            icon = new WF.NotifyIcon { Text = "Hallow Printer", Visible = !Snap.On && !Paths.TestMode };
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowPrinter.hallow.ico")) icon.Icon = new System.Drawing.Icon(s, 16, 16); } catch { }
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Open Hallow Printer", null, (s, e) => c.Open("printers"));
            m.Items.Add("Ink and paper", null, (s, e) => c.Open("ink"));
            m.Items.Add("Print queue", null, (s, e) => c.Open("queue"));
            m.Items.Add("Scan", null, (s, e) => c.Open("scan"));
            m.Items.Add("Print a file...", null, (s, e) => c.Open("print"));   // 1.1
            m.Items.Add(new WF.ToolStripSeparator());
            m.Items.Add("Check now", null, (s, e) => c.Refresh(true));
            m.Items.Add("Quit", null, (s, e) => { if (c.Busy) { Notify("Hallow Printer is busy (" + c.BusyWhat + ") - quit when it's done."); return; } c.QuitAsking(); });
            icon.ContextMenuStrip = m;
            icon.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) c.Open("printers"); };
            icon.BalloonTipClicked += (s, e) => c.Open(c.LastNoticePage ?? "printers");
        }
        public string LastNotice;
        public void Notify(string text)
        {
            LastNotice = text;
            try { if (icon != null && icon.Visible) icon.ShowBalloonTip(5000, "Hallow Printer", text, WF.ToolTipIcon.None); } catch { }
        }
        public void SetTip(string t) { try { if (icon != null) icon.Text = t.Length > 63 ? t.Substring(0, 63) : t; } catch { } }
        public void Dispose() { try { if (icon != null) { icon.Visible = false; icon.Dispose(); icon = null; } } catch { } }
    }
}
