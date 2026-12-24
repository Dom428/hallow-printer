// Hallow Printer - the window: Printers (every printer Windows knows, its state in plain words, the default, duplicates with Clean
// up, printers on the network that Windows doesn't have), Ink and paper (levels as bars in their own colours, what the printer
// says), Print queue (jobs per printer: pause, resume, cancel), Scan (scanner, settings, preview of the pages, save), Fix offline
// (one printer: Windows' view, the network, what to change), Settings. All built in code; colours come from Theme.xaml.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HallowPrinter
{
    public partial class MainWindow : Window
    {
        readonly Controller C; public bool ClosingForQuit;
        public string Page = "printers";
        ScrollViewer scroll; double keepScroll;
        readonly DispatcherTimer soon;

        public MainWindow(Controller c)
        {
            C = c; Title = "Hallow Printer"; Width = 1100; Height = 760; MinWidth = 760; MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; soon.Tick += (s, e) => { soon.Stop(); Refresh(); };
            Rebuild();
            c.Changed += () => { if (!c.SnapMode) Dispatcher.BeginInvoke(new Action(() => { if (!soon.IsEnabled) soon.Start(); })); };
            Closing += (s, e) =>
            {
                if (ClosingForQuit) return;
                e.Cancel = true;
                if (C.S.CloseToTray) { Hide(); return; }
                if (C.Busy) { Ask.Tell(this, "Hallow Printer is busy", "Hallow Printer is " + C.BusyWhat + " right now. Close it when that's done."); return; }
                Dispatcher.BeginInvoke(new Action(C.QuitAsking));   // 1.3: after Closing is over - Quit closes this window itself, which WPF refuses while it is closing (the crash on quit)
            };
            KeyDown += (s, e) => { if (e.Key == Key.F5) C.Refresh(true); };
            HookDrop();   // 1.1: drop a PDF or pictures to print them
        }
        public void Bring() { if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal; Show(); Activate(); }
        public void Go(string page)
        {
            Page = page;
            if (page == "scan" && !C.Scan.Loaded && !C.Scan.Loading) C.LoadScanners();
            Rebuild();
        }
        void Refresh() { if (scroll != null) keepScroll = scroll.VerticalOffset; Rebuild(); }

        public void Rebuild()
        {
            Ui.Prepare(this);
            var root = new DockPanel { LastChildFill = true };
            var top = Nav(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            var bar = StatusBar(); DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
            if (!string.IsNullOrEmpty(C.Message)) { var m = MessageBar(C.Message, () => C.Say(null)); DockPanel.SetDock(m, Dock.Top); root.Children.Add(m); }
            UIElement body;
            switch (Page)
            {
                case "ink": body = InkPage(); break;
                case "queue": body = QueuePage(); break;
                case "scan": body = ScanPage(); break;
                case "print": body = PrintPage(); break;
                case "fix": body = C.Fix == null ? PrintersPage() : FixPage(); break;
                case "settings": body = SettingsPage(); break;
                default: body = PrintersPage(); break;
            }
            root.Children.Add(body);
            Content = root;
            if (scroll != null && keepScroll > 0) { var k = keepScroll; scroll.Loaded += (s, e) => scroll.ScrollToVerticalOffset(k); scroll.ScrollToVerticalOffset(k); }
            keepScroll = 0;
        }

        // ================================================================ parts
        static TextBlock T(string text, double size, string brushKey, FontWeight w) { return new TextBlock { Text = text, FontSize = size, Foreground = Ui.Res(brushKey), FontWeight = w, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; }
        static TextBlock Muted(string text) { return T(text, 11.5, "Muted", FontWeights.Normal); }
        static TextBlock Wrap(string text, string brushKey) { return new TextBlock { Text = text, FontSize = 12.5, Foreground = Ui.Res(brushKey), TextWrapping = TextWrapping.Wrap }; }
        static TextBlock WrapMuted(string text) { var t = Wrap(text, "Muted"); t.FontSize = 11.5; return t; }
        static FrameworkElement Ic(string name, double size, Brush b) { var i = Icons.Make(name, size, b); i.VerticalAlignment = VerticalAlignment.Center; return i; }
        static void AName(UIElement e, string name) { System.Windows.Automation.AutomationProperties.SetName(e, name); }
        static Brush Green { get { return Pal.B("#6ED28C"); } }
        static Brush Red { get { return Pal.B("#E05A64"); } }
        static Brush Amber { get { return Pal.B("#FFB060"); } }
        Border MessageBar(string text, Action close)
        {
            var g = new DockPanel();
            var x = Ui.IconBtn("x", "Dismiss", close); DockPanel.SetDock(x, Dock.Right); g.Children.Add(x);
            var ic = Ic("circle-info", 15, Accent.Brush); ic.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(ic, Dock.Left); g.Children.Add(ic);
            var tb = Wrap(text, "Text"); tb.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(tb);
            return new Border { Child = g, Background = Ui.Res("Panel"), Padding = new Thickness(24, 8, 16, 8) };
        }
        UIElement Header(string title, string sub, params UIElement[] right)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var sp = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var r in right) { if (r == null) continue; var fe = r as FrameworkElement; if (fe != null) fe.Margin = new Thickness(8, 0, 0, 4); sp.Children.Add(r); }
            DockPanel.SetDock(sp, Dock.Right); dp.Children.Add(sp);
            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (sub != null) { var s = WrapMuted(sub); s.FontSize = 12; s.Margin = new Thickness(0, 4, 12, 0); left.Children.Add(s); }
            dp.Children.Add(left);
            return dp;
        }
        static Border Chip(string text, string fg, string bgHex, byte alpha)
        {
            var c = Pal.C(bgHex);
            return new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Background = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Pal.B(fg) } };
        }
        static Border GoodChip(string t) { return Chip(t, Look.IsLight ? "#1B7A44" : "#6ED28C", "#6ED28C", 0x26); }
        static Border BadChip(string t) { return Chip(t, "#E05A64", "#E05A64", 0x30); }
        static Border WarnChip(string t) { return Chip(t, "#FFB060", "#E0A030", 0x26); }
        static Border QuietChip(string t) { return Chip(t, "#8F88A0", "#8F88A0", 0x22); }
        static Border AccentChip(string t) { var c = Accent.Color; return new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Background = new SolidColorBrush(Color.FromArgb(0x2E, c.R, c.G, c.B)), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = t, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Accent.Brush } }; }
        static Border Card(UIElement child) { return new Border { Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 14, 20, 16), Margin = new Thickness(0, 0, 0, 14), Child = child }; }
        Border Notice(string icon, Brush iconBrush, UIElement content)
        {
            var dp = new DockPanel();
            var ic = Ic(icon, 15, iconBrush); ic.VerticalAlignment = VerticalAlignment.Top; ic.Margin = new Thickness(0, 2, 12, 0); DockPanel.SetDock(ic, Dock.Left); dp.Children.Add(ic);
            dp.Children.Add(content);
            return new Border { Child = dp, Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 14) };
        }
        static UIElement WithButton(UIElement text, UIElement button)
        {
            var dp = new DockPanel(); var fe = button as FrameworkElement; if (fe != null) { fe.Margin = new Thickness(12, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center; }
            DockPanel.SetDock(button, Dock.Right); dp.Children.Add(button); dp.Children.Add(text); return dp;
        }
        ScrollViewer Scroller(UIElement child) { var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = child, Focusable = false }; scroll = sv; return sv; }
        static StackPanel PageStack() { return new StackPanel { Margin = new Thickness(24, 20, 24, 24) }; }
        static DockPanel Row(FrameworkElement icon, string title, string sub, UIElement right)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            if (icon != null) { icon.Margin = new Thickness(0, 2, 12, 0); icon.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(icon, Dock.Left); dp.Children.Add(icon); }
            if (right != null) { var fe = right as FrameworkElement; if (fe != null) { fe.Margin = new Thickness(12, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center; } DockPanel.SetDock(right, Dock.Right); dp.Children.Add(right); }
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T(title, 12.5, "Text", FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(sub)) { var s = WrapMuted(sub); s.Margin = new Thickness(0, 2, 0, 0); sp.Children.Add(s); }
            dp.Children.Add(sp);
            return dp;
        }
        static Button Primary(string label, string tip, Action click)
        {
            var b = new Button { Content = label, Style = Ui.St("Accent"), Padding = new Thickness(16, 7, 16, 7), ToolTip = tip };
            if (click != null) b.Click += (s, e) => click(); return b;
        }
        static Button Quiet(string label, string tip, Action click) { var b = Ui.Ghost(label, tip, click); b.Margin = new Thickness(0, 0, 6, 4); return b; }
        static WrapPanel Actions(double indent) { return new WrapPanel { Margin = new Thickness(indent, 8, 0, 0) }; }

        // ================================================================ navigation
        UIElement Nav()
        {
            var g = new Grid { Height = 52 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(new Image { Source = Program.AppIcon(), Width = 22, Height = 22, Margin = new Thickness(0, 0, 9, 0) });
            brand.Children.Add(T("Hallow Printer", 14, "Text", FontWeights.SemiBold));
            g.Children.Add(brand);
            var tabs = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
            var att = C.AlertsNow.Count(a => a.Kind == "offline" || a.Kind == "dup");
            tabs.Children.Add(NavItem("printers", "Printers", att > 0 ? att.ToString() : null));
            var ink = C.AlertsNow.Count(a => a.Kind == "ink" || a.Kind == "paper");
            tabs.Children.Add(NavItem("ink", "Ink and paper", ink > 0 ? ink.ToString() : null));
            tabs.Children.Add(NavItem("queue", "Queue", C.R.Jobs.Count > 0 ? C.R.Jobs.Count.ToString() : null));
            tabs.Children.Add(NavItem("scan", "Scan", C.Scan.Pages.Count > 0 ? C.Scan.Pages.Count.ToString() : null));
            tabs.Children.Add(NavItem("print", "Print", C.Print.Backs != null ? "backs" : null));
            if (C.Fix != null) tabs.Children.Add(NavItem("fix", "Fix", null));
            Grid.SetColumn(tabs, 1); g.Children.Add(tabs);
            var gear = new SwitchToggle { Content = "Settings", Tag = "icon", Style = Ui.St("Ghost"), Padding = new Thickness(9, 8, 9, 8), ToolTip = "Settings", IsChecked = Page == "settings", Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            gear.Click += (s, e) => Go("settings"); AName(gear, "Settings");
            Grid.SetColumn(gear, 2); g.Children.Add(gear);
            return new Border { Background = Ui.Res("Bg"), Child = g };
        }
        UIElement NavItem(string page, string label, string count)
        {
            bool on = Page == page;
            var tb = new TextBlock(); tb.Inlines.Add(new System.Windows.Documents.Run(label));
            if (count != null) tb.Inlines.Add(new System.Windows.Documents.Run("  " + count) { FontWeight = FontWeights.Normal, Foreground = Ui.Res("Muted") });
            var b = new SwitchToggle { Content = tb, Style = Ui.St("Tab"), IsChecked = on };
            b.Click += (s, e) => Go(page); AName(b, label);
            return b;
        }
        UIElement StatusBar()
        {
            var dp = new DockPanel { Margin = new Thickness(20, 0, 20, 0) };
            var v = Muted("v" + Program.Version); v.FontSize = 11; DockPanel.SetDock(v, Dock.Right); dp.Children.Add(v);
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (C.GameNow)
            {
                var gi = Ic("gamepad", 12, Amber); gi.Margin = new Thickness(0, 0, 6, 0); left.Children.Add(gi);
                var gt = T("A game is running - notices wait", 11, "Text", FontWeights.Normal); gt.Foreground = Amber; gt.Margin = new Thickness(0, 0, 14, 0); left.Children.Add(gt);
            }
            if (C.Busy)
            {
                var bi = Ic("spinner", 11, Accent.Brush); bi.Margin = new Thickness(0, 0, 6, 0); left.Children.Add(bi);
                var bt = T(char.ToUpperInvariant(C.BusyWhat[0]) + C.BusyWhat.Substring(1) + "...", 11, "Text", FontWeights.Normal); bt.Margin = new Thickness(0, 0, 14, 0); left.Children.Add(bt);
            }
            var bits = new List<string>();
            if (C.Checking) bits.Add("Looking at the printers...");
            else if (C.LastCheck.HasValue) bits.Add("Checked " + Fmt.Time(C.LastCheck.Value) + "  ·  F5 checks again");
            bits.Add(C.R.Network.Count == 1 ? "1 device on the network" : C.R.Network.Count + " devices on the network");
            var r = Muted(string.Join("  ·  ", bits)); r.FontSize = 11; left.Children.Add(r);
            dp.Children.Add(left);
            return new Border { Background = Ui.Res("Panel"), Height = 28, Child = dp };
        }
        Button CheckButton() { var b = Ui.Ghost(C.Checking ? "Checking..." : "Check now", "Look at the printers again (F5) - read only", () => C.Refresh(true)); b.IsEnabled = !C.Checking && !C.Busy; return b; }

        // ================================================================ Printers
        UIElement PrintersPage()
        {
            var sp = PageStack(); var r = C.R; var real = r.Real;
            var def = r.Printers.FirstOrDefault(p => p.IsDefault);
            string sub = !r.Looked ? (C.Checking ? "Looking at the printers..." : null)
                : Fmt.Count(real.Count, "printer") + (def != null ? "  ·  default: " + Alerts.Short(def.Name) : "  ·  no default printer");
            // 1.1: Tidy up printers - every duplicate at once (one dialog that lists what goes)
            Button tidy = null;
            if (r.Dups.Count > 0) { tidy = Ui.Btn("Tidy up printers", "Remove every duplicate queue at once - asks first and lists exactly what goes", () => C.TidyUp()); tidy.IsEnabled = !C.Busy; AName(tidy, "Tidy up printers"); }
            sp.Children.Add(Header("Printers", sub, tidy, CheckButton()));
            if (r.Problem != null) sp.Children.Add(Notice("triangle-exclamation", Amber, Wrap(r.Problem, "Text")));
            bool accentUsed = false;
            // duplicates first: they're the classic cause of "offline"
            foreach (var g in r.Dups)
            {
                var st = new StackPanel();
                st.Children.Add(T("The same printer is in Windows " + (g.Extra.Count == 1 ? "twice" : (g.Extra.Count + 1) + " times"), 13.5, "Text", FontWeights.SemiBold));
                var why = WrapMuted(g.Why); why.Margin = new Thickness(0, 4, 0, 6); st.Children.Add(why);
                foreach (var p in g.All)
                {
                    var keep = p == g.Keep;
                    st.Children.Add(Row(Ic("print", 14, keep ? (p.Offline ? Amber : Green) : Ui.Res("Muted")), p.Name, p.Plain + "  ·  " + p.PortWords, keep ? GoodChip("Keep") : (UIElement)QuietChip("Remove")));
                }
                var acts = Actions(0);
                var keepName = g.Keep.Name;
                var go = new Button { Content = g.Extra.Count == 1 ? "Clean up" : "Clean up " + g.Extra.Count, Style = Ui.St(accentUsed ? "Btn" : "Accent"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 4), ToolTip = "Remove the extra queue (asks first; the driver and the printer aren't touched)", IsEnabled = !C.Busy };
                go.Click += (s, e) => C.CleanUp(keepName); acts.Children.Add(go); accentUsed = true;
                if (g.Keep.Offline && g.Keep.NetworkPort) acts.Children.Add(Quiet("Fix offline", "Find it on the network and point Windows at it", () => C.StartFix(keepName)));
                st.Children.Add(acts);
                sp.Children.Add(Notice("copy", Amber, st));
            }
            foreach (var p in r.LoneCopies)
            {
                var name = p.Name;
                sp.Children.Add(Notice("circle-info", Ui.Res("Muted"), WithButton(Wrap("\"" + p.Name + "\" has \"(Copy)\" in its name, but the original is gone - this one is the one that's left. Nothing needs fixing; the name can be tidied.", "Text"), Quiet("Tidy the name", "Rename it (asks first)", () => C.TidyName(name)))));
            }
            // the printers
            var list = new StackPanel(); list.Children.Add(Ui.Label("In Windows"));
            if (real.Count == 0) list.Children.Add(WrapMuted(r.Looked ? "Windows has no printers yet. Add one with Windows Settings > Bluetooth & devices > Printers & scanners > Add device." : "Looking..."));
            foreach (var p in real.OrderByDescending(x => x.IsDefault).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) list.Children.Add(PrinterRow(p, ref accentUsed));
            sp.Children.Add(Card(list));
            var virt = r.Printers.Where(p => p.Virtual).ToList();
            if (virt.Count > 0)
            {
                var vl = new StackPanel(); vl.Children.Add(Ui.Label("Also in Windows (they save a file)"));
                foreach (var p in virt)
                {
                    var name = p.Name; UIElement right = p.IsDefault ? (UIElement)AccentChip("Default") : Quiet("Make default", null, () => C.SetDefault(name));
                    vl.Children.Add(Row(Ic("file", 14, Ui.Res("Muted")), p.Name, null, right));
                }
                sp.Children.Add(Card(vl));
            }
            if (r.NotInWindows.Count > 0)
            {
                var nl = new StackPanel(); nl.Children.Add(Ui.Label("On the network, not in Windows"));
                foreach (var f in r.NotInWindows) nl.Children.Add(Row(Ic("wifi", 14, Ui.Res("Muted")), f.Model ?? f.Name, f.Address + (f.Scans ? "  ·  can scan" : "") + (f.Via.Count > 0 ? "  ·  found by " + string.Join(" and ", f.Via.Select(v => v == "address" ? "its address (Settings)" : v)) : ""), null));
                var add = WrapMuted("To print to one of these, add it with Windows Settings > Printers & scanners > Add device - Windows sets it up with its own driver, no vendor software needed. Scanning works from the Scan tab either way.");
                add.Margin = new Thickness(0, 6, 0, 6); nl.Children.Add(add);
                var ws = Quiet("Open Windows' printer settings", null, () => C.OpenUrl("ms-settings:printers")); ws.HorizontalAlignment = HorizontalAlignment.Left; nl.Children.Add(ws);
                sp.Children.Add(Card(nl));
            }
            return Scroller(sp);
        }
        UIElement PrinterRow(PrinterInfo p, ref bool accentUsed)
        {
            var name = p.Name; var box = new StackPanel { Margin = new Thickness(0, 6, 0, 10) };
            Brush ib = p.Offline || p.Problem ? (p.Offline ? Amber : Red) : Green;
            var chips = new StackPanel { Orientation = Orientation.Horizontal };
            if (p.IsDefault) chips.Children.Add(AccentChip("Default"));
            var dupExtra = C.R.Dups.Any(g => g.Extra.Contains(p));
            if (dupExtra) { var c = WarnChip("Duplicate"); c.Margin = new Thickness(6, 0, 0, 0); chips.Children.Add(c); }
            var head = Row(Ic("print", 16, ib), p.Name, null, chips); head.Margin = new Thickness(0);
            box.Children.Add(head);
            DeviceReport rep; C.R.Reports.TryGetValue(p.Name, out rep);
            var line = p.Plain + "  ·  " + p.PortWords;
            if (rep != null && rep.Ok)
            {
                var low = rep.Supplies.Count(s => s.Low(C.S.LowInkPercent));
                var said = rep.PlainReasons();
                if (said.Count > 0) line += "\nThe printer says: " + string.Join(", ", said).ToLowerInvariant();
                else if (rep.Supplies.Count > 0) line += "\nInk: " + string.Join(", ", rep.Supplies.Select(s => ShortSupply(s.Name) + " " + s.Level)) + (low > 0 ? " (low)" : "");
            }
            var sub = WrapMuted(line); sub.Margin = new Thickness(28, 2, 0, 0); box.Children.Add(sub);
            var acts = Actions(28);
            if (p.Offline && p.NetworkPort && !dupExtra)
            {
                var fx = new Button { Content = "Fix offline", Style = Ui.St(accentUsed ? "Btn" : "Accent"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 4), IsEnabled = !C.Busy, ToolTip = "Find it on the network and point Windows at it" };
                fx.Click += (s, e) => C.StartFix(name); acts.Children.Add(fx); accentUsed = true;
            }
            if (!p.IsDefault) acts.Children.Add(Quiet("Make default", "Print here unless an app picks another one", () => C.SetDefault(name)));
            acts.Children.Add(Quiet("Test page", "Windows' own test page (asks first)", () => C.TestPage(name)));
            if (C.WebPage(p.Name) != null) acts.Children.Add(Quiet("Open the printer's own page", "Its built-in web page: firmware, Wi-Fi, cartridges and other settings only the printer has", () => C.OpenUrl(C.WebPage(name))));
            if (p.NetworkPort && !(p.Offline && !dupExtra)) acts.Children.Add(Quiet("Fix...", "Not printing? Check the network address, restart the Print Spooler, clear stuck jobs", () => C.StartFix(name)));
            if (p.Jobs > 0) acts.Children.Add(Quiet("Queue (" + p.Jobs + ")", null, () => Go("queue")));
            box.Children.Add(acts);
            return box;
        }
        static string ShortSupply(string n) { var s = (n ?? "").Replace(" Cartridge", "").Replace(" cartridge", "").Replace(" ink", "").Replace(" Ink", ""); return s.Length > 18 ? s.Substring(0, 17) + "…" : s; }

        // ================================================================ Ink and paper
        UIElement InkPage()
        {
            var sp = PageStack(); var r = C.R;
            sp.Children.Add(Header("Ink and paper", "Straight from each printer over your home network (IPP, or SNMP when IPP doesn't answer) - no vendor app, no account.", CheckButton()));
            var shown = new HashSet<DeviceReport>(); int cards = 0;
            foreach (var p in r.Real.OrderByDescending(x => x.IsDefault).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                DeviceReport rep; r.Reports.TryGetValue(p.Name, out rep);
                if (rep != null && rep.Ok && shown.Contains(rep)) continue;   // a duplicate queue of a printer already shown
                if (rep != null && rep.Ok) shown.Add(rep);
                var st = new StackPanel();
                var title = rep != null && rep.Ok && rep.Model != null ? rep.Model : Alerts.Short(p.Name);
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                Border chip = rep == null ? QuietChip(p.Port == PortKind.Usb ? "USB" : "Not reachable") : !rep.Ok ? QuietChip("No answer") : rep.PaperOut || rep.Jammed ? BadChip(rep.PaperOut ? "Out of paper" : "Paper jam") : rep.Supplies.Any(s => s.Empty) ? BadChip("Cartridge empty") : rep.Supplies.Any(s => s.Low(C.S.LowInkPercent)) ? WarnChip("Ink low") : GoodChip(rep.State == "processing" ? "Printing" : "Ready");
                DockPanel.SetDock(chip, Dock.Right); head.Children.Add(chip);
                var hi = Ic("print", 16, Accent.Brush); hi.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(hi, Dock.Left); head.Children.Add(hi);
                head.Children.Add(T(title, 15, "Text", FontWeights.SemiBold));
                st.Children.Add(head);
                string sub;
                if (rep == null) sub = p.Port == PortKind.Usb ? "USB printers don't share their ink levels with Windows - its own screen or lights show them." : "Hallow Printer didn't find it on the network, so it couldn't ask. Is it on? Printers tab > Fix offline helps.";
                else if (!rep.Ok) sub = rep.Error + " Some printers only answer with IPP or SNMP switched on in their own page (Network > Protocols).";
                else sub = "Windows calls it \"" + p.Name + "\"  ·  from " + rep.Source + (rep.When != default(DateTime) ? " at " + Fmt.Time(rep.When) : "");
                var sb = WrapMuted(sub); sb.Margin = new Thickness(26, 0, 0, 8); st.Children.Add(sb);
                if (rep != null && rep.Ok)
                {
                    foreach (var reason in rep.PlainReasons())
                    {
                        var rr = new DockPanel { Margin = new Thickness(26, 2, 0, 6) };
                        var ri = Ic("triangle-exclamation", 13, rep.PaperOut || rep.Jammed ? Red : Amber); ri.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(ri, Dock.Left); rr.Children.Add(ri);
                        rr.Children.Add(Wrap(reason, "Text")); st.Children.Add(rr);
                    }
                    if (rep.Supplies.Count == 0) { var n = WrapMuted("The printer didn't list its cartridges."); n.Margin = new Thickness(26, 0, 0, 0); st.Children.Add(n); }
                    foreach (var s in rep.Supplies) { st.Children.Add(SupplyRow(s)); var fr = InkForecastRow(p.Name, rep, s); if (fr != null) st.Children.Add(fr); var fp = CartridgePagesRow(p.Name, rep, s); if (fp != null) st.Children.Add(fp); var fm = InkMarkRow(p.Name, s); if (fm != null) st.Children.Add(fm); }   // 1.1: the forecast; 1.5: pages on it; 1.4: printed faint
                    if (rep.MediaReady.Count > 0) { var m = WrapMuted("Paper loaded: " + string.Join(", ", rep.MediaReady.Select(Media))); m.Margin = new Thickness(26, 8, 0, 0); st.Children.Add(m); }
                }
                var page = C.WebPage(p.Name); var caps = C.CleanFor(p.Name);
                if (page != null || caps != null)
                {
                    var a = Actions(26); var nm = p.Name;
                    if (caps != null)   // 1.2: Clean print head / Deeper clean (HP printers that offer it over the network)
                    {
                        bool paper = rep != null && rep.Ok && (rep.PaperOut || rep.Jammed), cleaning = C.CleaningNow != null;
                        string why = cleaning ? (C.JobKind == HpClean.Report ? "The print quality report is printing" : "A cleaning is running - the test page comes out when it's done") : paper ? "Add paper first - the cleaning ends by printing a test page" : null;
                        if (C.AskingAboutPage(nm))   // 1.4: how did the test page / quality report come out?
                        {
                            var q = Wrap("How did the page come out?", "Text"); q.Margin = new Thickness(26, 10, 0, 0); st.Children.Add(q);
                            var qa = Actions(26);
                            var b1 = Quiet("Black faint or missing", "The black text or block is pale, streaky or not there", () => C.PageCameOut(nm, "black")); AName(b1, "Black faint or missing"); qa.Children.Add(b1);
                            var b2 = Quiet("Colour faint or missing", "A colour block is pale, streaky or not there", () => C.PageCameOut(nm, "colour")); AName(b2, "Colour faint or missing"); qa.Children.Add(b2);
                            var b3 = Quiet("Looks fine", "Everything printed solid", () => C.PageCameOut(nm, "fine")); AName(b3, "Looks fine"); qa.Children.Add(b3);
                            st.Children.Add(qa);
                        }
                        int week = C.CleaningsThisWeek(nm); var times = C.CleanedAt(nm);   // 1.3: cleaning history
                        if (week >= 2) { var wn = Notice("triangle-exclamation", Amber, Wrap("Cleaned " + week + " times this week. Still faint or missing? The cartridge is probably empty or dried out - its level is only the printer's estimate. Print a quality report to see which one.", "Text")); wn.Margin = new Thickness(0, 0, 0, 6); st.Children.Add(wn); }
                        else if (times.Count > 0) { var lc = WrapMuted("Last cleaned " + Fmt.When(times[times.Count - 1])); lc.Margin = new Thickness(26, 8, 0, 0); st.Children.Add(lc); }
                        if (caps.Has(HpClean.Normal)) { var b = Quiet(cleaning && C.CleaningNow == nm && C.JobKind != HpClean.Report ? "Cleaning..." : "Clean print head", why ?? "For faded pages or gaps in the text - uses a little ink, then prints a test page (asks first)", () => C.CleanPrintHead(nm, false)); b.IsEnabled = why == null && !C.Busy; AName(b, "Clean print head"); a.Children.Add(b); }
                        if (caps.Has(HpClean.Deep)) { var b = Quiet("Deeper clean", why ?? "When a normal cleaning didn't clear the gaps - uses more ink (asks first)", () => C.CleanPrintHead(nm, true)); b.IsEnabled = why == null && !C.Busy; AName(b, "Deeper clean"); a.Children.Add(b); }
                        if (caps.Has(HpClean.Report)) { var b = Quiet(cleaning && C.CleaningNow == nm && C.JobKind == HpClean.Report ? "Printing report..." : "Print quality report", why ?? "One page that shows which cartridge is the problem - black text and a block of each colour (asks first)", () => C.PrintQualityReport(nm)); b.IsEnabled = why == null && !C.Busy; AName(b, "Print quality report"); a.Children.Add(b); }   // 1.3
                    }
                    if (page != null) a.Children.Add(Quiet("Open the printer's own page", "Cartridge details, cleaning and alignment are there", () => C.OpenUrl(C.WebPage(nm))));
                    st.Children.Add(a);
                }
                var pg = PagesSection(p.Name, rep); if (pg != null) st.Children.Add(pg);   // 1.5: pages printed over time
                sp.Children.Add(Card(st)); cards++;
            }
            if (cards == 0) sp.Children.Add(Notice("circle-info", Accent.Brush, Wrap(r.Looked ? "No printers to ask yet." : "Looking at the printers...", "Text")));
            var note = WrapMuted("Levels are what the printer itself reports, so they match its own screen. HP+ and Instant Ink printers report the same way - Hallow Printer only reads - it never changes a printer's settings, cartridges or subscription; a cleaning or a quality report runs only when you click it and say yes. A low-ink notice comes once per cartridge (Settings > Alerts), never during a game. \"Runs out around\" is worked out from the levels kept on this PC at the pace you've been printing; \"Buy soon\" is only a reminder - there's no shop and no link.");
            note.Margin = new Thickness(4, 0, 0, 0); sp.Children.Add(note);
            return Scroller(sp);
        }
        static string Media(string m)
        {
            var s = (m ?? "").ToLowerInvariant();
            if (s.Contains("a4")) return "A4"; if (s.Contains("letter")) return "Letter"; if (s.Contains("legal")) return "Legal"; if (s.Contains("4x6") || s.Contains("100x150")) return "Photo 4×6"; if (s.Contains("a5")) return "A5";
            return m;
        }
        // 1.4: under a cartridge you saw print faint
        UIElement InkMarkRow(string printer, Supply s)
        {
            var m = C.MarkFor(printer, s); if (m == null) return null;
            var at = InkHistory.Parse(m.At);
            var sp = new StackPanel();
            sp.Children.Add(Wrap("Printed faint or nothing" + (at != null ? " on " + at.Value.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "") + " - probably empty or dried out, whatever its level says. A new cartridge clears this by itself.", "Text"));
            var a = Actions(0); var nm = printer; var sup = s;
            var b = Quiet("It's fixed", "It prints fine again - forget this", () => C.InkFixed(nm, sup)); AName(b, "It's fixed"); a.Children.Add(b); sp.Children.Add(a);
            var n = Notice("triangle-exclamation", Amber, sp); n.Margin = new Thickness(26, 4, 0, 6); return n;
        }
        UIElement SupplyRow(Supply s)
        {
            var g = new Grid { Margin = new Thickness(26, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            // the colour dots
            var dots = new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var cols = s.Colors.Count > 0 ? s.Colors : new List<string> { "#808080" };
            if (cols.Count == 1) dots.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = DotBrush(cols[0]), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1) });
            else for (int i = 0; i < Math.Min(3, cols.Count); i++) dots.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = DotBrush(cols[i]), HorizontalAlignment = i == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = i == 2 ? VerticalAlignment.Bottom : VerticalAlignment.Top, Margin = i == 2 ? new Thickness(3.5, 0, 0, 0) : new Thickness(0) });
            g.Children.Add(dots);
            var name = T(s.Name, 12.5, "Text", FontWeights.Normal); name.Margin = new Thickness(0, 0, 12, 0); Grid.SetColumn(name, 1); g.Children.Add(name);
            var bar = new ProgressBar { Style = Ui.St("Prog"), Height = 8, Minimum = 0, Maximum = 100, Value = s.Known ? Math.Max(s.Percent, s.Percent > 0 ? 2 : 0) : s.Percent == Supply.SomeLeft ? 50 : 0, Foreground = BarBrush(cols), VerticalAlignment = VerticalAlignment.Center, Opacity = s.Known ? 1 : 0.45 };
            AName(bar, s.Name + " " + s.Level);
            Grid.SetColumn(bar, 2); g.Children.Add(bar);
            var lvl = T(s.Empty ? "empty" : s.Low(C.S.LowInkPercent) ? "low · " + s.Level : s.Level, 12, "Text", s.Low(C.S.LowInkPercent) ? FontWeights.SemiBold : FontWeights.Normal);
            lvl.HorizontalAlignment = HorizontalAlignment.Right; lvl.Margin = new Thickness(10, 0, 0, 0);
            if (s.Empty) lvl.Foreground = Red; else if (s.Low(C.S.LowInkPercent)) lvl.Foreground = Amber; else if (!s.Known) lvl.Foreground = Ui.Res("Muted");
            Grid.SetColumn(lvl, 3); g.Children.Add(lvl);
            return g;
        }
        // the dot is the ink's own colour (black with a thin ring); the bar of black ink is a neutral grey in dark mode (a black bar
        // wouldn't show on a dark card) and near-black in light mode
        static Brush DotBrush(string hex) { return hex == "#000000" ? new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x12)) : InkBrush(hex); }
        static Brush InkBrush(string hex)
        {
            if (hex == "#000000") return Look.IsLight ? Ui.Res("Text") : new SolidColorBrush(Color.FromRgb(0xA8, 0xA4, 0xB4));
            var c = (Color)ColorConverter.ConvertFromString(hex);
            if (Look.IsLight && hex == "#FFFF00") c = Color.FromRgb(0xE8, 0xC8, 0x00);
            return new SolidColorBrush(c);
        }
        static Brush BarBrush(List<string> cols)
        {
            if (cols.Count <= 1) return InkBrush(cols.Count == 0 ? "#808080" : cols[0]);
            var lg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < cols.Count; i++)
            {
                var b = InkBrush(cols[i]) as SolidColorBrush; var c = b != null ? b.Color : Colors.Gray;
                lg.GradientStops.Add(new GradientStop(c, i / (double)cols.Count)); lg.GradientStops.Add(new GradientStop(c, (i + 1) / (double)cols.Count));
            }
            return lg;
        }

        // ================================================================ Print queue
        UIElement QueuePage()
        {
            var sp = PageStack(); var r = C.R;
            sp.Children.Add(Header("Print queue", r.Jobs.Count == 0 ? "Nothing waiting to print." : Fmt.Count(r.Jobs.Count, "job") + " waiting", CheckButton()));
            var printers = r.Printers.Where(p => p.Jobs > 0 || p.Paused).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var n in r.Jobs.Select(j => j.Printer).Distinct()) if (!printers.Any(p => p.Name == n)) printers.Add(new PrinterInfo { Name = n });
            if (printers.Count == 0) sp.Children.Add(Card(Row(Ic("circle-check", 18, Green), "The queue is empty", "Print jobs show up here while they wait or print. Cancel, pause and resume work from here.", null)));
            foreach (var p in printers)
            {
                var st = new StackPanel(); var name = p.Name; var jobs = r.Jobs.Where(j => j.Printer == p.Name).ToList();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var right = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
                right.Children.Add(Quiet(p.Paused ? "Resume printer" : "Pause printer", p.Paused ? "Jobs print again" : "Jobs wait until you resume (Windows may ask for admin)", () => C.PausePrinter(name, !p.Paused)));
                if (jobs.Count > 1) right.Children.Add(Quiet("Cancel all", "Asks first", () => C.CancelAll(name)));
                DockPanel.SetDock(right, Dock.Right); head.Children.Add(right);
                var hs = new StackPanel(); hs.Children.Add(T(Alerts.Short(p.Name), 14, "Text", FontWeights.SemiBold)); hs.Children.Add(Muted(p.Plain + (p.Paused ? "  ·  paused - jobs wait" : "")));
                head.Children.Add(hs); st.Children.Add(head);
                foreach (var j in jobs.OrderBy(x => x.Submitted ?? DateTime.MaxValue))
                {
                    var jj = j;
                    var bits = new List<string>();
                    if (!string.IsNullOrEmpty(j.Owner)) bits.Add(j.Owner);
                    if (j.Pages > 0) bits.Add(Fmt.Count(j.Pages, "page")); if (j.Size > 0) bits.Add(Fmt.Size(j.Size));
                    if (j.Submitted.HasValue) bits.Add("sent " + Fmt.Time(j.Submitted.Value));
                    var acts = new StackPanel { Orientation = Orientation.Horizontal };
                    var pr = Ui.Ghost(j.Paused ? "Resume" : "Pause", null, () => C.JobPause(jj, !jj.Paused)); pr.Margin = new Thickness(0, 0, 4, 0); acts.Children.Add(pr);
                    acts.Children.Add(Ui.Ghost("Cancel job", "Remove it from the queue (asks first)", () => C.CancelJob(jj)));
                    var row = Row(Ic("file-lines", 15, j.Stuck ? Amber : Ui.Res("Muted")), j.Document ?? "Untitled", j.Plain + "  ·  " + string.Join("  ·  ", bits), acts);
                    st.Children.Add(row);
                }
                if (jobs.Any(j => j.Stuck))
                {
                    var stuck = WrapMuted("A job that stays on \"Error\" or \"Being cancelled\" is stuck. Fix > Clear stuck jobs restarts the Print Spooler and clears it.");
                    var dp = WithButton(stuck, Quiet("Fix...", null, () => C.StartFix(name))); ((FrameworkElement)dp).Margin = new Thickness(27, 8, 0, 0); st.Children.Add(dp);
                }
                sp.Children.Add(Card(st));
            }
            sp.Children.Add(HistoryCard());   // 1.1: printed lately
            return Scroller(sp);
        }

        // ================================================================ Fix offline
        UIElement FixPage()
        {
            var f = C.Fix; var sp = PageStack(); var p = C.R.Printer(f.Printer) ?? new PrinterInfo { Name = f.Printer };
            var again = Ui.Ghost(f.Looking ? "Checking..." : "Look again", "Look on the network again (read only)", C.LookForFix); again.IsEnabled = !f.Looking && !C.Busy;
            sp.Children.Add(Header("Fix \"" + Alerts.Short(p.Name) + "\"", p.Name != Alerts.Short(p.Name) ? "Windows calls it \"" + p.Name + "\"" : null, again));
            // what was checked
            var chk = new StackPanel(); chk.Children.Add(Ui.Label("What Hallow Printer checked"));
            chk.Children.Add(Row(Ic(p.Offline ? "triangle-exclamation" : "circle-check", 16, p.Offline ? Amber : Green), "Windows says: " + p.Plain, "Port: " + p.PortWords + (p.PortName != null ? " (\"" + p.PortName + "\")" : ""), null));
            var a = f.Advice;
            if (f.Looking) chk.Children.Add(Row(Ic("spinner", 16, Accent.Brush), "Looking for it on the network...", "Asking every printer nearby who it is (mDNS / Bonjour, read only).", null));
            else if (a != null && a.Device != null) chk.Children.Add(Row(Ic("circle-check", 16, Green), "Found on the network: " + (a.Device.Model ?? a.Device.Name), "At " + a.Device.Address + (a.Device.Host != null && a.Device.Host != a.Device.Address ? " (" + a.Device.Host + ")" : "") + (a.Current != null ? "  ·  Windows uses " + a.Current : ""), null));
            else if (a != null) chk.Children.Add(Row(Ic("circle-xmark", 16, Red), "Not found on the network", f.Network.Count == 0 ? "No printer answered at all." : Fmt.Count(f.Network.Count, "other device") + " answered, but not this one.", null));
            if (!f.Looking && f.Report != null)
            {
                if (f.Report.Ok)
                {
                    var said = f.Report.PlainReasons();
                    chk.Children.Add(Row(Ic(said.Count == 0 ? "circle-check" : "triangle-exclamation", 16, said.Count == 0 ? Green : Amber), "The printer says: " + (said.Count == 0 ? (f.Report.State == "processing" ? "printing" : f.Report.State == "stopped" ? "stopped" : "ready") : string.Join(", ", said).ToLowerInvariant()), "Asked directly over " + f.Report.Source + ".", null));
                }
                else chk.Children.Add(Row(Ic("circle-info", 16, Ui.Res("Muted")), "The printer didn't say how it is", f.Report.Error, null));
            }
            sp.Children.Add(Card(chk));
            // what to do
            if (!f.Looking && a != null)
            {
                var todo = new StackPanel(); todo.Children.Add(Ui.Label("What to do"));
                todo.Children.Add(T(a.Headline, 15, "Text", FontWeights.SemiBold));
                var d = WrapMuted(a.Detail); d.FontSize = 12.5; d.Margin = new Thickness(0, 4, 0, 4); todo.Children.Add(d);
                var acts = Actions(0); bool accent = false;
                if (a.CanRepoint)
                {
                    var b = Primary("Point Windows at " + a.Device.Ip, "A new Standard TCP/IP port; the old one stays (asks first, one admin prompt)", () => C.FixDo("repoint")); b.Margin = new Thickness(0, 0, 8, 4); b.IsEnabled = !C.Busy; acts.Children.Add(b); accent = true;
                }
                if (p.WorkOffline)
                {
                    var b = accent ? Quiet("Turn off \"Use printer offline\"", null, () => C.FixDo("online")) : Primary("Turn off \"Use printer offline\"", null, () => C.FixDo("online"));
                    b.Margin = new Thickness(0, 0, 8, 4); b.IsEnabled = !C.Busy; acts.Children.Add(b); accent = true;
                }
                var sb = accent ? Quiet("Restart the Print Spooler", "One admin prompt; waiting jobs stay", () => C.FixDo("spooler")) : Primary("Restart the Print Spooler", "One admin prompt; waiting jobs stay", () => C.FixDo("spooler"));
                sb.Margin = new Thickness(0, 0, 8, 4); sb.IsEnabled = !C.Busy; acts.Children.Add(sb);
                if (C.R.Jobs.Count > 0) { var cb = Quiet("Clear stuck jobs", "Restarts the spooler and deletes the waiting jobs (asks first)", () => C.FixDo("clear")); cb.IsEnabled = !C.Busy; acts.Children.Add(cb); }
                var page = a.Device != null ? C.WebPage(p.Name) ?? (a.Device.AdminUrl ?? "http://" + Net.HostForUrl(a.Device.Address) + "/") : null;
                if (page != null) acts.Children.Add(Quiet("Open the printer's own page", null, () => C.OpenUrl(page)));
                todo.Children.Add(acts);
                sp.Children.Add(Card(todo));
            }
            if (f.Done.Count > 0)
            {
                var dn = new StackPanel(); dn.Children.Add(Ui.Label("Done"));
                foreach (var s in f.Done)
                {
                    FrameworkElement icon = s.State == "done" ? Ic("circle-check", 16, Green) : s.State == "failed" ? Ic("circle-xmark", 16, Red) : Ic("spinner", 16, Accent.Brush);
                    dn.Children.Add(Row(icon, s.Text, s.Detail, null));
                }
                sp.Children.Add(Card(dn));
            }
            var tip = WrapMuted("Still offline? Switch the printer off and on again, wait until its Wi-Fi light is steady, then Look again. To stop it from moving at all, give it a fixed address in your router (\"DHCP reservation\"). Things only the printer can do - Wi-Fi setup, firmware, cartridge setup - are in its own page.");
            tip.Margin = new Thickness(4, 0, 0, 0); sp.Children.Add(tip);
            return Scroller(sp);
        }

        // ================================================================ Scan
        UIElement ScanPage()
        {
            var sc = C.Scan; var S = C.S; var dock = new DockPanel { Margin = new Thickness(24, 20, 24, 24) };
            var head = Header("Scan", "Straight from the scanner - over your network (eSCL) or USB (Windows' own scanning). No vendor app.");
            DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
            // the settings column
            var set = new StackPanel();
            set.Children.Add(Ui.Label("Scanner"));
            if (!sc.Loaded || sc.Loading) set.Children.Add(WrapMuted("Looking for scanners..."));
            else if (sc.Scanners.Count == 0) set.Children.Add(WrapMuted("No scanner found. Network scanners show up when they're on the same network; USB ones when they're plugged in and Windows knows them."));
            else
            {
                var pick = new ComboBox { Style = Ui.St("Combo"), Margin = new Thickness(0, 0, 0, 4) }; AName(pick, "Scanner");
                foreach (var s in sc.Scanners) pick.Items.Add(new ComboBoxItem { Content = s.Name });
                pick.SelectedIndex = Math.Max(0, Math.Min(sc.Selected, sc.Scanners.Count - 1));
                pick.SelectionChanged += (s, e) => C.Choose(pick.SelectedIndex);
                set.Children.Add(pick);
                var cur = sc.Current; set.Children.Add(Muted(cur.Kind + (cur.Caps != null && cur.Caps.Error != null ? "  ·  " + cur.Caps.Error : "")));
            }
            var caps = sc.Current != null ? sc.Current.Caps : null;
            var lab = Ui.Label("Settings"); lab.Margin = new Thickness(0, 16, 0, 8); set.Children.Add(lab);
            var dpis = caps != null && caps.Resolutions.Count > 0 ? caps.Resolutions.Where(x => x >= 75 && x <= 600).ToList() : new List<int> { 150, 300, 600 };
            if (dpis.Count == 0) dpis = new List<int> { 300 };
            set.Children.Add(Combo("Resolution", dpis.Select(x => new[] { x.ToString(), x + " dpi" + (x == 300 ? " (documents)" : x >= 600 ? " (photos)" : x <= 150 ? " (quick)" : "") }).ToArray(), S.ScanDpi.ToString(), v => { S.ScanDpi = int.Parse(v); S.Save(); }));
            set.Children.Add(Combo("Colour", new[] { new[] { "color", "Colour" }, new[] { "gray", "Greyscale" } }, S.ScanColor ? "color" : "gray", v => { S.ScanColor = v == "color"; S.Save(); }));
            if (caps != null && caps.Feeder && sc.Current != null && !sc.Current.Wia)   // 1.1: the document feeder
                set.Children.Add(Combo("From", new[] { new[] { "glass", "Glass" }, new[] { "feeder", "Document feeder" } }, S.ScanSource, v => { S.ScanSource = v; S.Save(); Rebuild(); }));
            set.Children.Add(Combo("Save as", new[] { new[] { "pdf", "PDF (all pages in one file)" }, new[] { "jpg", "JPG (one file per page)" }, new[] { "png", "PNG (one file per page)" } }, S.ScanFormat, v => { S.ScanFormat = v; S.Save(); Rebuild(); }));
            if (S.ScanFormat == "pdf")   // 1.6
            {
                set.Children.Add(Ui.Switch("Searchable PDF", S.ScanSearchable, on => { S.ScanSearchable = on; S.Save(); Rebuild(); }));
                if (S.ScanSearchable) { var ot = WrapMuted(!sc.OcrAsked ? "Reads the text on this PC with Windows' own OCR." : sc.OcrLanguage != null ? "Windows reads the text on this PC (" + sc.OcrLanguage + "), so you can search the PDF and copy from it." : PageReader.NoLanguage); ot.Margin = new Thickness(0, 0, 0, 6); set.Children.Add(ot); }
            }
            set.Children.Add(Ui.Switch("Straighten the page", S.ScanStraighten, on => { S.ScanStraighten = on; S.Save(); }));
            set.Children.Add(Ui.Switch("Crop to the page", S.ScanCrop, on => { S.ScanCrop = on; S.Save(); }));
            var fl = Ui.Label("Saved in"); fl.Margin = new Thickness(0, 14, 0, 4); set.Children.Add(fl);
            var fp = WrapMuted(C.SnapMode ? @"Pictures\Scans" : S.ScansDir); set.Children.Add(fp);
            var fr = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            fr.Children.Add(Quiet("Change folder...", null, PickScanFolder));
            fr.Children.Add(Quiet("Open folder", null, () => C.OpenFolder(S.ScansDir)));
            set.Children.Add(fr);
            var go = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var has = sc.Pages.Count > 0;
            var feederOn = C.FeederChosen;
            var scanB = new Button { Content = sc.Scanning ? "Scanning..." : feederOn ? (has ? "Scan more from the feeder" : "Scan the feeder") : has ? "Scan another page" : "Scan", Style = Ui.St(has ? "Btn" : "Accent"), Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 8, 6), IsEnabled = !C.Busy && sc.Current != null };
            scanB.Click += (s, e) => { var err = C.StartScan(); if (err != null && err != "busy") C.Say(err); };
            go.Children.Add(scanB);
            if (has)
            {
                var save = Primary(sc.Saving ? "Saving..." : sc.Pages.Count == 1 ? "Save" : "Save " + sc.Pages.Count + " pages", null, () => C.SaveScan()); save.Margin = new Thickness(0, 0, 8, 6); save.IsEnabled = !C.Busy; go.Children.Add(save);
                var over = Quiet("Start over", null, C.ClearPages); over.IsEnabled = !C.ScanBusy; go.Children.Add(over);
            }
            set.Children.Add(go);
            var left = Card(set); left.Width = 300; left.VerticalAlignment = VerticalAlignment.Top; left.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(left, Dock.Left); dock.Children.Add(left);
            // the preview
            var pv = new StackPanel();
            pv.Children.Add(Ui.Label(sc.Pages.Count == 0 ? "Preview" : Fmt.Count(sc.Pages.Count, "page") + " - not saved yet"));
            if (sc.Message != null && !(C.EditPage >= 0 && C.EditPage < sc.Pages.Count)) { var m = Wrap(sc.Message, "Text"); m.Margin = new Thickness(0, 0, 0, 10); pv.Children.Add(m); }
            if (sc.Undo != null && !C.ScanBusy && C.EditPage < 0) { var pb = Quiet("Put it back", sc.Undo.Instead != null ? "The scan this page had before" : "The page you removed", C.PutBack); pb.HorizontalAlignment = HorizontalAlignment.Left; pb.Margin = new Thickness(0, 0, 0, 10); pv.Children.Add(pb); }   // 1.6
            if (sc.Saved != null && sc.Saved.Count > 0) { var file = sc.Saved[0]; pv.Children.Add(Quiet("Show in folder", null, () => C.ShowFile(file))); }
            if (sc.Pages.Count == 0)
            {
                var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 40) };
                var ei = Ic(sc.Scanning ? "spinner" : "image", 36, Ui.Res("Muted")); ei.HorizontalAlignment = HorizontalAlignment.Center; empty.Children.Add(ei);
                var et = WrapMuted(sc.Scanning ? (feederOn ? "Scanning - the pages go through the feeder one by one..." : "Scanning - the scanner's light moves across the glass...") : feederOn ? "Put the pages in the document feeder (face up, top edge first) and press Scan the feeder - every page comes in one go. They become one PDF." : "Put the page face down on the glass, close the lid and press Scan. Several scans become one PDF."); et.TextAlignment = TextAlignment.Center; et.MaxWidth = 320; et.Margin = new Thickness(0, 12, 0, 0); empty.Children.Add(et);
                pv.Children.Add(empty);
            }
            else if (C.EditPage >= 0 && C.EditPage < sc.Pages.Count) pv.Children.Add(ScanEditor());   // 1.1: the crop editor
            else
            {
                var wp = new WrapPanel();
                for (int i = 0; i < sc.Pages.Count; i++) wp.Children.Add(ScanCard(i));   // 1.1: earlier / later, turn, crop
                pv.Children.Add(wp);
                if (sc.Pages.Count > 0) { var hint = WrapMuted("The pages save in this order. Click a page to crop or straighten it; that happens when you save - the scan itself stays as it came until then."); hint.FontSize = 11; pv.Children.Add(hint); }
            }
            var right = Card(pv); right.VerticalAlignment = VerticalAlignment.Top;
            dock.Children.Add(right);
            return Scroller(dock);
        }
        UIElement Combo(string label, string[][] items, string value, Action<string> set)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var l = T(label, 12.5, "Text", FontWeights.Normal); l.Width = 82; DockPanel.SetDock(l, Dock.Left); dp.Children.Add(l);
            var cb = new ComboBox { Style = Ui.St("Combo") }; AName(cb, label);
            foreach (var it in items) cb.Items.Add(new ComboBoxItem { Content = it[1], Tag = it[0] });
            var idx = Array.FindIndex(items, it => it[0] == value); cb.SelectedIndex = idx < 0 ? 0 : idx;
            cb.SelectionChanged += (s, e) => { var it = cb.SelectedItem as ComboBoxItem; if (it != null) set((string)it.Tag); };
            dp.Children.Add(cb);
            return dp;
        }
        void PickScanFolder()
        {
            if (C.SnapMode) return;
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Where scans are saved", ShowNewFolderButton = true, SelectedPath = C.S.ScansDir })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                C.S.ScanFolder = d.SelectedPath; C.S.Save(); Rebuild();
            }
        }

        // ================================================================ Settings
        UIElement FieldRow(string label, string value, Action<string> set, string hint)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = T(label, 12.5, "Text", FontWeights.Normal); l.VerticalAlignment = VerticalAlignment.Top; l.Margin = new Thickness(0, 8, 8, 0); g.Children.Add(l);
            var sp = new StackPanel();
            var tb = new TextBox { Text = value ?? "", Style = Ui.St("Field") }; AName(tb, label);
            tb.TextChanged += (s, e) => set(tb.Text);
            tb.LostFocus += (s, e) => { if (tb.Text != (value ?? "")) { value = tb.Text; C.S.Save(); } };
            sp.Children.Add(tb);
            if (hint != null) { var h = Muted(hint); h.FontSize = 11; h.Margin = new Thickness(2, 3, 0, 0); h.TextTrimming = TextTrimming.None; h.TextWrapping = TextWrapping.Wrap; sp.Children.Add(h); }
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            return g;
        }
        ComboBox SmallCombo(int[] values, int value, Func<int, string> text, Action<int> set)
        {
            var cb = new ComboBox { Style = Ui.St("Combo"), Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var v in values) cb.Items.Add(new ComboBoxItem { Content = text(v), Tag = v });
            cb.SelectedIndex = Math.Max(0, Array.IndexOf(values, value));
            cb.SelectionChanged += (s, e) => { var it = cb.SelectedItem as ComboBoxItem; if (it != null) set((int)it.Tag); };
            return cb;
        }
        UIElement SettingsPage()
        {
            var sp = PageStack(); var S = C.S;
            sp.Children.Add(Header("Settings", null));
            // alerts
            var al = new StackPanel(); al.Children.Add(Ui.Label("Alerts"));
            al.Children.Add(WrapMuted("One quiet notice in the tray for each new thing - never while a game runs (it waits until the game ends)."));
            al.Children.Add(Ui.Switch("Ink or toner is low or empty", S.AlertInk, on => { S.AlertInk = on; S.Save(); }));
            al.Children.Add(Ui.Switch("Out of paper, a paper jam or an open door", S.AlertPaper, on => { S.AlertPaper = on; S.Save(); }));
            al.Children.Add(Ui.Switch("A printer goes offline (off by default: a printer that's switched off is offline too)", S.AlertOffline, on => { S.AlertOffline = on; S.Save(); }));
            al.Children.Add(Ui.Switch("Buy soon: a cartridge will run out within " + S.BuyDays + " days at the pace you print (a reminder only - no shop, no link)", S.AlertBuy, on => { S.AlertBuy = on; S.Save(); C.Apply(C.R); }));   // 1.1
            al.Children.Add(SmallCombo(new[] { 10, 15, 20, 25 }, S.LowInkPercent, v => "Low at " + v + "% or less", v => { S.LowInkPercent = v; S.Save(); C.Apply(C.R); }));
            al.Children.Add(SmallCombo(new[] { 15, 30, 60, 180 }, S.CheckMinutes, v => "Look every " + (v < 60 ? v + " min" : v / 60 + " h"), C.SetCheckMinutes));
            al.Children.Add(SmallCombo(new[] { 7, 14, 21, 30 }, S.BuyDays, v => "Buy soon: " + v + " days ahead", v => { S.BuyDays = v; S.Save(); C.Apply(C.R); Rebuild(); }));   // 1.1
            sp.Children.Add(Card(al));
            // network
            var nw = new StackPanel(); nw.Children.Add(Ui.Label("Network"));
            nw.Children.Add(WrapMuted("Hallow Printer only talks to printers on your home network: it asks them over IPP (port 631) and, when that doesn't answer, SNMP (port 161). It never sends anything to the internet except its own update check."));
            var snmp = Ui.Switch("Ask SNMP when a printer doesn't answer IPP", S.UseSnmp, on => { S.UseSnmp = on; S.Save(); }); snmp.Margin = new Thickness(0, 8, 0, 4); nw.Children.Add(snmp);
            nw.Children.Add(Ui.Switch("Also look for printers with WS-Discovery (the way Windows finds \"WSD\" printers - for printers that don't announce themselves over Bonjour)", S.UseWsd, on => { S.UseWsd = on; S.Save(); }));   // 1.1
            nw.Children.Add(FieldRow("SNMP community", S.SnmpCommunity, v => S.SnmpCommunity = string.IsNullOrWhiteSpace(v) ? "public" : v.Trim(), "\"public\" unless you changed it in the printer's own page"));
            nw.Children.Add(FieldRow("Also ask these", S.ExtraAddresses, v => S.ExtraAddresses = v, "Addresses of printers that don't show up by themselves, e.g. 192.168.1.30 (home-network addresses only)"));
            sp.Children.Add(Card(nw));
            // window and look
            var tl = new StackPanel(); tl.Children.Add(Ui.Label("Window and look"));
            tl.Children.Add(StartupSwitch());   // 1.1: Start with Windows in the tray
            tl.Children.Add(Ui.Switch("Closing the window keeps Hallow Printer in the tray (Quit is in the tray menu)", S.CloseToTray, on => { S.CloseToTray = on; S.Save(); }));
            tl.Children.Add(Ui.Switch("Use the Hallow accent", S.UseHallowAccent, on => { S.UseHallowAccent = on; S.Save(); C.ApplyLook(true); }));
            var look = new ComboBox { Style = Ui.St("Combo"), Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var o in new[] { new[] { "follow", "Look: follow Hallow" }, new[] { "light", "Look: light" }, new[] { "dark", "Look: dark" } }) look.Items.Add(new ComboBoxItem { Content = o[1], Tag = o[0] });
            look.SelectedIndex = S.Look == "light" ? 1 : S.Look == "dark" ? 2 : 0;
            look.SelectionChanged += (s, e) => { var it = look.SelectedItem as ComboBoxItem; if (it != null) { S.Look = (string)it.Tag; S.Save(); C.ApplyLook(true); } };
            tl.Children.Add(look);
            sp.Children.Add(Card(tl));
            sp.Children.Add(HistorySettings());   // 1.1
            // about
            var ab = new StackPanel(); ab.Children.Add(Ui.Label("About"));
            ab.Children.Add(Wrap("Hallow Printer " + Program.Version + " - your printers, ink, print queue and scanning without the printer maker's app and without an account. It reads what Windows and your printers already say, and changes something only after you click and confirm. Vendor-only things - firmware, Wi-Fi setup, cartridge setup, subscriptions - stay in the printer's own page.", "Text"));
            var arow = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (C.HasUpdate) { var ib = Ui.Btn("Install the update", null, () => C.InstallUpdate(this)); ib.Margin = new Thickness(0, 0, 8, 0); arow.Children.Add(ib); }
            else { var cb = Ui.Ghost("Check for updates", null, () => C.CheckForUpdate(true)); cb.Margin = new Thickness(0, 0, 8, 0); arow.Children.Add(cb); }
            arow.Children.Add(Ui.Ghost("Crash reports", "The folder on this PC (nothing is ever sent)", () => C.OpenFolder(Crash.Dir)));
            ab.Children.Add(arow);
            if (!string.IsNullOrEmpty(C.UpdateText)) { var ut = WrapMuted(C.UpdateText); ut.Margin = new Thickness(0, 6, 0, 0); ab.Children.Add(ut); }
            var icons = WrapMuted("Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0)."); icons.Margin = new Thickness(0, 8, 0, 0); ab.Children.Add(icons);
            sp.Children.Add(Card(ab));
            return Scroller(sp);
        }
    }
}
