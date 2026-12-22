// Hallow Printer - the useful parts of a printer maker's app, without the maker's app and without an account: every printer Windows
// knows with its state in plain words, ink / toner and paper straight from the printer (IPP, or SNMP), duplicate queues cleaned up,
// "Printer offline" fixed (find it on the network again, point Windows at its address, restart the Print Spooler), the print queue,
// and scanning to PDF / JPG / PNG over the network (eSCL) or USB (Windows' WIA). Everything stays on your home network.
// Part of the Hallow family: a tray icon, the family pipe "HallowFamily.Printer.<user>" (counts and states only), status.json,
// theme.json light / dark + accent, crash reports that stay on this PC (paths scrubbed), its own updates from GitHub that ask first.
//   HallowPrinter.exe                    the window (and the tray icon; a second start brings the first one up)
//   HallowPrinter.exe --tray             just the tray icon at start (a look at the printers every 30 minutes, quiet notices)
//   HallowPrinter.exe --cmd <line>       a family-pipe command (ping / status / open / check / menu / invoke / quit)
//   HallowPrinter.exe --snap <folder>    PNGs of every screen, dark and light, from made-up printers (nothing is asked, nothing sent)
//   HallowPrinter.exe --admin <plan> <result>   the elevated helper (Admin.cs) - started by Hallow Printer itself after you confirm
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("Hallow Printer")]
[assembly: AssemblyProduct("Hallow Printer")]
[assembly: AssemblyCompany("Hallow")]
[assembly: AssemblyDescription("Your printers, ink, print queue and scanning - no vendor app, no account")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace HallowPrinter
{
    public static class Program
    {
        public const string Version = "1.5";
        static readonly string[] Known = { "--cmd", "--snap", "--tray", "--admin" };
        [STAThread]
        public static int Main(string[] args)
        {
            int ci = Array.IndexOf(args, "--cmd");
            if (ci >= 0) return Family.RunCmd(ci + 1 < args.Length ? string.Join(" ", args.Skip(ci + 1)) : "");
            int ai = Array.IndexOf(args, "--admin");
            if (ai >= 0) return ai + 2 < args.Length ? Admin.Main(args[ai + 1], args[ai + 2]) : 2;   // never starts the window
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { Crash.Write(e.ExceptionObject as Exception, "app"); Environment.Exit(1); };
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Crash.Write(e.Exception, "background task"); e.SetObserved(); };
            int si = Array.IndexOf(args, "--snap");
            if (si >= 0)
            {
                if (si + 1 >= args.Length || args[si + 1].StartsWith("--")) return 2;   // a bare --snap never starts the real app
                Snap.On = true; PrinterSettings.Frozen = true;
                var sa = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Snaps.All(sa, args[si + 1]); return 0;
            }
            if (args.Any(a => a.StartsWith("--") && !Known.Contains(a))) return 2;   // an unknown flag never starts the real app either
            bool tray = args.Contains("--tray");
            var startS = PrinterSettings.Load();
            Accent.Hex = Accent.Pick(startS.UseHallowAccent);
            Look.IsLight = Look.Resolve(startS.Look, Accent.FilePath);
            var leaf = Paths.TestMode ? ".Test" + (Paths.TestDir.ToLowerInvariant().GetHashCode() & 0x7FFFFFFF) : "";
            bool created;
            var mutex = new Mutex(true, @"Local\HallowPrinter" + leaf, out created);
            if (!created)
            {
                if (tray) return 0;
                var page = args.FirstOrDefault(a => !a.StartsWith("--"));
                for (int i = 0; i < 12; i++) { var r = Family.Send("Printer", "open" + (page != null ? " " + page : ""), 5000); if (r != null) return r.StartsWith("ok") ? 0 : 1; Thread.Sleep(250); }
                return 2;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; LoadTheme(app);
            app.DispatcherUnhandledException += (s, e) => { Crash.Write(e.Exception, "window"); e.Handled = true; Environment.Exit(1); };
            // test mode: the same real parts, which then list no printers, change nothing and only talk to 127.0.0.1
            // 1.1: Start with Windows (the user's Run key - a file in the test folder in test mode), WS-Discovery, printing
            IRunKey runKey = Paths.TestMode ? (IRunKey)new FileRunKey(Path.Combine(Paths.TestDir, "run-key.json")) : new RealRunKey();
            var c = new Controller(new World { Sys = new RealPrinterSystem(), Net = new RealNet(), Udp = new RealUdp(), Mdns = new RealMdns(), Wia = new RealWia(), Elevator = new RealElevator(), Games = new RealGames(),
                RunKey = runKey, Wsd = new RealWsd(), Printer = new RealPrintOut() }, startS, false);
            c.Start(!tray);
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }
        public static void LoadTheme(Application app)
        {
            string xaml; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowPrinter.Theme.xaml")) using (var r = new StreamReader(s)) xaml = r.ReadToEnd();
            xaml = xaml.Replace(";assembly=HallowPrinter\"", ";assembly=" + Assembly.GetExecutingAssembly().GetName().Name + "\"");   // the tests' exe has its own name
            using (var m = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Accent.Themed(xaml))))
            {
                var d = (ResourceDictionary)XamlReader.Load(m);
                var fill = (Color)ColorConverter.ConvertFromString(Accent.FillHex); var line = (Color)ColorConverter.ConvertFromString(Accent.TextHex);
                d["SelBg"] = Frozen(Color.FromArgb((byte)(Look.IsLight ? 0x38 : 0x40), fill.R, fill.G, fill.B));
                d["SelLine"] = Frozen(Color.FromArgb(0xB0, line.R, line.G, line.B));
                d["HoverBg"] = Frozen(Look.IsLight ? Color.FromArgb(0x0E, 0, 0, 0) : Color.FromArgb(0x10, 255, 255, 255));
                app.Resources.MergedDictionaries.Clear(); app.Resources.MergedDictionaries.Add(d);
            }
        }
        static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static ImageSource icon;
        public static ImageSource AppIcon()
        {
            if (icon != null) return icon;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowPrinter.hallow.ico"))
            {
                if (s == null) return null;
                var d = new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                icon = d.Frames.OrderByDescending(f => f.PixelWidth).First(); icon.Freeze(); return icon;
            }
        }
    }

    public static class Native
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    }

    // everything outside the app, swappable: the real ones, the made-up ones for --snap (Demo.cs), the tests' stand-ins
    public class World
    {
        public IPrinterSystem Sys; public INet Net; public IUdp Udp; public IMdns Mdns; public IWia Wia; public IElevator Elevator; public IGameCheck Games;
        public IRunKey RunKey; public IWsd Wsd; public IPrintOut Printer;   // 1.1
    }

    // what one look found (made on a worker thread, then shown)
    public partial class Reading
    {
        public List<PrinterInfo> Printers = new List<PrinterInfo>();
        public List<JobInfo> Jobs = new List<JobInfo>();
        public List<Found> Network = new List<Found>();
        public Dictionary<string, Found> Devices = new Dictionary<string, Found>();           // Windows printer -> its device on the network
        public Dictionary<string, DeviceReport> Reports = new Dictionary<string, DeviceReport>();   // Windows printer -> what it says about itself
        public List<DupGroup> Dups = new List<DupGroup>();
        public List<PrinterInfo> LoneCopies = new List<PrinterInfo>();
        public List<Found> NotInWindows = new List<Found>();                                   // printers on the network Windows doesn't have
        public string Problem;
        public bool Looked;
        public PrinterInfo Printer(string name) { return Printers.FirstOrDefault(p => p.Name == name); }
        public List<PrinterInfo> Real { get { return Printers.Where(p => !p.Virtual).ToList(); } }
    }

    // the Fix offline page: what was found and what was done
    public class FixState
    {
        public string Printer; public bool Looking = true;
        public FixAdvice Advice; public DeviceReport Report; public List<Found> Network = new List<Found>();
        public readonly List<Step> Done = new List<Step>();
    }
    public class Step { public string State, Text, Detail; }   // State: done / failed / running / waiting

    // the Scan page
    public class ScanState
    {
        public List<Scanner> Scanners = new List<Scanner>(); public int Selected; public bool Loaded, Loading;
        public readonly List<ScanPage> Pages = new List<ScanPage>();
        public bool Scanning; public string Message; public List<string> Saved;
        public Scanner Current { get { return Selected >= 0 && Selected < Scanners.Count ? Scanners[Selected] : null; } }
    }

    public partial class Controller
    {
        public static Controller Current;
        public readonly PrinterSettings S; public readonly World W; public readonly bool SnapMode;
        public Func<DateTime> Now = () => DateTime.Now;
        public Reading R = new Reading();
        public List<Alert> AlertsNow = new List<Alert>();
        public bool Checking; public DateTime? LastCheck;
        public string BusyWhat; public bool Busy { get { return BusyWhat != null; } }
        public FixState Fix; public ScanState Scan = new ScanState();
        public bool GameNow; public Tray TrayIcon; public MainWindow Win; public string LastNoticePage;
        public event Action Changed;
        public string Message;
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        DispatcherTimer statusSoon, checkTimer; string lastStatus; bool exiting;
        public int BrowseMs = 2500, IppTimeout = 5000, SnmpTimeout = 1500;

        public Controller(World w, PrinterSettings s, bool snap)
        {
            Current = this; S = PrinterSettings.Fix(s); W = w; SnapMode = snap;
            // 1.1: the ink and print history (kept on this PC; --snap starts with none and never writes)
            InkHist = snap ? new InkHistoryFile() : InkHistory.Load(); PrintHist = snap ? new PrintHistoryFile() : PrintHistory.Load();
            PageHist = snap ? new PageHistoryFile() : PageHistory.Load();   // 1.5: page counters
            Print.O.Paper = S.PrintPaper; Print.O.BackReversed = S.BackReversed;
        }
        public void Start(bool showWindow)
        {
            Family.Serve("Printer", Command);
            Win = new MainWindow(this);
            if (showWindow) Win.Show();
            TrayIcon = new Tray(this);
            var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; look.Tick += (s, e) => ApplyLook(false); look.Start();
            var game = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) }; game.Tick += (s, e) => PollGame(); game.Start();
            checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(S.CheckMinutes) }; checkTimer.Tick += (s, e) => Refresh(false); checkTimer.Start();
            ShowCrashNotice();
            StartJobWatch();   // 1.1: print history
            Refresh(false);
            DateTime lastCheck;
            if (!Paths.TestMode && (!DateTime.TryParse(S.LastUpdateCheck, out lastCheck) || (DateTime.Now - lastCheck).TotalHours > 20)) CheckForUpdate(false);
            WriteStatus(true);
        }
        public void Fire() { var h = Changed; if (h != null) h(); WriteStatus(false); }
        public void Say(string msg) { Message = msg; Fire(); }
        void OnUi(Action a) { if (SnapMode || ui.CheckAccess()) a(); else ui.BeginInvoke(a); }
        void Background(Action a, string name) { if (SnapMode) { a(); return; } new Thread(() => { try { a(); } catch (Exception e) { Crash.Write(e, name); } }) { IsBackground = true, Name = name }.Start(); }
        void PollGame()
        {
            if (SnapMode) return;
            new Thread(() =>
            {
                bool g = false; try { g = W.Games.Running(); } catch { }
                ui.BeginInvoke(new Action(() => { if (g != GameNow) { GameNow = g; if (!g) Announce(); Fire(); } }));
            }) { IsBackground = true }.Start();
        }

        // ================================================================ looking (read only)
        public void Refresh(bool manual)
        {
            if (Checking || Busy) return;
            Checking = true; Fire();
            Background(() => { var r = Read(); OnUi(() => Apply(r)); }, "check");
        }
        public Reading Read()
        {
            var r = new Reading { Looked = true };
            try { r.Printers = W.Sys.Printers(); r.Jobs = W.Sys.Jobs(); }
            catch (Exception e) { r.Problem = "Windows didn't list its printers: " + Crash.NoPaths(e.Message); }
            foreach (var p in r.Printers) p.Jobs = r.Jobs.Count(j => j.Printer == p.Name);
            // 1.1: WS-Discovery at the same time as mDNS (a second way to find printers)
            List<Found> wsd = null; Thread wt = null;
            if (S.UseWsd && W.Wsd != null) { wt = new Thread(() => { try { wsd = Wsd.Browse(W.Wsd, W.Net, BrowseMs); } catch { } }) { IsBackground = true }; wt.Start(); }
            r.Network = Discovery.Browse(W.Mdns, BrowseMs);
            foreach (var f in r.Network) f.Via.Add("mDNS");
            if (wt != null) { wt.Join(BrowseMs + 15000); if (wsd != null) Wsd.Merge(r.Network, wsd); }
            foreach (var a in S.Extra())   // printers asked by address (Settings) when they don't announce themselves
                if (!r.Network.Any(f => f.Ip == a || string.Equals(f.Host, a, StringComparison.OrdinalIgnoreCase))) { var f = new Found { Host = a, Ip = a, Instance = a }; f.Ports["_ipp._tcp"] = 631; f.Via.Add("address"); r.Network.Add(f); }
            var asked = new Dictionary<string, DeviceReport>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in r.Printers.Where(x => !x.Virtual))
            {
                var d = OfflineFix.Match(p, r.Network);
                if (d != null) r.Devices[p.Name] = d;
                var addr = d != null ? d.Address : p.Port == PortKind.Tcp || p.Port == PortKind.Ipp ? p.PortHost : null;
                if (addr == null || !Net.HomeHost(addr) && !Paths.TestMode) continue;
                DeviceReport rep;
                if (!asked.TryGetValue(addr, out rep))
                {
                    rep = AskDevice(d, addr);
                    ReadHpUsage(p, addr, rep);   // 1.5: an HP printer without a page counter over IPP / SNMP
                    asked[addr] = rep;
                }
                r.Reports[p.Name] = rep;
                ReadClean(r, p, addr, rep);   // 1.2: the address, and what an HP printer offers for cleaning
            }
            var linked = new HashSet<Found>(r.Devices.Values);
            r.NotInWindows = r.Network.Where(f => f.Prints && !linked.Contains(f)).ToList();
            r.Dups = Duplicates.Find(r.Printers);
            r.LoneCopies = Duplicates.LoneCopies(r.Printers, r.Dups);
            return r;
        }
        // IPP first (the printer's own words), SNMP when IPP doesn't answer
        public DeviceReport AskDevice(Found d, string addr)
        {
            var uri = d != null ? d.IppUri : Ipp.PrinterUri(addr, 631, "ipp/print", false);
            var rep = Ipp.Ask(W.Net, uri, IppTimeout);
            if (!rep.Ok && S.UseSnmp)
            {
                var sn = Snmp.Report(W.Udp, d != null && d.Ip != null ? d.Ip : addr, S.SnmpCommunity, SnmpTimeout);
                if (sn.Ok) rep = sn;
            }
            rep.When = Now();
            if (rep.MoreInfo == null && d != null) rep.MoreInfo = d.AdminUrl;
            return rep;
        }
        public void Apply(Reading r)
        {
            R = r; Checking = false; LastCheck = Now();
            RecordInk(r);   // 1.1: ink history
            RecordPages(r);   // 1.5: page counters
            ClearReplaced();   // 1.4: a new cartridge clears "printed faint"
            AlertsNow = Alerts.From(S, r.Printers, r.Reports, r.Dups);
            AlertsNow.AddRange(BuyAlerts(r));   // 1.1: "Buy soon"
            ObserveJobs(r.Jobs);   // 1.1: print history
            if (Print.Doc != null && (Print.Printer == null || R.Printer(Print.Printer) == null)) Print.Printer = PrintTargets().FirstOrDefault();
            if (Scan.Loaded) MergeScanners();
            Announce();
            Fire();
        }
        // tray: one quiet notice for what's new (never during a game - it comes after)
        public string Announce()
        {
            if (SnapMode) return null;
            var t = Alerts.Notice(S, AlertsNow, GameNow);
            if (t != null && TrayIcon != null) { LastNoticePage = t.Contains("paper") || t.Contains("ink") || t.Contains("empty") || t.Contains("low") || t.Contains("buy a new") ? "ink" : "printers"; TrayIcon.Notify(t); }
            if (TrayIcon != null) TrayIcon.SetTip(AlertsNow.Count(a => a.Kind != "dup") == 0 ? "Hallow Printer - all good" : "Hallow Printer - " + Fmt.Count(AlertsNow.Count(a => a.Kind != "dup"), "thing") + " to look at");
            return t;
        }
        public string WebPage(string printer)
        {
            Found d; DeviceReport rep; R.Devices.TryGetValue(printer, out d); R.Reports.TryGetValue(printer, out rep);
            var u = rep != null && rep.MoreInfo != null ? rep.MoreInfo : d != null && d.AdminUrl != null ? d.AdminUrl : null;
            if (u == null) { var p = R.Printer(printer); var host = d != null ? d.Address : p != null ? p.PortHost : null; if (host != null) u = "http://" + Net.HostForUrl(host) + "/"; }
            Uri x; return u != null && Uri.TryCreate(u, UriKind.Absolute, out x) && (x.Scheme == "http" || x.Scheme == "https") && Net.HomeHost(x.Host) ? u : null;
        }

        // ================================================================ changes (each: a dialog first, then as you, then one admin prompt for the rest)
        // runs the steps; the ones Windows only allows an administrator go together through one admin prompt. Returns what happened.
        public List<AdminOutcome> RunSteps(List<AdminStep> steps, out string error)
        {
            error = null; var outcomes = new List<AdminOutcome>(); var needAdmin = new List<AdminStep>();
            foreach (var s in steps)
            {
                // the spooler always needs admin; the rest is tried as you first - and once one step needs admin, the ones after it go
                // with it, so they still happen in order (a rename after a removal)
                if (s.Kind == "spooler" || needAdmin.Count > 0) { needAdmin.Add(s); continue; }
                var o = Admin.Apply(W.Sys, new List<AdminStep> { s })[0];
                if (o.Error == Printers.AdminNeeded || o.Error == "Windows still said it needs an administrator.") needAdmin.Add(s); else outcomes.Add(o);
            }
            if (needAdmin.Count > 0)
            {
                string err; var res = W.Elevator.Run(needAdmin, out err);
                if (res == null) { error = err; foreach (var s in needAdmin) outcomes.Add(new AdminOutcome { Step = s, Error = err ?? "Not done." }); }
                else outcomes.AddRange(res);
            }
            return steps.Select(s => outcomes.First(o => o.Step == s)).ToList();
        }
        void RunChange(string busy, List<AdminStep> steps, Action<List<AdminOutcome>> after)
        {
            BusyWhat = busy; Fire();
            Background(() =>
            {
                string err; var res = RunSteps(steps, out err);
                OnUi(() => { BusyWhat = null; after(res); Refresh(true); });
            }, "change");
        }
        static string Summary(List<AdminOutcome> res)
        {
            var bad = res.Where(o => !o.Ok).ToList();
            if (bad.Count == 0) return null;
            return string.Join(" ", bad.Select(o => o.Step.Words + ": " + o.Error));
        }

        public string SetDefault(string name)
        {
            if (Busy) return "busy";
            var e = W.Sys.SetDefault(name);
            if (e == Printers.AdminNeeded) e = "Windows didn't let Hallow Printer change the default printer.";
            if (e == null) { var p = R.Printer(name); foreach (var x in R.Printers) x.IsDefault = x == p; Say("\"" + Alerts.Short(name) + "\" is now the default printer."); }
            else Say(e);
            return e;
        }
        // Clean up: removes the extra queues of a duplicate group (only after the dialog), keeps the working one
        public string CleanUp(string keepName)
        {
            if (Busy) return "busy";
            var g = R.Dups.FirstOrDefault(x => x.Keep.Name == keepName); if (g == null) return "no such duplicate";
            var steps = g.Extra.Select(p => new AdminStep { Kind = "remove", Printer = p.Name }).ToList();
            // the copy that stays gets its plain name back once the original's name is free (apps that remembered the old name pick the default instead)
            var baseName = Duplicates.BaseName(g.Keep.Name);
            bool rename = Duplicates.IsCopyName(g.Keep.Name) && g.Extra.Any(p => p.Name == baseName) && Printers.ValidNewName(baseName);
            if (rename) steps.Add(new AdminStep { Kind = "rename", Printer = g.Keep.Name, NewName = baseName });
            var text = "Keep: \"" + g.Keep.Name + "\" (" + g.Keep.Plain + ", " + g.Keep.PortWords + ").\n\nRemove from Windows:\n" + string.Join("\n", g.Extra.Select(p => "  •  \"" + p.Name + "\" (" + p.Plain + ")"))
                + (rename ? "\n\nThen \"" + g.Keep.Name + "\" is renamed to \"" + baseName + "\"." : "")
                + "\n\nOnly the extra print queues go: the driver, the port and the printer itself aren't touched, and nothing is deleted from your PC. "
                + (g.Extra.Any(p => p.Jobs > 0) ? "Their waiting print jobs are cancelled with them. " : "")
                + "Windows may ask for admin once. To get one back: Windows Settings > Bluetooth & devices > Printers & scanners > Add device.";
            if (!Ask.Confirm(Win, "Remove " + (g.Extra.Count == 1 ? "the duplicate" : g.Extra.Count + " duplicates") + "?", text, g.Extra.Count == 1 ? "Remove the duplicate" : "Remove " + g.Extra.Count + " duplicates", "Keep both", AskTone.Danger)) return "declined";
            RunChange("cleaning up", steps, res => { var s = Summary(res); Say(s ?? "Done - \"" + (rename ? baseName : g.Keep.Name) + "\" is the only one left."); });
            return null;
        }
        public string TidyName(string name)
        {
            if (Busy) return "busy";
            var nn = Duplicates.BaseName(name); if (!Printers.ValidNewName(nn) || R.Printer(nn) != null) return "name taken";
            if (!Ask.Confirm(Win, "Rename the printer?", "\"" + name + "\" becomes \"" + nn + "\".\n\nWindows added \"(Copy 1)\" when the printer was set up a second time; the first one is gone, so the copy can have the plain name. Apps that remembered the old name pick the default printer instead. Windows may ask for admin once.", "Rename it", "Not now", AskTone.Careful)) return "declined";
            RunChange("renaming", new List<AdminStep> { new AdminStep { Kind = "rename", Printer = name, NewName = nn } }, res => Say(Summary(res) ?? "Renamed to \"" + nn + "\"."));
            return null;
        }
        public string TestPage(string name)
        {
            if (Busy) return "busy";
            if (!Ask.Confirm(Win, "Print a test page?", "Windows' own test page goes to \"" + name + "\" (one sheet, mostly text, a little colour).", "Print it", "Not now", AskTone.Plain)) return "declined";
            var e = W.Sys.TestPage(name);
            Say(e == null ? "The test page is on its way to \"" + Alerts.Short(name) + "\" - it shows up in the queue." : e == Printers.AdminNeeded ? "Windows didn't let Hallow Printer print a test page here." : e);
            if (e == null) Refresh(true);
            return e;
        }
        // ---- the print queue
        public string CancelJob(JobInfo j)
        {
            if (Busy) return "busy";
            if (!Ask.Confirm(Win, "Cancel this print job?", "\"" + (j.Document ?? "Untitled") + "\" on \"" + j.Printer + "\" is removed from the queue. You can print it again from its app.", "Cancel the job", "Keep it", AskTone.Danger)) return "declined";
            JobWatch.Seen seen; if (Watch.Jobs.TryGetValue(JobWatch.Key(j), out seen)) seen.CancelledHere = true;   // 1.1: the history says "Cancelled"
            var e = W.Sys.CancelJob(j.Printer, j.Id);
            if (e == Printers.AdminNeeded) e = "Windows only lets an administrator cancel this job (it belongs to another account or to Windows). Cancel all can do it with an admin prompt.";
            Say(e ?? "Cancelled."); Refresh(true); return e;
        }
        public string JobPause(JobInfo j, bool pause)
        {
            if (Busy) return "busy";
            var e = pause ? W.Sys.PauseJob(j.Printer, j.Id) : W.Sys.ResumeJob(j.Printer, j.Id);
            if (e == Printers.AdminNeeded) e = "Windows only lets an administrator " + (pause ? "pause" : "resume") + " this job.";
            if (e != null) Say(e); Refresh(true); return e;
        }
        public string CancelAll(string printer)
        {
            if (Busy) return "busy";
            var n = R.Jobs.Count(j => j.Printer == printer);
            if (!Ask.Confirm(Win, "Cancel every job on this printer?", Fmt.Count(n, "print job") + " on \"" + printer + "\" " + (n == 1 ? "is" : "are") + " removed from the queue. You can print them again from their apps. Windows may ask for admin once if some belong to Windows itself.", "Cancel all", "Keep them", AskTone.Danger)) return "declined";
            RunChange("cancelling", new List<AdminStep> { new AdminStep { Kind = "cancelall", Printer = printer } }, res => Say(Summary(res) ?? "The queue of \"" + Alerts.Short(printer) + "\" is empty."));
            return null;
        }
        public string PausePrinter(string printer, bool pause)
        {
            if (Busy) return "busy";
            RunChange(pause ? "pausing" : "resuming", new List<AdminStep> { new AdminStep { Kind = pause ? "pause" : "resume", Printer = printer } }, res => Say(Summary(res) ?? "\"" + Alerts.Short(printer) + "\" is " + (pause ? "paused - jobs wait until you resume it." : "printing again.")));
            return null;
        }

        // ---- Fix offline
        public void StartFix(string printer)
        {
            Fix = new FixState { Printer = printer };
            if (Win != null) Win.Go("fix");
            LookForFix();
        }
        public void LookForFix()
        {
            var f = Fix; if (f == null) return;
            f.Looking = true; Fire();
            Background(() =>
            {
                var net = Discovery.Browse(W.Mdns, BrowseMs + 1000);
                PrinterInfo p = null; try { p = W.Sys.Printers().FirstOrDefault(x => x.Name == f.Printer); } catch { }
                if (p == null) p = R.Printer(f.Printer);
                FixAdvice adv = p == null ? null : OfflineFix.Advise(p, net);
                DeviceReport rep = adv != null && adv.Device != null ? AskDevice(adv.Device, adv.Device.Address) : null;
                OnUi(() =>
                {
                    f.Network = net; f.Advice = adv; f.Report = rep; f.Looking = false;
                    if (p != null) { var old = R.Printer(p.Name); if (old != null) R.Printers[R.Printers.IndexOf(old)] = p; }
                    Fire();
                });
            }, "fix look");
        }
        public List<AdminStep> FixSteps(string what)
        {
            var f = Fix; var p = f == null ? null : R.Printer(f.Printer); var a = f == null ? null : f.Advice;
            var l = new List<AdminStep>();
            if (p == null) return l;
            if (what == "repoint" && a != null && a.CanRepoint) { l.Add(new AdminStep { Kind = "port", Printer = p.Name, Host = a.Device.Ip, Port = a.Protocol == 2 ? 515 : a.RawPort, Protocol = a.Protocol }); if (p.WorkOffline) l.Add(new AdminStep { Kind = "online", Printer = p.Name }); }
            if (what == "online") l.Add(new AdminStep { Kind = "online", Printer = p.Name });
            if (what == "spooler") l.Add(new AdminStep { Kind = "spooler" });
            if (what == "clear") l.Add(new AdminStep { Kind = "spooler", ClearStuck = true });
            return l;
        }
        public string FixDo(string what)
        {
            if (Busy || Fix == null) return "busy";
            var steps = FixSteps(what); if (steps.Count == 0) return "nothing to do";
            var p = R.Printer(Fix.Printer); string title, text, go; var tone = AskTone.Careful;
            if (what == "repoint")
            {
                title = "Point Windows at " + steps[0].Host + "?";
                text = "\"" + p.Name + "\" gets a new Standard TCP/IP port at " + steps[0].Host + " (" + (steps[0].Protocol == 2 ? "LPR" : "RAW, port " + steps[0].Port) + "), so Windows sends print jobs straight to that address.\n\nNow it uses: " + p.PortWords + " (port \"" + p.PortName + "\"). That port stays, so you can switch back in the printer's properties (Ports tab).\n\n"
                    + "Tip: to keep this address for good, reserve it for the printer in your router (\"DHCP reservation\"). Windows asks for admin once.";
                go = "Point it there";
            }
            else if (what == "online") { title = "Turn off \"Use printer offline\"?"; text = "Windows was told to hold print jobs for \"" + p.Name + "\". Turning it off sends them again. Windows may ask for admin once."; go = "Turn it off"; tone = AskTone.Plain; }
            else if (what == "spooler") { title = "Restart the Print Spooler?"; text = "The Print Spooler is the part of Windows that hands jobs to every printer. Restarting it takes a few seconds and wakes up queues that hang. Jobs waiting in the queue stay. Windows asks for admin once."; go = "Restart it"; }
            else
            {
                title = "Clear the stuck print jobs?"; tone = AskTone.Danger;
                var n = R.Jobs.Count;
                text = "The Print Spooler stops, the waiting print jobs of ALL printers (" + Fmt.Count(n, "job") + " now) are deleted for good from Windows' spool folder, and the spooler starts again. You'd print them again from their apps. Use this when Cancel doesn't make a job go away.\n\nWindows asks for admin once.";
                go = "Clear them";
            }
            if (!Ask.Confirm(Win, title, text, go, "Not now", tone)) return "declined";
            foreach (var s in steps) Fix.Done.Add(new Step { State = "running", Text = s.Words });
            var fix = Fix;
            RunChange("fixing", steps, res =>
            {
                foreach (var o in res)
                {
                    var st = fix.Done.LastOrDefault(x => x.Text == o.Step.Words && x.State == "running");
                    if (st != null) { st.State = o.Ok ? "done" : "failed"; st.Detail = o.Ok ? null : o.Error; }
                }
                Say(null); if (fix == Fix) LookForFix();
            });
            return null;
        }

        // ---- scanning
        public void LoadScanners()
        {
            if (Scan.Loading) return;
            Scan.Loading = true; Fire();
            Background(() =>
            {
                var wia = new List<Scanner>(); try { wia = W.Wia.List(); } catch { }
                OnUi(() => { Scan.Loading = false; Scan.Loaded = true; wiaFound = wia; MergeScanners(); Fire(); });
            }, "scanners");
        }
        List<Scanner> wiaFound = new List<Scanner>();
        void MergeScanners()
        {
            var cur = Scan.Current; var l = new List<Scanner>();
            var linked = new HashSet<Found>(R.Devices.Values);   // the scanners of printers in Windows first
            foreach (var f in R.Network.Where(x => x.Scans && x.EsclBase != null).OrderByDescending(x => linked.Contains(x)))
            {
                var old = Scan.Scanners.FirstOrDefault(s => s.EsclBase == f.EsclBase);
                l.Add(old ?? new Scanner { Name = f.Model ?? f.Name, EsclBase = f.EsclBase });
            }
            l.AddRange(wiaFound);
            Scan.Scanners = l;
            Scan.Selected = cur == null ? 0 : Math.Max(0, l.FindIndex(s => s.EsclBase == cur.EsclBase && s.WiaId == cur.WiaId));
            var c = Scan.Current;
            if (c != null && c.EsclBase != null && c.Caps == null) LoadCaps(c);
        }
        public void Choose(int i) { Scan.Selected = i; var c = Scan.Current; if (c != null && c.EsclBase != null && c.Caps == null) LoadCaps(c); Fire(); }
        void LoadCaps(Scanner sc)
        {
            Background(() => { var caps = Escl.Caps(W.Net, sc.EsclBase); OnUi(() => { sc.Caps = caps; if (caps.MakeAndModel != null) sc.Name = caps.MakeAndModel; Fire(); }); }, "scanner caps");
        }
        public string StartScan()
        {
            var sc = Scan.Current; if (sc == null) return "No scanner found.";
            if (Busy) return "busy";
            Scan.Scanning = true; Scan.Message = null; Scan.Saved = null; BusyWhat = "scanning"; Fire();
            int dpi = S.ScanDpi; bool color = S.ScanColor, straighten = S.ScanStraighten, crop = S.ScanCrop, feeder = FeederChosen;   // 1.1: the feeder
            if (sc.Caps != null && sc.Caps.Resolutions.Count > 0 && !sc.Caps.Resolutions.Contains(dpi)) dpi = sc.Caps.Resolutions.OrderBy(x => Math.Abs(x - dpi)).First();
            Background(() =>
            {
                string err = null; var got = new List<byte[]>();
                if (sc.Wia) { var j = W.Wia.Scan(sc.WiaId, dpi, color, out err); if (j != null) got.Add(j); }
                else
                {
                    var req = new ScanRequest { Dpi = dpi, Color = color };
                    if (sc.Caps != null) { req.Width = sc.Caps.MaxWidth; req.Height = sc.Caps.MaxHeight; if (!sc.Caps.Color) req.Color = false; }
                    if (feeder)
                    {
                        req.Source = "Feeder";
                        if (sc.Caps.FeederWidth > 0) req.Width = sc.Caps.FeederWidth; if (sc.Caps.FeederHeight > 0) req.Height = sc.Caps.FeederHeight;
                    }
                    var adf = feeder ? Escl.FeederState(W.Net, sc.EsclBase) : null;
                    if (adf != null && adf.IndexOf("Empty", StringComparison.OrdinalIgnoreCase) >= 0) err = Escl.FeederEmpty;   // asked first: nothing starts
                    else got = Escl.Scan(W.Net, sc.EsclBase, req, null, out err);
                }
                var pages = new List<ScanPage>();
                foreach (var g in got) { string note; var tidy = Imaging.Tidy(g, dpi, straighten, crop, out note); pages.Add(new ScanPage { Jpeg = tidy, Dpi = dpi, Note = note }); }
                OnUi(() =>
                {
                    foreach (var p in pages) { try { p.Thumb = ScanEdit.TurnedThumb(p, 420); } catch { } Scan.Pages.Add(p); }
                    Scan.Scanning = false; BusyWhat = null;
                    if (feeder && pages.Count > 0) Scan.Message = (pages.Count == 1 ? "1 page" : pages.Count + " pages") + " came from the feeder" + (err != null ? " - then: " + err : ".") + " Put them in order, turn or crop them, then save.";
                    else Scan.Message = err ?? (pages.Count == 0 ? "Nothing came back." : "Page " + Scan.Pages.Count + " scanned" + (pages[0].Note != null ? " (" + pages[0].Note + ")" : "") + ". Put the next page on the glass and scan again, or save.");
                    Fire();
                });
            }, "scan");
            return null;
        }
        public void RemovePage(int i) { if (i >= 0 && i < Scan.Pages.Count) { Scan.Pages.RemoveAt(i); Scan.Message = null; if (EditPage == i) EditPage = -1; else if (EditPage > i) EditPage--; Fire(); } }
        public void ClearPages()
        {
            if (Scan.Pages.Count == 0) return;
            if (Scan.Saved == null && !Ask.Confirm(Win, "Start over?", "The " + Fmt.Count(Scan.Pages.Count, "page") + " scanned so far " + (Scan.Pages.Count == 1 ? "isn't" : "aren't") + " saved yet and will be dropped.", "Start over", "Keep them", AskTone.Danger)) return;
            Scan.Pages.Clear(); Scan.Message = null; Scan.Saved = null; EditPage = -1; Fire();
        }
        public string SaveScan()
        {
            string err; var files = Scanning.Save(Scan.Pages, S.ScansDir, S.ScanFormat, Now(), out err);
            if (err != null) { Scan.Message = err; Fire(); return err; }
            Scan.Saved = files; Scan.Message = "Saved " + (files.Count == 1 ? Path.GetFileName(files[0]) : Fmt.Count(files.Count, "file")) + " in " + S.ScansDir + ".";
            Scan.Pages.Clear(); EditPage = -1; Fire(); return null;
        }

        // ================================================================ look
        public void ApplyLook(bool force)
        {
            var light = Look.Resolve(S.Look, Accent.FilePath); var acc = Accent.Pick(S.UseHallowAccent);
            if (!force && light == Look.IsLight && acc == Accent.Hex) return;
            Look.IsLight = light; Accent.Hex = acc; Program.LoadTheme(Application.Current); Look.TitleBars();
            if (Win != null) Win.Rebuild();
            WriteStatus(false);
        }
        void ShowCrashNotice()
        {
            var f = Crash.Files().FirstOrDefault(); if (f == null || f.Name == S.LastCrashShown) return;
            S.LastCrashShown = f.Name; S.Save();
            if (f.LastWriteTime < DateTime.Now.AddDays(-30)) return;
            Message = "Hallow Printer closed unexpectedly last time. A crash report was saved on this PC (Settings > About). Nothing was sent anywhere.";
        }
        public void OpenFolder(string dir) { if (SnapMode || Paths.TestMode) return; try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); } catch { } }
        public void ShowFile(string file) { if (SnapMode || Paths.TestMode || !File.Exists(file)) return; try { Process.Start("explorer.exe", "/select,\"" + file + "\""); } catch { } }
        // the printer's own page (home network only) or GitHub / Windows' printer settings
        public void OpenUrl(string url)
        {
            if (SnapMode || Paths.TestMode || url == null) return;
            Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
            bool ok = u.Scheme == "https" && u.Host == "github.com" || (u.Scheme == "http" || u.Scheme == "https") && Net.HomeHost(u.Host) || url == "ms-settings:printers";
            if (!ok) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
        public void SetCheckMinutes(int m) { S.CheckMinutes = Math.Max(5, m); S.Save(); if (checkTimer != null) checkTimer.Interval = TimeSpan.FromMinutes(S.CheckMinutes); }

        // ================================================================ the family pipe (counts and states only)
        bool OnUiWait(Action a) { if (SnapMode || ui.CheckAccess()) { a(); return true; } var op = ui.BeginInvoke(a); return op.Wait(TimeSpan.FromSeconds(10)) == DispatcherOperationStatus.Completed; }
        static string Ok(Dictionary<string, object> d) { return "ok " + Family.Json(d); }
        public static readonly string[] Pages = { "printers", "ink", "queue", "scan", "print", "settings" };
        public string Command(string line)
        {
            var l = (line ?? "").Trim(); if (l.Length == 0) return "error no command";
            int sp = l.IndexOf(' '); var cmd = (sp < 0 ? l : l.Substring(0, sp)).ToLowerInvariant(); var arg = sp < 0 ? "" : l.Substring(sp + 1).Trim().ToLowerInvariant();
            if (cmd == "ping") return Ok(new Dictionary<string, object> { { "app", "Printer" }, { "version", Program.Version }, { "look", Look.IsLight ? "light" : "dark" } });
            if (cmd == "status") { string json = null; return OnUiWait(() => json = StatusJson()) && json != null ? "ok " + json : "error busy"; }
            if (cmd == "open") { string err = null; if (!OnUiWait(() => err = Open(arg))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "check") { string err = null; if (!OnUiWait(() => err = CheckCmd())) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "menu") { List<object> items = null; return OnUiWait(() => items = MenuItems()) ? Ok(new Dictionary<string, object> { { "app", "Printer" }, { "items", items } }) : "error busy"; }
            if (cmd == "invoke") { string err = null; if (!OnUiWait(() => err = Invoke(arg))) return "error busy"; return err == null ? "ok" : "error " + err; }
            if (cmd == "quit") { if (Busy) return "error busy"; new Timer(_ => ui.BeginInvoke(new Action(Quit)), null, 300, Timeout.Infinite); return "ok"; }
            return "error unknown command";
        }
        string CheckCmd() { if (Busy) return "busy"; Refresh(true); return null; }
        public string Open(string page)
        {
            var p = string.IsNullOrEmpty(page) ? "printers" : page;
            if (!Pages.Contains(p)) return "unknown page";
            if (Win == null) return "no window";
            Win.Go(p); Win.Bring(); return null;
        }
        public List<object> MenuItems()
        {
            Func<string, string, Dictionary<string, object>> it = (id, label) => new Dictionary<string, object> { { "id", id }, { "label", label } };
            var n = AlertsNow.Count;
            var items = new List<object> { it("printers", "Printers" + (n > 0 ? " (" + n + ")" : "")), it("ink", "Ink and paper"), it("queue", "Print queue" + (R.Jobs.Count > 0 ? " (" + R.Jobs.Count + ")" : "")), it("scan", "Scan"), it("print", "Print a file") };
            items.Add(new Dictionary<string, object> { { "id", "-" } });
            items.Add(it("check", "Check now")); items.Add(it("settings", "Settings"));
            return items;
        }
        public string Invoke(string id)
        {
            if (Pages.Contains(id)) return Open(id);
            if (id == "check") return CheckCmd();
            return "unknown item";
        }
        // status.json: counts and states only - never a printer's name, address, model, a document name, an account or a path
        public StatusCounts Counts()
        {
            var r = R; var real = r.Real; var sup = r.Reports.Where(kv => real.Any(p => p.Name == kv.Key)).Select(kv => kv.Value).Distinct().Where(x => x.Ok).SelectMany(x => x.Supplies).ToList();
            return new StatusCounts
            {
                Printers = real.Count, Offline = real.Count(p => p.Offline), Problems = real.Count(p => p.Problem), DefaultSet = r.Printers.Any(p => p.IsDefault),
                Duplicates = r.Dups.Sum(g => g.Extra.Count), Low = sup.Count(s => s.Low(S.LowInkPercent) && !s.Empty), Empty = sup.Count(s => s.Empty),
                PaperOut = r.Reports.Values.Distinct().Count(x => x.Ok && x.PaperOut), Jobs = r.Jobs.Count, Stuck = r.Jobs.Count(j => j.Stuck),
                Network = r.Network.Count, Scanners = Scan.Loaded ? Scan.Scanners.Count : r.Network.Count(f => f.Scans),
                BuySoon = AlertsNow.Count(a => a.Kind == "buy"), Wsd = r.Network.Count(f => f.Via.Contains("WS-Discovery")),
                History = PrintHist == null ? 0 : PrintHist.Items.Count, PagesWeek = PrintHistory.PagesSince(PrintHist, Now().Date.AddDays(-6)),
            };
        }
        public string StatusJson()
        {
            var k = Counts();
            return Family.Json(new Dictionary<string, object> {
                { "app", "Printer" }, { "version", Program.Version }, { "updated", Family.Time(DateTime.Now) }, { "running", !exiting },
                { "printers", k.Printers }, { "offline", k.Offline }, { "problems", k.Problems }, { "defaultSet", k.DefaultSet }, { "duplicates", k.Duplicates },
                { "suppliesLow", k.Low }, { "suppliesEmpty", k.Empty }, { "paperOut", k.PaperOut }, { "jobs", k.Jobs }, { "stuckJobs", k.Stuck },
                { "networkDevices", k.Network }, { "scanners", k.Scanners }, { "scanPages", Scan.Pages.Count },
                { "checking", Checking }, { "lastCheck", LastCheck.HasValue ? Family.Time(LastCheck.Value) : null },
                { "alerts", AlertsNow.Count }, { "busy", Busy }, { "gameRunning", GameNow }, { "trayMode", TrayIcon != null },
                { "look", Look.IsLight ? "light" : "dark" }, { "lastCrash", Crash.Last().HasValue ? Family.Time(Crash.Last().Value) : null },
                // 1.1 (counts only - never a document name, printer or cartridge)
                { "startWithWindows", StartsWithWindows }, { "buySoon", k.BuySoon }, { "wsdDevices", k.Wsd }, { "printHistory", k.History }, { "pagesThisWeek", k.PagesWeek },
                { "suppliesSuspect", SuspectCount() },   // 1.4: cartridges you saw print faint (a count)
                { "pagesLast30", PagesLast30() } });   // 1.5: pages the printers counted in the last 30 days (a count, all printers)
        }
        public void WriteStatus(bool force)
        {
            if (SnapMode) return;
            if (statusSoon == null) { statusSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; statusSoon.Tick += (s, e) => { statusSoon.Stop(); var json = StatusJson(); var key = System.Text.RegularExpressions.Regex.Replace(json, "\"updated\":\"[^\"]*\"", ""); if (key == lastStatus && !force) return; lastStatus = key; new Thread(() => Family.WriteStatus(json)) { IsBackground = true }.Start(); }; }
            if (force) lastStatus = null;
            statusSoon.Stop(); statusSoon.Start();
        }
        public Action ShutdownApp; public bool Exiting { get { return exiting; } }   // 1.3: tests (closing the window without ending the test run)
        public void Quit()
        {
            if (exiting) return; exiting = true;
            try { Family.WriteStatus(StatusJson()); } catch { }
            Family.Stopping = true;
            if (TrayIcon != null) TrayIcon.Dispose();
            if (Win != null) { Win.ClosingForQuit = true; Win.Close(); }
            if (ShutdownApp != null) ShutdownApp(); else Application.Current.Shutdown();
        }

        // ================================================================ Hallow Printer's own updates
        GhRelease pending; public string UpdateText;
        public void CheckForUpdate(bool manual)
        {
            if (Paths.TestMode || SnapMode) return;
            if (manual) UpdateText = "Checking the update server for a newer Hallow Printer...";
            new Thread(() =>
            {
                var r = Updater.Latest(W.Net);
                ui.BeginInvoke(new Action(() =>
                {
                    S.LastUpdateCheck = DateTime.Now.ToString("s"); S.Save();
                    if (r == null) { if (manual) UpdateText = "Couldn't reach the update server - try again later."; }
                    else if (!Updater.IsNewer(r)) { if (manual) UpdateText = "You have the newest version (v" + Program.Version + ")."; }
                    else { pending = r; UpdateText = "Hallow Printer v" + Updater.Ver(r.Version) + " is available."; if (!manual) Message = UpdateText + " Settings > About installs it."; }
                    Fire();
                }));
            }) { IsBackground = true }.Start();
        }
        public bool HasUpdate { get { return pending != null; } }
        public void InstallUpdate(Window owner)
        {
            if (pending == null) return;
            if (Busy) { Ask.Tell(owner, "Update Hallow Printer", "Hallow Printer is " + BusyWhat + " - update it when that's done."); return; }
            if (!Ask.Confirm(owner, "Update Hallow Printer", "Install Hallow Printer v" + Updater.Ver(pending.Version) + " now?\n\nIt downloads from Hallow's release page, checks the file, and reopens by itself.", "Install now", "Not now", AskTone.Plain)) return;
            var r = pending; UpdateText = "Updating..."; Fire();
            new Thread(() => { var err = Updater.Install(W.Net, r); ui.BeginInvoke(new Action(() => { UpdateText = err ?? "Installing - Hallow Printer reopens by itself."; Fire(); })); }) { IsBackground = true }.Start();
        }
    }

    public class StatusCounts { public int Printers, Offline, Problems, Duplicates, Low, Empty, PaperOut, Jobs, Stuck, Network, Scanners, BuySoon, Wsd, History, PagesWeek; public bool DefaultSet; }
}
