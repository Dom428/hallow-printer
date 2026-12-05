// Hallow Printer 1.1 tests - the same strict rules: no real printer, no real spooler or print queue, no real Run key, no network
// beyond 127.0.0.1. Printing goes to FakePrintOut (records the job, draws each sheet once in memory); WS-Discovery is answered by a
// fake printer on 127.0.0.1 (UDP + HTTP); the Run key is a file in the test folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void Tests11()
        {
            Startup11();
            InkHistory11();
            Feeder11();
            PageEdits11();
            PrintPlan11();
            PrintDocs11();
            PrintFlow11();
            TidyUp11();
            PrintHistory11();
            Wsd11();
            Ui11();
        }

        // ================================================================ Start with Windows
        class ThrowingRunKey : IRunKey
        {
            public string Get(string name) { return null; }
            public void Set(string name, string value) { throw new UnauthorizedAccessException("no"); }
            public void Delete(string name) { throw new UnauthorizedAccessException("no"); }
        }
        static void Startup11()
        {
            int refused = 0;
            foreach (var a in new Action[] { () => new RealRunKey().Get("HallowPrinter"), () => new RealRunKey().Set("HallowPrinter", "x"), () => new RealRunKey().Delete("HallowPrinter") })
                try { a(); } catch (InvalidOperationException) { refused++; }
            Ok(refused == 3, "start with Windows: the real Run key refuses in test mode (get, set and delete)");
            var file = Path.Combine(Dir, "run-key-test.json"); var k = new FileRunKey(file);
            var c = Demo.Make(false); c.W.RunKey = k; c.StartupExe = @"C:\Demo\Programs\Hallow Printer\HallowPrinter.exe"; c.Apply(c.Read());
            Ok(!c.StartsWithWindows && !File.Exists(file) && c.StatusJson().Contains("\"startWithWindows\":false"), "start with Windows: off by default (nothing written)");
            Ok(c.SetStartWithWindows(true) == null && k.Get("HallowPrinter") == "\"C:\\Demo\\Programs\\Hallow Printer\\HallowPrinter.exe\" --tray", "start with Windows: on = HallowPrinter = \"<exe>\" --tray (the value the uninstaller removes)");
            Ok(c.StartsWithWindows && c.StatusJson().Contains("\"startWithWindows\":true") && new FileRunKey(file).Get("HallowPrinter") != null, "start with Windows: kept in the (stand-in) key; status.json says so");
            Ok(c.SetStartWithWindows(false) == null && k.Get("HallowPrinter") == null && !c.StartsWithWindows, "start with Windows: off = the value is removed");
            k.Set("Other", "x"); c.SetStartWithWindows(true); c.SetStartWithWindows(false);
            Ok(k.Get("Other") == "x", "start with Windows: other startup entries are left alone");
            Ok(StartWithWindows.ExeOf("\"C:\\A B\\HallowPrinter.exe\" --tray") == "C:\\A B\\HallowPrinter.exe" && StartWithWindows.ExeOf("C:\\X\\HallowPrinter.exe --tray") == "C:\\X\\HallowPrinter.exe" && StartWithWindows.ExeOf("") == null, "start with Windows: the exe a Run value starts");
            c.SetStartWithWindows(true);
            Ok(!StartWithWindows.OtherCopy(k, c.StartupExe) && StartWithWindows.OtherCopy(k, @"C:\Elsewhere\HallowPrinter.exe"), "start with Windows: a value for a copy in another folder is noticed");
            var c0 = Demo.Make(false); c0.W.RunKey = null;
            Ok(c0.SetStartWithWindows(true) != null && !c0.StartsWithWindows, "start with Windows: no key = a sentence, no crash");
            Ok(StartWithWindows.Set(new ThrowingRunKey(), true, "C:\\x.exe").StartsWith("Windows didn't take the change"), "start with Windows: Windows refusing is said plainly");
            var src = File.ReadAllText(Path.Combine(SrcDir(), "App.cs"));
            Ok(src.Contains("new FileRunKey(Path.Combine(Paths.TestDir, \"run-key.json\"))") && src.Contains("bool tray = args.Contains(\"--tray\")") && src.Contains("c.Start(!tray)"), "start with Windows: test mode uses a file in the test folder; --tray starts without the window");
            var un = File.ReadAllText(Path.Combine(SrcDir(), @"..\package\Uninstall.ps1"));
            Ok(un.Contains("CurrentVersion\\Run' -Name 'HallowPrinter'"), "start with Windows: the uninstaller removes the same value");
            // the notices that come with it: low ink and (when switched on) offline - one each, never during a game
            var s = PrinterSettings.Fix(new PrinterSettings { AlertOffline = true }); var d = Demo.Make(true); d.Apply(d.Read());
            var al = Alerts.From(s, d.R.Printers, d.R.Reports, d.R.Dups);
            var n = Alerts.Notice(s, al, false);
            Ok(n != null && al.Any(a => a.Kind == "offline" && Alerts.KindOn(s, a.Kind)) && al.Any(a => a.Kind == "ink") && Alerts.Notice(s, al, false) == null, "tray: low ink and a printer going offline make one quiet notice, said once");
        }
        static string SrcDir() { return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), @"..\src")); }

        // ================================================================ ink history
        static void InkHistory11()
        {
            var f = new InkHistoryFile(); var t0 = new DateTime(2026, 11, 1, 9, 0, 0);
            Ok(InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = 80 } }, t0) && f.Tracks.Count == 1 && f.Tracks[0].Samples.Count == 1, "ink history: the first level is kept");
            Ok(!InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = 80 } }, t0.AddHours(1)) && f.Tracks[0].Samples.Count == 1, "ink history: the same level an hour later isn't kept again");
            Ok(InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = 80 } }, t0.AddHours(7)) && f.Tracks[0].Samples.Count == 2, "ink history: ... but after 6 hours it is (the cartridge sat unused)");
            Ok(!InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = Supply.UnknownLevel }, new Supply { Name = "", Percent = 50 } }, t0.AddHours(8)), "ink history: unknown levels and nameless supplies are skipped");
            for (int d = 1; d <= 20; d++) InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = 80 - d } }, t0.AddDays(d));   // 1% a day
            var now = t0.AddDays(20);
            var fc = InkHistory.Forecast(InkHistory.Find(f, "p", "black"), now, 14, 15);
            Ok(Math.Abs(fc.PerDay - 1) < 0.1 && fc.RunsOut.HasValue && Math.Abs((fc.RunsOut.Value - now.Date.AddDays(60)).TotalDays) <= 1 && !fc.BuySoon && fc.Pace == "about 7% a week", "ink history: 1% a day at 60% = runs out in about 60 days, \"about 7% a week\" (" + fc.PerDay + ", " + fc.RunsOut + ")");
            for (int d = 21; d <= 50; d++) InkHistory.Record(f, "P", new[] { new Supply { Name = "Black", Percent = 80 - d } }, t0.AddDays(d));
            now = t0.AddDays(50); fc = InkHistory.Forecast(InkHistory.Find(f, "P", "Black"), now, 14, 15);
            var fc30 = InkHistory.Forecast(InkHistory.Find(f, "P", "Black"), now, 31, 15);
            Ok(!fc.BuySoon && fc.RunsOut.HasValue && Math.Abs((fc.RunsOut.Value - now.Date.AddDays(30)).TotalDays) <= 1 && fc30.BuySoon, "ink history: at 30% and 1% a day (30 days left) - not yet with a 14-day reminder, \"buy soon\" with a 31-day one");
            var g = new InkHistoryFile();
            InkHistory.Record(g, "P", new[] { new Supply { Name = "C", Percent = 30 } }, t0);
            InkHistory.Record(g, "P", new[] { new Supply { Name = "C", Percent = 22 } }, t0.AddDays(4));
            Ok(InkHistory.Forecast(InkHistory.Find(g, "P", "C"), t0.AddDays(4), 14, 15).BuySoon && InkHistory.Forecast(InkHistory.Find(g, "P", "C"), t0.AddDays(4), 14, 15).RunsOut.Value == t0.Date.AddDays(15), "ink history: 2% a day at 22% = runs out in 11 days -> buy soon");
            InkHistory.Record(g, "P", new[] { new Supply { Name = "C", Percent = 98 } }, t0.AddDays(5));   // a new cartridge
            var tg = InkHistory.Find(g, "P", "C"); var fg = InkHistory.Forecast(tg, t0.AddDays(5), 14, 15);
            Ok(tg.Changed != null && fg.Changed.HasValue && fg.PerDay == 0 && !fg.RunsOut.HasValue && !fg.BuySoon, "ink history: a jump up = a new cartridge; the pace starts again (no guess from one level)");
            var h = new InkHistoryFile(); InkHistory.Record(h, "P", new[] { new Supply { Name = "K", Percent = 50 } }, t0); InkHistory.Record(h, "P", new[] { new Supply { Name = "K", Percent = 50 } }, t0.AddDays(10));
            Ok(InkHistory.Forecast(InkHistory.Find(h, "P", "K"), t0.AddDays(10), 14, 15).PerDay == 0, "ink history: a level that doesn't go down gives no date");
            var low = new InkHistoryFile(); InkHistory.Record(low, "P", new[] { new Supply { Name = "K", Percent = 9 } }, t0);
            Ok(InkHistory.Forecast(InkHistory.Find(low, "P", "K"), t0, 14, 15).BuySoon, "ink history: already low = buy soon");
            Ok(InkHistory.Around(new DateTime(2026, 12, 18), new DateTime(2026, 12, 2)) == "around 18 Dec" && InkHistory.Around(new DateTime(2027, 2, 3), new DateTime(2026, 12, 2)) == "around 3 Feb 2027" && InkHistory.Around(new DateTime(2026, 12, 1), new DateTime(2026, 12, 2)) == "any day now", "ink history: \"around 18 Dec\", the year when it's another one");
            // old samples go, and at most MaxSamples
            var o = new InkHistoryFile(); InkHistory.Record(o, "P", new[] { new Supply { Name = "K", Percent = 90 } }, t0.AddDays(-500)); InkHistory.Record(o, "P", new[] { new Supply { Name = "K", Percent = 80 } }, t0);
            Ok(InkHistory.Find(o, "P", "K").Samples.Count == 1, "ink history: levels older than about a year are dropped");
            // saved in the test folder, and a broken file = empty
            InkHistory.Save(f);
            var back = InkHistory.Load();
            Ok(File.Exists(InkHistory.FilePath) && InkHistory.FilePath.StartsWith(Dir) && back.Tracks.Count == 1 && back.Tracks[0].Samples.Count == f.Tracks[0].Samples.Count, "ink history: saved in Hallow Printer's own folder (here the test folder) and read back");
            File.WriteAllText(InkHistory.FilePath, "{ broken"); Ok(InkHistory.Load().Tracks.Count == 0, "ink history: a broken file = an empty history"); File.Delete(InkHistory.FilePath);
            // the controller: forecasts and "Buy soon" for the made-up printers
            var c = Demo.Make(true); Demo.SeedInk(c.InkHist, Demo.Today); c.Apply(c.Read());
            var buy = c.AlertsNow.Where(a => a.Kind == "buy").ToList();
            Ok(buy.Count == 1 && buy[0].Text.Contains("Brother") && buy[0].Text.Contains("Black Toner") && buy[0].Text.Contains("runs out around") && !buy.Any(a => a.Text.Contains("Tri-color")), "buy soon: the toner going fast gets a reminder; the tri-colour that's already low has its own low notice");
            Ok(!Regex.IsMatch(string.Join(" ", buy.Select(a => a.Text)), @"https?:|www\.|\.com|shop|store|amazon", RegexOptions.IgnoreCase), "buy soon: no shop, no link");
            var hp = c.R.Printer(Demo.HpCopy); DeviceReport rep; c.R.Reports.TryGetValue(Demo.HpCopy, out rep);
            var kf = c.InkFor(Demo.HpCopy, rep, rep.Supplies.First(x => x.Name == "Black Cartridge"));
            Ok(kf != null && kf.Pace == "about 7% a week" && kf.RunsOut.HasValue && !kf.BuySoon, "ink page: the HP's black - its pace and when it runs out");
            var tri = c.InkFor(Demo.HpCopy, rep, rep.Supplies.First(x => x.Name == "Tri-color Cartridge"));
            Ok(tri != null && tri.Changed.HasValue && tri.BuySoon, "ink page: the tri-colour shows when the new one went in, and \"Buy soon\"");
            Ok(c.InkFor(Demo.Hp, rep, rep.Supplies[0]) != null, "ink history: a printer in Windows twice shares one history");
            var s = c.S; s.LastAlertKeys = null;
            var note = Alerts.Notice(s, c.AlertsNow.Where(a => a.Kind == "buy").ToList(), false);
            Ok(note != null && note.Contains("buy a new") && Alerts.Notice(s, c.AlertsNow.Where(a => a.Kind == "buy").ToList(), false) == null, "buy soon: one tray notice, then quiet");
            s.AlertBuy = false; Ok(!Alerts.KindOn(s, "buy"), "buy soon: switched off in Settings = no notice"); s.AlertBuy = true; s.AlertInk = false; Ok(!Alerts.KindOn(s, "buy"), "buy soon: quiet when ink notices are off too"); s.AlertInk = true;
            var js = c.StatusJson();
            Ok(js.Contains("\"buySoon\":1") && !js.Contains("Toner") && !js.Contains("Cartridge"), "status.json: \"buySoon\" is a count - no cartridge or printer names");
            var before = c.InkHist.Tracks.Sum(t => t.Samples.Count); c.Now = () => Demo.Today.AddDays(1); c.Apply(c.Read());
            Ok(c.InkHist.Tracks.Sum(t => t.Samples.Count) > before, "ink history: each look adds the levels");
            c.S.KeepInkHistory = false; before = c.InkHist.Tracks.Sum(t => t.Samples.Count); c.Now = () => Demo.Today.AddDays(2); c.Apply(c.Read());
            Ok(c.InkHist.Tracks.Sum(t => t.Samples.Count) == before, "ink history: switched off = nothing kept");
            Ask.Answer = a => false; c.ClearInkHistory(); Ok(c.InkHist.Tracks.Count > 0, "ink history: Forget asks first; \"Keep it\" keeps it");
            Ask.Answer = a => true; c.ClearInkHistory(); Ok(c.InkHist.Tracks.Count == 0, "ink history: Forget clears it"); Ask.Answer = null;
        }

        // ================================================================ scanning: the feeder
        static void Feeder11()
        {
            var caps = Escl.ParseCaps(Demo.CapsXmlFeeder);
            Ok(caps.Feeder && caps.FeederWidth == 2550 && caps.FeederHeight == 4200 && caps.MaxHeight == 3508 && caps.Resolutions.Contains(300), "eSCL: a scanner with a document feeder (its own page size; the glass keeps its own)");
            Ok(!Escl.ParseCaps(Demo.CapsXml).Feeder, "eSCL: no Adf = no feeder offered");
            var xml = Escl.ScanSettingsXml(new ScanRequest { Source = "Feeder", Height = 4200 });
            Ok(xml.Contains("<pwg:InputSource>Feeder</pwg:InputSource>") && xml.Contains("<pwg:Height>4200</pwg:Height>"), "eSCL: ScanSettings for the feeder");
            Ok(Escl.AdfState("<scan:ScannerStatus><pwg:State>Idle</pwg:State><scan:AdfState>ScannerAdfEmpty</scan:AdfState></scan:ScannerStatus>") == "ScannerAdfEmpty" && Escl.AdfState("<x/>") == null, "eSCL: the feeder's state from ScannerStatus");
            var page = Demo.PageJpeg(0); int next = 0;
            using (var sc = new StandIn(q =>
            {
                if (q.Path == "/eSCL/ScanJobs" && q.Method == "POST") return new Resp { Status = 201, Location = "/eSCL/ScanJobs/5" };
                if (q.Path == "/eSCL/ScanJobs/5/NextDocument") { next++; return next <= 3 ? new Resp { Body = page, ContentType = "image/jpeg" } : new Resp { Status = 404 }; }
                return new Resp { Status = 404 };
            }))
            {
                string err; var pages = Escl.Scan(new RealNet(), sc.Url + "/eSCL", new ScanRequest { Source = "Feeder" }, null, out err);
                Ok(err == null && pages.Count == 3 && next == 4, "eSCL over HTTP: the feeder - NextDocument until 404 = every page in one go (3)");
            }
            using (var empty = new StandIn(q => q.Method == "POST" ? new Resp { Status = 409 } : new Resp { Status = 404 }))
            {
                string err; var pages = Escl.Scan(new RealNet(), empty.Url + "/eSCL", new ScanRequest { Source = "Feeder" }, null, out err);
                Ok(pages.Count == 0 && err == Escl.FeederEmpty, "eSCL over HTTP: an empty feeder (409) is said plainly");
            }
            // the controller with the made-up scanner that has a feeder
            var c = Demo.Make(true); ((DemoNet)c.W.Net).FeederCaps = true; c.Apply(c.Read()); c.LoadScanners();
            Ok(c.Scan.Current.Caps.Feeder && !c.FeederChosen, "scan: the feeder is offered; the glass stays the default");
            c.S.ScanSource = "feeder";
            Ok(c.FeederChosen, "scan: the feeder chosen");
            c.StartScan();
            Ok(c.Scan.Pages.Count == 3 && c.Scan.Message.Contains("3 pages came from the feeder") && ((DemoNet)c.W.Net).Seen.Count(x => x.StartsWith("POST") && x.Contains("ScanJobs")) == 1, "scan: one press of Scan the feeder = all 3 pages, one job");
            c.S.ScanSource = "glass"; c.StartScan();
            Ok(c.Scan.Pages.Count == 4, "scan: then Scan another page from the glass adds one more");
            ((DemoNet)c.W.Net).FeederPages = 0; c.S.ScanSource = "feeder"; c.StartScan();
            Ok(c.Scan.Pages.Count == 4 && c.Scan.Message == Escl.FeederEmpty, "scan: an empty feeder says so and adds nothing");
            var w = Demo.Make(true); w.Scan.Scanners.Add(new Scanner { Name = "USB", WiaId = "x", Caps = caps }); w.Scan.Selected = 0; w.S.ScanSource = "feeder";
            Ok(!w.FeederChosen, "scan: a USB (WIA) scanner never gets the eSCL feeder");
        }

        // ================================================================ scanning: order, turn, crop
        static void PageEdits11()
        {
            var p = new Pix(3, 2); for (int i = 0; i < 6; i++) p.P[i] = i + 1;   // 1 2 3 / 4 5 6
            var r = ScanEdit.Turn(p, 90);
            Ok(r.W == 2 && r.H == 3 && r.P.SequenceEqual(new[] { 4, 1, 5, 2, 6, 3 }), "turn: a quarter to the right moves every pixel whole (3x2 -> 2x3)");
            Ok(ScanEdit.Turn(p, 180).P.SequenceEqual(new[] { 6, 5, 4, 3, 2, 1 }) && ScanEdit.Turn(p, 270).P.SequenceEqual(new[] { 3, 6, 2, 5, 1, 4 }) && ScanEdit.Turn(p, -90).P.SequenceEqual(ScanEdit.Turn(p, 270).P), "turn: half and three quarters (and left = three quarters right)");
            var four = ScanEdit.Turn(ScanEdit.Turn(ScanEdit.Turn(ScanEdit.Turn(p, 90), 90), 90), 90);
            Ok(four.W == 3 && four.P.SequenceEqual(p.P), "turn: four quarters = as it was");
            var box = new Rect(0.1, 0.2, 0.3, 0.4); var tb = ScanEdit.TurnBox(box, 90);
            Ok(Math.Abs(tb.X - 0.4) < 1e-9 && Math.Abs(tb.Y - 0.1) < 1e-9 && Math.Abs(tb.Width - 0.4) < 1e-9 && Math.Abs(tb.Height - 0.3) < 1e-9, "crop: the box turns with the page");
            var back = ScanEdit.TurnBox(ScanEdit.TurnBox(ScanEdit.TurnBox(tb, 90), 90), 90);
            Ok(Math.Abs(back.X - box.X) < 1e-9 && Math.Abs(back.Y - box.Y) < 1e-9 && Math.Abs(back.Width - box.Width) < 1e-9, "crop: four turns of the box = the same box");
            var cl = ScanEdit.Clamp(new Rect(0.9, -0.2, 0.5, 0.01));
            Ok(cl.Right <= 1.0000001 && cl.Y >= 0 && cl.Height >= ScanEdit.MinCrop && cl.Width == 0.5, "crop: the box stays on the page and never gets too small");
            var px = ScanEdit.ToPixels(new Rect(0.25, 0.5, 0.5, 0.5), 400, 200);
            Ok(px.X == 100 && px.Y == 100 && px.Width == 200 && px.Height == 100, "crop: the box in pixels");
            var l = new List<string> { "a", "b", "c" };
            Ok(ScanEdit.Move(l, 0, 1) == 1 && string.Join("", l) == "bac" && ScanEdit.Move(l, 2, -2) == 0 && string.Join("", l) == "cba" && ScanEdit.Move(l, 0, -1) == 0 && string.Join("", l) == "cba", "order: earlier / later, and the ends stay put");
            // the saved page: turned and cropped; untouched = exactly as scanned
            var jpg = Imaging.EncodeJpeg(Demo.PagePix(400, 600, 0), 100, 85);
            var sp = new ScanPage { Jpeg = jpg, Dpi = 100 };
            Ok(ReferenceEquals(ScanEdit.Final(sp), jpg), "save: a page that wasn't turned or cropped is saved exactly as scanned");
            sp.Turn = 90; int w, h, comps; Jpeg.Info(ScanEdit.Final(sp), out w, out h, out comps);
            Ok(w == 600 && h == 400, "save: a turned page is saved turned (400x600 -> 600x400)");
            sp.Crop = new Rect(0, 0, 0.5, 0.5); Jpeg.Info(ScanEdit.Final(sp), out w, out h, out comps);
            Ok(w == 300 && h == 200, "save: and cropped to the box");
            var folder = Path.Combine(Dir, "Scans11"); string err;
            var files = Scanning.Save(new List<ScanPage> { sp, new ScanPage { Jpeg = jpg, Dpi = 100 } }, folder, "pdf", Demo.Today, out err);
            var text = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(files[0]));
            Ok(err == null && text.Contains("/Count 2") && text.Contains("/MediaBox [0 0 216 144]") && text.Contains("/MediaBox [0 0 288 432]"), "save: one PDF, page 1 turned and cropped, page 2 as it was");
            // the controller: move, turn, crop, auto crop, remove
            var c = Demo.Make(true); c.Apply(c.Read()); c.LoadScanners(); c.StartScan(); c.StartScan(); c.StartScan();
            var first = c.Scan.Pages[0];
            c.MovePage(0, 1); Ok(c.Scan.Pages[1] == first && c.Scan.Message.Contains("now page 2"), "scan: Move later");
            c.TurnPage(1, 1); Ok(first.Turn == 90 && first.Thumb != null && ((BitmapSource)first.Thumb).PixelWidth > ((BitmapSource)first.Thumb).PixelHeight, "scan: Turn right - the preview turns too");
            c.TurnPage(1, -1); Ok(first.Turn == 0, "scan: Turn left turns it back");
            c.SetCrop(1, new Rect(0.1, 0.1, 0.5, 0.5)); Ok(first.Crop.HasValue, "scan: a crop box is kept with the page");
            c.SetCrop(1, new Rect(0, 0, 1, 1)); Ok(!first.Crop.HasValue, "scan: the whole page = no crop");
            c.AutoCrop(1); Ok(first.Crop.HasValue && first.Crop.Value.Width < 1 && first.Crop.Value.X > 0, "scan: Crop to the page puts the box around what's on the page");
            c.OpenEditor(2); c.RemovePage(1); Ok(c.EditPage == 1 && c.Scan.Pages.Count == 2, "scan: removing an earlier page keeps the editor on the same page");
            // the crop box you drag (and move with the keys)
            var cv = new CropView(BitmapSource.Create(100, 130, 96, 96, PixelFormats.Bgr32, null, new byte[100 * 130 * 4], 400), null, 200, 260);
            Rect got = Rect.Empty; cv.Changed += b => got = b;
            cv.MoveBy(0.1, 0.2, 1);
            Ok(Math.Abs(cv.Box.X - 0.1) < 1e-9 && Math.Abs(cv.Box.Y - 0.2) < 1e-9 && Math.Abs(cv.Box.Right - 1) < 1e-9 && got == cv.Box, "crop box: dragging the top-left corner sizes it (the other corners stay)");
            cv.MoveBy(0.5, 0, 0); Ok(Math.Abs(cv.Box.Right - 1) < 1e-9 && Math.Abs(cv.Box.Width - 0.9) < 1e-9, "crop box: moving the box stops at the edge of the page");
            cv.MoveBy(-5, -5, 4); Ok(cv.Box.Width >= ScanEdit.MinCrop - 1e-9 && cv.Box.Height >= ScanEdit.MinCrop - 1e-9, "crop box: a corner can't turn it inside out (5% at least)");
            Ok(cv.Corners.All(t => t.Focusable && t.IsTabStop && System.Windows.Automation.AutomationProperties.GetName(t).Contains("corner")) && cv.Mover.Focusable && System.Windows.Automation.AutomationProperties.GetName(cv.Mover).Contains("Crop box"), "crop box: the corners and the box are reachable with Tab and named for screen readers");
        }

        // ================================================================ printing: the plan
        static void PrintPlan11()
        {
            string e;
            Ok(PrintPlan.ParsePages("", 5, out e).SequenceEqual(new[] { 0, 1, 2, 3, 4 }) && PrintPlan.ParsePages("all", 2, out e).Count == 2, "pages: empty or \"all\" = every page");
            Ok(PrintPlan.ParsePages("1-3, 5", 6, out e).SequenceEqual(new[] { 0, 1, 2, 4 }) && PrintPlan.ParsePages(" 4- ", 6, out e).SequenceEqual(new[] { 3, 4, 5 }) && PrintPlan.ParsePages("-2", 6, out e).SequenceEqual(new[] { 0, 1 }) && PrintPlan.ParsePages("3-1", 6, out e).SequenceEqual(new[] { 2, 1, 0 }) && PrintPlan.ParsePages("2;2", 3, out e).SequenceEqual(new[] { 1, 1 }), "pages: \"1-3, 5\", \"4-\", \"-2\", backwards, repeats");
            Ok(PrintPlan.ParsePages("9", 5, out e) == null && e.Contains("isn't in this document") && PrintPlan.ParsePages("0", 5, out e) == null && e.Contains("start at 1") && PrintPlan.ParsePages("two", 5, out e) == null && e.Contains("isn't a page number") && PrintPlan.ParsePages(",", 5, out e) == null, "pages: a page that isn't there, 0, words and nothing are refused in plain words");
            var letter = PrintPlan.Paper("letter"); var a4 = PrintPlan.Paper("a4");
            Ok(letter.Width == 8.5 && letter.Height == 11 && Math.Abs(a4.Width - 8.27) < 0.01 && Math.Abs(a4.Height - 11.69) < 0.01, "paper: Letter and A4 in inches");
            var c1 = PrintPlan.Cells(1, letter); var c2 = PrintPlan.Cells(2, letter); var c4 = PrintPlan.Cells(4, a4);
            Ok(c1.Count == 1 && c2.Count == 2 && c4.Count == 4 && c4.Concat(c2).All(r => r.X >= 0.25 && r.Y >= 0.25) && c2.All(r => r.Right <= 8.25 + 1e-9 && r.Bottom <= 10.75 + 1e-9) && c4.All(r => r.Right <= a4.Width - 0.25 + 1e-9), "layouts: 1, 2 or 4 cells inside the printable area (a quarter inch kept free)");
            Ok(!c4[0].IntersectsWith(c4[1]) && !c4[0].IntersectsWith(c4[2]) && !c2[0].IntersectsWith(c2[1]), "layouts: the cells don't overlap");
            bool turn;
            var r1 = PrintPlan.Place(new Size(11, 8.5), c1[0], "fit", out turn);
            Ok(turn && Math.Abs(r1.Width - 8) < 0.01 && r1.Height <= c1[0].Height + 1e-9, "fit: a landscape page on portrait paper is turned and fits the width");
            var r2 = PrintPlan.Place(new Size(6, 4), c2[0], "fit", out turn);
            Ok(!turn && Math.Abs(r2.Height - c2[0].Height) < 0.01 && r2.Width <= c2[0].Width + 1e-9, "fit: a landscape photo in a landscape half-sheet isn't turned");
            var r3 = PrintPlan.Place(new Size(4, 6), c4[0], "fill", out turn);
            Ok(!turn && r3.Width >= c4[0].Width - 1e-9 && r3.Height >= c4[0].Height - 1e-9 && (Math.Abs(r3.Width - c4[0].Width) < 0.01 || Math.Abs(r3.Height - c4[0].Height) < 0.01), "fill: covers the whole cell (the edges are cut)");
            var r4 = PrintPlan.Place(new Size(2, 3), c1[0], "actual", out turn);
            Ok(!turn && Math.Abs(r4.Width - 2) < 1e-9 && Math.Abs(r4.Height - 3) < 1e-9 && Math.Abs(r4.X + 1 - 4.25) < 1e-9, "actual size: 2 x 3 inches stays 2 x 3, centred");
            var sh = PrintPlan.Sheets(new List<int> { 0, 1, 2, 3, 4 }, new PrintOptions { PerSheet = 4 });
            Ok(sh.Count == 2 && sh[0].Items.Count == 4 && sh[1].Items.Count == 1 && sh[1].Items[0].Page == 4, "sheets: 5 pictures 4 to a sheet = 2 sheets");
            Ok(PrintPlan.Sheets(new List<int> { 0, 1, 2 }, new PrintOptions { PerSheet = 3 }).Count == 3, "sheets: an odd layout number falls back to 1 per sheet");
            Ok(PrintPlan.Order(3, 2).SequenceEqual(new[] { 0, 1, 2, 0, 1, 2 }), "copies: collated (every copy whole)");
            List<int> f, b;
            PrintPlan.Duplex(4, 1, true, out f, out b); Ok(f.SequenceEqual(new[] { 0, 2 }) && b.SequenceEqual(new[] { 3, 1 }), "two-sided by hand: 4 sides = fronts 1, 3 then backs 4, 2 (last first)");
            PrintPlan.Duplex(5, 1, true, out f, out b); Ok(f.SequenceEqual(new[] { 0, 2, 4 }) && b.SequenceEqual(new[] { -1, 3, 1 }), "two-sided by hand: 5 sides = a blank first on the backs, so they line up");
            PrintPlan.Duplex(5, 1, false, out f, out b); Ok(f.SequenceEqual(new[] { 0, 2, 4 }) && b.SequenceEqual(new[] { 1, 3 }), "two-sided by hand: first-first - the last sheet needs no back");
            PrintPlan.Duplex(3, 2, true, out f, out b); Ok(f.SequenceEqual(new[] { 0, 2, 0, 2 }) && b.SequenceEqual(new[] { -1, 1, -1, 1 }), "two-sided by hand: every copy starts on a fresh sheet");
            // a sheet drawn: a red page, greyscale makes it grey
            var red = BitmapSource.Create(4, 6, 96, 96, PixelFormats.Bgr32, null, Enumerable.Repeat(new byte[] { 0, 0, 255, 0 }, 24).SelectMany(x => x).ToArray(), 16); red.Freeze();
            var sheet = PrintPlan.Sheets(new List<int> { 0 }, new PrintOptions())[0];
            Func<bool, byte[]> mid = grey => { var t = PrintPlan.Thumb(PrintPlan.Compose(sheet, letter, "fit", grey, i => new Size(4, 6), i => red), letter, 85); var px = new byte[4]; t.CopyPixels(new Int32Rect(42, 55, 1, 1), px, 4, 0); return px; };
            var col = mid(false); var gr = mid(true);
            Ok(col[2] > 200 && col[1] < 60 && col[0] < 60 && Math.Abs(gr[0] - gr[1]) < 3 && Math.Abs(gr[1] - gr[2]) < 3 && gr[2] < 200, "sheet: drawn in colour, or greyscale when asked");
            var t0 = PrintPlan.Thumb(PrintPlan.Compose(sheet, letter, "fit", false, i => new Size(4, 6), i => red), letter, 85); var corner = new byte[4]; t0.CopyPixels(new Int32Rect(1, 1, 1, 1), corner, 4, 0);
            Ok(corner[0] > 240 && corner[1] > 240 && corner[2] > 240, "sheet: the edges stay white paper");
        }

        // ================================================================ printing: opening files
        static void PrintDocs11()
        {
            var folder = Path.Combine(Dir, "ToPrint"); Directory.CreateDirectory(folder);
            var pdfFile = Path.Combine(folder, "Letter.pdf"); File.WriteAllBytes(pdfFile, Demo.LetterPdf());
            var jpg1 = Path.Combine(folder, "a.jpg"); File.WriteAllBytes(jpg1, Imaging.EncodeJpeg(Demo.PhotoPix(300, 200, 1), 150, 85));
            var png1 = Path.Combine(folder, "b.png"); File.WriteAllBytes(png1, Imaging.EncodePng(Demo.PhotoPix(100, 200, 2), 100));
            var txt = Path.Combine(folder, "notes.txt"); File.WriteAllText(txt, "hello");
            var fake = Path.Combine(folder, "fake.pdf"); File.WriteAllText(fake, "not a pdf at all");
            string err;
            var pdf = PrintDocs.Open(new[] { pdfFile }, out err);
            Ok(err == null && pdf is PdfDoc && pdf.Count == 2 && pdf.Name == "Letter.pdf" && Math.Abs(pdf.PageInches(0).Width - 8.5) < 0.05 && Math.Abs(pdf.PageInches(0).Height - 11) < 0.05, "print: a PDF opens through Windows' own PDF reader (2 pages, 8.5 x 11 in)");
            var bmp = pdf.Render(1, 300);
            Ok(bmp != null && bmp.IsFrozen && Math.Max(bmp.PixelWidth, bmp.PixelHeight) == 300 && bmp.PixelHeight > bmp.PixelWidth, "print: a PDF page is drawn at the size asked for");
            var pics = PrintDocs.Open(new[] { jpg1, png1 }, out err);
            Ok(err == null && pics is ImageDoc && pics.Count == 2 && pics.Photos && pics.Name == "2 pictures" && Math.Abs(pics.PageInches(0).Width - 2) < 0.01 && Math.Abs(pics.PageInches(1).Height - 2) < 0.01, "print: pictures - each one a page at its own size (pixels / dpi)");
            var pr = pics.Render(0, 120); Ok(pr.PixelWidth == 120 && pr.PixelHeight == 80, "print: a picture is drawn no bigger than needed");
            Ok(PrintDocs.Open(new[] { txt }, out err) == null && err.Contains("isn't a PDF or a picture"), "print: a text file is refused in plain words");
            Ok(PrintDocs.Open(new[] { pdfFile, jpg1 }, out err) == null && err.Contains("One PDF at a time"), "print: a PDF together with pictures is refused");
            Ok(PrintDocs.Open(new[] { fake }, out err) == null && err.Contains("isn't a PDF inside"), "print: a file called .pdf that isn't one is refused");
            Ok(PrintDocs.Open(new[] { Path.Combine(folder, "gone.pdf") }, out err) == null && err.Contains("isn't there"), "print: a file that's gone is said");
            Ok(PrintDocs.Open(new string[0], out err) == null && err != null, "print: nothing = nothing to print");
            // EXIF orientation 6 (a phone photo taken upright) is turned upright
            var enc = new JpegBitmapEncoder(); var meta = new BitmapMetadata("jpg"); meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            enc.Frames.Add(BitmapFrame.Create(Imaging.Source(Demo.PhotoPix(300, 200, 3), 100), null, meta, null));
            var ex = Path.Combine(folder, "phone.jpg"); using (var fs = File.Create(ex)) enc.Save(fs);
            var ph = PrintDocs.Open(new[] { ex }, out err);
            Ok(ph != null && ph.PageInches(0).Height > ph.PageInches(0).Width && ph.Render(0, 150).PixelHeight == 150, "print: a phone photo is turned the way the camera says (EXIF)");
        }

        // ================================================================ printing: the whole way (to the stand-in)
        static void PrintFlow11()
        {
            Ok(new RealPrintOut().Print(new PrintJobSpec { Printer = "x", Sequence = new List<int> { 0 } }) == "Test mode never prints.", "print: the real print path refuses in test mode (nothing reaches Windows' queue)");
            var c = Demo.Make(true); c.Apply(c.Read()); var po = (FakePrintOut)c.W.Printer;
            Ok(c.PrintTargets().First() == Demo.HpCopy && !c.PrintTargets().Contains(Demo.Hp), "print: the default printer first; the duplicate queue isn't offered");
            c.UseDoc(Demo.Letter());
            Ok(c.Print.SheetCount == 2 && c.Print.Previews.Count == 2 && c.Print.Printer == Demo.HpCopy && c.Print.Error == null, "print: a two-page PDF = two sheets in the preview, on the default printer");
            c.PrintOption(o => o.Pages = "2"); Ok(c.Print.SheetCount == 1, "print: pages \"2\" = one sheet");
            c.PrintOption(o => o.Pages = "7"); Ok(c.Print.Error != null && c.PrintNow() != null && po.Jobs.Count == 0, "print: a page that isn't there - said, and nothing prints");
            c.PrintOption(o => { o.Pages = ""; o.Copies = 3; o.Grey = true; });
            Ok(c.PrintNow() == null && po.Jobs.Count == 1 && po.Jobs[0].Printer == Demo.HpCopy && po.Jobs[0].Sequence.SequenceEqual(new[] { 0, 1, 0, 1, 0, 1 }) && po.Jobs[0].Grey && po.Jobs[0].Name == "Boarding pass.pdf" && po.Drawn == 2, "print: 3 copies in greyscale = 6 sheets, collated; every sheet could be drawn");
            Ok(c.Print.Message.Contains("6 sheets sent") && !c.Busy, "print: says it's sent");
            var rec = c.PrintHist.Items.Last();
            Ok(rec.Document == "Boarding pass.pdf" && rec.Pages == 6 && rec.Copies == 3 && rec.Source == "Hallow Printer" && rec.Printer == Demo.HpCopy, "print history: the job is written down (what, where, how many)");
            // two-sided by hand
            c.PrintOption(o => { o.Copies = 1; o.TwoSided = true; o.Grey = false; });
            c.UseDoc(Demo.Photos()); c.PrintOption(o => o.PerSheet = 1);
            Ok(c.PrintNow() == null && po.Jobs.Last().Sequence.SequenceEqual(new[] { 0, 2 }) && c.Print.Backs != null && c.Print.Backs.SequenceEqual(new[] { -1, 1 }), "two-sided by hand: the fronts print first; the backs wait (a blank first for the third picture)");
            Ok(c.PrintBacks() == null && po.Jobs.Last().Sequence.SequenceEqual(new[] { -1, 1 }) && c.Print.Backs == null && c.Print.Message.Contains("backs"), "two-sided by hand: then the backs");
            Ok(c.PrintBacks() != null, "two-sided by hand: no backs twice");
            // a big job asks first
            c.UseDoc(Demo.Letter()); c.PrintOption(o => { o.TwoSided = false; o.Copies = 10; o.Pages = "1-2,1-2,1-2"; });
            var n = po.Jobs.Count; Ask.Answer = a => false;
            Ok(c.PrintNow() == "declined" && po.Jobs.Count == n, "print: 60 sheets asks first (\"Not now\" prints nothing)"); Ask.Answer = null;
            // Windows says no
            c.PrintOption(o => { o.Copies = 1; o.Pages = ""; }); po.Answer = "Windows didn't take the print job: offline";
            Ok(c.PrintNow() == null && c.Print.Error != null && c.Print.Error.Contains("didn't take") && !c.Busy, "print: Windows saying no is shown, nothing claimed"); po.Answer = null;
            // a printer that's gone
            c.Print.Printer = "Nowhere"; Ok(c.PrintNow() != null && c.Print.Error.Contains("Choose a printer"), "print: no printer chosen = said");
            // opening files from the window (drop or Print...)
            var folder = Path.Combine(Dir, "ToPrint"); var pdfFile = Path.Combine(folder, "Letter.pdf");
            var d = Demo.Make(false); d.Apply(d.Read()); d.OpenForPrint(new[] { pdfFile });
            Ok(d.Print.Doc != null && d.Print.Doc.Count == 2 && !d.Print.Loading, "drop: a PDF dropped on the window opens on the Print page");
            d.OpenForPrint(new[] { Path.Combine(folder, "notes.txt") });
            Ok(d.Print.Error != null && d.Print.Error.Contains("isn't a PDF"), "drop: something else is refused with a sentence");
            var code = string.Join("\n", Directory.GetFiles(SrcDir(), "*.cs").Select(File.ReadAllText));
            Ok(code.Contains("if (Paths.TestMode || Snap.On) return \"Test mode never prints.\";") && Regex.Matches(code, @"new RealPrintOut\(\)").Count == 1, "print: only the real app ever makes the real print path");
        }

        // ================================================================ Tidy up printers
        static void TidyUp11()
        {
            FakePrinterSystem sys; FakeElevator el; var asked = new List<AskSpec>();
            var c = DemoController(true, out sys, out el);
            // a second duplicate: the Brother twice
            sys.List.Add(new PrinterInfo { Name = Demo.Brother + " (Copy 1)", Driver = "Brother HL-L2350DW series", PortName = "WSD-0000-brother", Status = 7, ExtStatus = 7, ErrorState = 9 });
            c.Apply(c.Read()); sys.Calls.Clear();
            Ok(c.R.Dups.Count == 2, "tidy: two printers with duplicates");
            Ask.Answer = s => { asked.Add(s); return false; };
            Ok(c.TidyUp() == "declined" && asked.Count == 1 && asked[0].Tone == AskTone.Danger && sys.Calls.Count(x => x != "list") == 0, "tidy: asks first (red); \"Keep them all\" changes nothing");
            var t = asked[0].Text;
            Ok(t.Contains("Remove  \"" + Demo.Hp + "\"") && t.Contains("Remove  \"" + Demo.Brother + " (Copy 1)\"") && t.Contains("Keep  \"" + Demo.HpCopy + "\"") && t.Contains("Keep  \"" + Demo.Brother + "\"") && t.Contains("drivers, ports and the printers themselves aren't touched"), "tidy: the dialog lists every queue that goes and the one that stays, per printer");
            Ok(asked[0].Title.Contains("2 duplicates"), "tidy: the title says how many go");
            List<string> renamed; var steps = Tidy.Steps(c.R.Dups, out renamed);
            var keeps = c.R.Dups.Select(g => g.Keep.Name).ToList();
            Ok(steps.Where(s => s.Kind == "remove").All(s => !keeps.Contains(s.Printer)) && steps.All(s => s.Kind == "remove" || s.Kind == "rename") && steps.Last().Kind == "rename", "tidy: the plan never removes a queue it keeps; renames come last");
            asked.Clear(); Ask.Answer = s => { asked.Add(s); return true; };
            sys.Answer = call => call.StartsWith("remove") && el.Prompts == 0 ? Printers.AdminNeeded : null;
            Ok(c.TidyUp() == null, "tidy: accepted");
            var changes = sys.Calls.Where(x => x != "list").ToList();
            Ok(changes.Contains("remove " + Demo.Hp) && changes.Contains("remove " + Demo.Brother + " (Copy 1)") && changes.Contains("rename " + Demo.HpCopy + " -> " + Demo.Hp) && el.Prompts == 1, "tidy: both duplicates removed with one admin prompt; the kept copy gets its plain name back");
            Ok(!changes.Any(x => x == "remove " + Demo.HpCopy || x == "remove " + Demo.Brother || x.Contains("Microsoft") || x.Contains("OneNote")), "tidy: the working queues and the other printers are never removed");
            Ok(c.R.Dups.Count == 0 && c.Message.StartsWith("Tidied up - 2 duplicates removed"), "tidy: afterwards no duplicates, and it says so");
            Ok(c.TidyUp() == "nothing to tidy", "tidy: nothing left to tidy");
            c = DemoController(false, out sys, out el); Ok(c.TidyUp() == "nothing to tidy" && sys.Calls.Count(x => x != "list") == 0, "tidy: no duplicates = nothing asked, nothing changed");
            c = DemoController(true, out sys, out el); el.Decline = true; sys.Answer = call => call.StartsWith("remove") ? Printers.AdminNeeded : null; Ask.Answer = s => true;
            c.TidyUp(); Ok(c.Message.Contains("cancelled") && c.R.Dups.Count == 1, "tidy: a cancelled admin prompt is said; the duplicate is still there");
            Ask.Answer = null;
            Ok(new RealPrinterSystem().Remove(Demo.Hp).StartsWith("Test mode"), "tidy: the real spooler is never touched in test mode");
        }

        // ================================================================ print history
        static void PrintHistory11()
        {
            var w = new JobWatch(); var own = new PrintHistoryFile(); var now = Demo.Today;
            var j1 = new JobInfo { Printer = "P", Id = 1, Document = "A.pdf", Pages = 0, StatusMask = 8, Submitted = now.AddMinutes(-3) };
            var j2 = new JobInfo { Printer = "P", Id = 2, Document = "B.docx", Pages = 4, StatusMask = 0, Submitted = now.AddMinutes(-2) };
            Ok(PrintHistory.Observe(w, new[] { j1, j2 }, own, now).Count == 0 && w.Jobs.Count == 2, "history: jobs in the queue are only remembered");
            j1 = new JobInfo { Printer = "P", Id = 1, Document = "A.pdf", Pages = 3, PagesPrinted = 1, StatusMask = 16, Submitted = j1.Submitted };
            var done = PrintHistory.Observe(w, new[] { j1 }, own, now);
            Ok(done.Count == 1 && done[0].Document == "B.docx" && done[0].Pages == 4 && done[0].Outcome == "Printed" && done[0].Source == "queue", "history: a job that left the queue = printed, with its pages");
            done = PrintHistory.Observe(w, new JobInfo[0], own, now);
            Ok(done.Count == 1 && done[0].Pages == 3, "history: the most pages seen counts (the spooler fills it in late)");
            PrintHistory.Observe(w, new[] { new JobInfo { Printer = "P", Id = 3, Document = "C", StatusMask = 4, Submitted = now } }, own, now);
            done = PrintHistory.Observe(w, new JobInfo[0], own, now); Ok(done.Count == 1 && done[0].Outcome == "Cancelled", "history: a job Windows was cancelling = cancelled");
            PrintHistory.Observe(w, new[] { new JobInfo { Printer = "P", Id = 4, Document = "D", StatusMask = 2, Submitted = now } }, own, now);
            done = PrintHistory.Observe(w, new JobInfo[0], own, now); Ok(done.Count == 1 && done[0].Outcome == "Didn't finish", "history: a job in error = didn't finish");
            PrintHistory.Add(own, new PrintRecord { When = InkHistory.Iso(now), Printer = "P", Document = "E.pdf", Pages = 2, Source = "Hallow Printer", Outcome = "Sent" }, now);
            PrintHistory.Observe(w, new[] { new JobInfo { Printer = "P", Id = 5, Document = "E.pdf", Pages = 2, Submitted = now } }, own, now);
            Ok(PrintHistory.Observe(w, new JobInfo[0], own, now.AddMinutes(1)).Count == 0, "history: a job Hallow Printer sent itself isn't written down twice");
            var big = new PrintHistoryFile();
            for (int i = 0; i < PrintHistory.MaxItems + 20; i++) PrintHistory.Add(big, new PrintRecord { When = InkHistory.Iso(now.AddMinutes(-i)), Printer = "P", Document = "x" + i, Pages = 1 }, now);
            PrintHistory.Add(big, new PrintRecord { When = InkHistory.Iso(now.AddDays(-400)), Printer = "P", Document = "old", Pages = 1 }, now);
            Ok(big.Items.Count == PrintHistory.MaxItems && !big.Items.Any(x => x.Document == "old") && big.Items.Last().Document == "x0", "history: at most 1000 jobs, none older than a year, newest last");
            Ok(PrintHistory.PagesSince(own, now.AddDays(-1)) == 2, "history: pages in the last days (cancelled ones don't count)");
            PrintHistory.Save(own); var back = PrintHistory.Load();
            Ok(PrintHistory.FilePath.StartsWith(Dir) && back.Items.Count == 1 && back.Items[0].Document == "E.pdf", "history: saved in Hallow Printer's own folder (the test folder here) and read back");
            File.WriteAllText(PrintHistory.FilePath, "[1,2"); Ok(PrintHistory.Load().Items.Count == 0, "history: a broken file = an empty history"); File.Delete(PrintHistory.FilePath);
            // the controller: the queue as it changes, a job cancelled here, status.json, clearing
            var c = Demo.Make(true); c.Apply(c.Read());
            Ok(c.Watch.Jobs.Count == 3 && c.PrintHist.Items.Count == 0, "history: the made-up queue's 3 jobs are being watched");
            var sys = (FakePrinterSystem)c.W.Sys; sys.JobList.RemoveAll(j => j.Id == 12); Ask.Answer = a => true; c.CancelJob(c.R.Jobs.First(j => j.Id == 13)); Ask.Answer = null;
            c.ObserveJobs(sys.Jobs());
            Ok(c.PrintHist.Items.Count == 2 && c.PrintHist.Items.Any(x => x.Document == "Boarding pass.pdf" && x.Outcome == "Printed" && x.Pages == 2) && c.PrintHist.Items.Any(x => x.Document == "Lemon cake recipe.docx" && x.Outcome == "Cancelled"), "history: printed and cancelled jobs, from the queue");
            var js = c.StatusJson();
            Ok(js.Contains("\"printHistory\":2") && js.Contains("\"pagesThisWeek\":2") && !js.Contains("Boarding") && !js.Contains("Lemon"), "status.json: the history as counts - never a document name");
            c.S.KeepPrintHistory = false; sys.JobList.Clear(); c.ObserveJobs(sys.Jobs());
            Ok(c.PrintHist.Items.Count == 2, "history: switched off = nothing more written");
            Ask.Answer = a => false; c.ClearPrintHistory(); Ok(c.PrintHist.Items.Count == 2, "history: Clear asks first; \"Keep it\" keeps it");
            Ask.Answer = a => true; c.ClearPrintHistory(); Ok(c.PrintHist.Items.Count == 0, "history: Clear clears it"); Ask.Answer = null;
        }

        // ================================================================ WS-Discovery
        static void Wsd11()
        {
            var id = Guid.NewGuid(); var probe = Wsd.ProbeXml(id);
            Ok(probe.Contains("<wsd:Probe>") && probe.Contains("wprt:PrintDeviceType") && probe.Contains("urn:uuid:" + id.ToString("D")) && probe.Contains("/discovery/Probe<") && !probe.Contains("Hello"), "WS-Discovery: a Probe for printers (never a Hello - it doesn't announce itself)");
            var m = Wsd.ParseMatches(Demo.WsdMatch(Demo.EpsonWsdUuid, Demo.EpsonIp, 80, "wsdp:Device wprt:PrintDeviceType").Replace("{RELATES}", "urn:uuid:" + id));
            Ok(m.Count == 1 && m[0].Endpoint == "urn:uuid:" + Demo.EpsonWsdUuid && Wsd.IsPrinter(m[0]) && m[0].XAddrs.Count == 1 && m[0].RelatesTo.EndsWith(id.ToString("D")), "WS-Discovery: ProbeMatches - endpoint, types, address");
            Ok(Wsd.ParseMatches("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><x>&e;</x>").Count == 0 && Wsd.ParseMatches("<broken").Count == 0, "WS-Discovery: XML with a DOCTYPE or broken XML = nothing (no file is read)");
            Ok(Wsd.Uuid("urn:uuid:" + Demo.EpsonWsdUuid.ToUpperInvariant()) == Demo.EpsonWsdUuid && Wsd.Uuid("http://x") == null, "WS-Discovery: the UUID from the endpoint");
            var far = new WsdDevice(); far.XAddrs.Add("http://203.0.113.9:80/x"); far.XAddrs.Add("http://192.168.1.9/y");
            var only = new WsdDevice(); only.XAddrs.Add("http://203.0.113.9/x");
            Ok(Wsd.HomeAddr(far).Host == "192.168.1.9" && Wsd.HomeAddr(only) == null, "WS-Discovery: only a home-network address is used; an internet address never");
            var f = new Found(); Wsd.ParseMetadata(Demo.WsdMeta(Demo.EpsonIp), f);
            Ok(f.Model == "EPSON ET-2850 Series" && f.Instance == "EPSON ET-2850 Series" && f.AdminUrl == "http://" + Demo.EpsonIp + ":80/PRESENTATION/BONJOUR", "WS-Discovery: the model, name and its own page (at home) from its metadata");
            var g = new Found(); Wsd.ParseMetadata(Demo.MetaXml("HP", "DeskJet 4100 series", "HP x", "http://evil.example/"), g);
            Ok(g.Model == "HP DeskJet 4100 series" && g.AdminUrl == null, "WS-Discovery: a page outside the home network is ignored");
            // the made-up network: HP (also on mDNS) and an Epson that only speaks WSD
            var c = Demo.Make(true); c.BrowseMs = 300; c.Apply(c.Read());
            var ep = c.R.Network.FirstOrDefault(x => x.Ip == Demo.EpsonIp); var hp = c.R.Network.FirstOrDefault(x => x.Ip == Demo.HpIp);
            Ok(ep != null && ep.Model == "EPSON ET-2850 Series" && ep.Via.SequenceEqual(new[] { "WS-Discovery" }) && ep.Prints && c.R.NotInWindows.Contains(ep), "WS-Discovery: a printer only it finds is listed (on the network, not in Windows)");
            Ok(hp != null && hp.Via.Contains("mDNS") && hp.Via.Contains("WS-Discovery") && c.R.Network.Count(x => x.Ip == Demo.HpIp) == 1, "WS-Discovery: a printer both find is listed once");
            Ok(c.StatusJson().Contains("\"wsdDevices\":2") && c.R.Network.Count == 4, "WS-Discovery: counted in status.json");
            var wsd = (FakeWsd)c.W.Wsd; wsd.Answers = wsd.Answers.Select(a => a.Replace("{RELATES}", "urn:uuid:" + Guid.NewGuid())).ToList();
            Ok(Wsd.Browse(wsd, c.W.Net, 100).Count == 0, "WS-Discovery: answers to someone else's probe are ignored");
            var d = Demo.Make(true); d.S.UseWsd = false; d.Apply(d.Read());
            Ok(((FakeWsd)d.W.Wsd).Asked == 0 && !d.R.Network.Any(x => x.Ip == Demo.EpsonIp), "WS-Discovery: switched off in Settings = not asked");
            // the real one: a fake WSD printer on 127.0.0.1 (UDP for the probe, HTTP for its metadata)
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_WSD", null);
            Ok(new RealWsd().Probe(probe, 200).Count == 0, "WS-Discovery: test mode - no multicast probe on the real network");
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_WSD", "192.168.1.5:3702");
            Ok(new RealWsd().Probe(probe, 200).Count == 0, "WS-Discovery: test mode - the stand-in must be on this PC");
            string got = null;
            using (var http = new StandIn(q => { got = Encoding.UTF8.GetString(q.Body); return q.Method == "POST" ? new Resp { Body = Encoding.UTF8.GetBytes(Demo.MetaXml("Canon", "TS5300 series", "Canon TS5300 series", null)), ContentType = "application/soap+xml" } : null; }))
            using (var udp = new UdpStandIn(req =>
            {
                var x = Encoding.UTF8.GetString(req); var rel = Regex.Match(x, "<wsa:MessageID>([^<]+)</wsa:MessageID>").Groups[1].Value;
                return Encoding.UTF8.GetBytes(Demo.WsdMatch("0b0e0c0a-0000-4000-8000-000000005300", "127.0.0.1", http.Port, "wsdp:Device wprt:PrintDeviceType").Replace("{RELATES}", rel));
            }))
            {
                Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_WSD", "127.0.0.1:" + udp.Port);
                var found = Wsd.Browse(new RealWsd(), new RealNet(), 600);
                Ok(found.Count == 1 && found[0].Model == "Canon TS5300 series" && found[0].Ip == "127.0.0.1" && found[0].Ports["_wsd"] == http.Port && found[0].Uuid == "0b0e0c0a-0000-4000-8000-000000005300", "WS-Discovery over UDP + HTTP: probe -> ProbeMatch -> Get -> name and model (the fake printer on 127.0.0.1)");
                Ok(got != null && got.Contains("transfer/Get") && got.Contains("urn:uuid:0b0e0c0a"), "WS-Discovery: the metadata request is a WS-Transfer Get to that printer");
                Ok(udp.Seen.Count >= 1 && udp.Seen.Count <= 2, "WS-Discovery: the probe is sent at most twice");
            }
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_WSD", null);
        }

        // ================================================================ the window
        static void Ui11()
        {
            Ask.Answer = a => false; bool ok = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                foreach (var state in new[] { "print-empty", "print-pdf", "print-photos", "print-backs", "print-error", "scan-feeder", "scan-edit", "ink", "queue", "settings" })
                {
                    try
                    {
                        var c = Demo.Make(true); Demo.SeedInk(c.InkHist, Demo.Today); Demo.SeedHistory(c.PrintHist, Demo.Today); c.Apply(c.Read());
                        var w = new MainWindow(c); c.Win = w; var page = state.Split('-')[0];
                        if (state == "print-pdf") c.UseDoc(Demo.Letter());
                        if (state == "print-photos") { c.UseDoc(Demo.Photos()); c.PrintOption(o => o.PerSheet = 4); }
                        if (state == "print-backs") { c.UseDoc(Demo.Letter()); c.PrintOption(o => o.TwoSided = true); c.PrintNow(); }
                        if (state == "print-error") c.Print.Error = "Something";
                        if (state.StartsWith("scan")) { ((DemoNet)c.W.Net).FeederCaps = true; c.S.ScanSource = "feeder"; w.Go("scan"); c.StartScan(); if (state == "scan-edit") c.OpenEditor(1); }
                        w.Go(page); w.Content.ToString();
                        if (state == "print-backs" && c.Print.Backs == null) { ok = false; where = state + ": no backs"; }
                        w.ClosingForQuit = true; w.Close();
                    }
                    catch (Exception e) { ok = false; where = state + "/" + light + ": " + e.Message; }
                }
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
            Ok(ok, "1.1 pages build in light and dark: Print (empty, PDF, photos, the backs), the feeder, the crop editor, ink forecasts, history, settings" + (where != null ? " - " + where : ""));
            var cc = Demo.Make(true); cc.Apply(cc.Read()); var ww = new MainWindow(cc); cc.Win = ww;
            Ok(ww.AllowDrop, "the window takes dropped files");
            Ok(cc.Command("open print") == "ok" && ww.Page == "print" && cc.MenuItems().Any(i => ((Dictionary<string, object>)i)["id"].ToString() == "print"), "pipe: open print, and a \"Print a file\" menu item");
            // the scan cards' buttons are named for screen readers
            ((DemoNet)cc.W.Net).FeederCaps = true; cc.S.ScanSource = "feeder"; ww.Go("scan"); cc.StartScan(); ww.Go("scan");
            var names = new List<string>(); Walk(ww.Content as DependencyObject, names);
            Ok(names.Any(n => n.StartsWith("Move later (page 1)")) && names.Any(n => n.StartsWith("Turn right (page 2)")) && names.Any(n => n.StartsWith("Crop (page 3)")) && names.Contains("From"), "scan: every page button has a name a screen reader says (Move later, Turn right, Crop ...)");
            ww.ClosingForQuit = true; ww.Close();
            foreach (var l in new[] { "Move earlier", "Move later", "Turn right", "Turn left", "Crop", "Print", "Print the backs", "Tidy up printers", "Done" })
                if (Icons.ForLabel(l) == null || !Icons.Has(Icons.ForLabel(l))) { Ok(false, "icon for \"" + l + "\""); return; }
            Ok(true, "every new button has its icon");
            Ask.Answer = null;
        }
        static void Walk(DependencyObject d, List<string> names)
        {
            if (d == null) return;
            var n = System.Windows.Automation.AutomationProperties.GetName(d); if (!string.IsNullOrEmpty(n)) names.Add(n);
            foreach (var ch in LogicalTreeHelper.GetChildren(d)) { var dd = ch as DependencyObject; if (dd != null) Walk(dd, names); }
        }
    }
}
