// Hallow Printer 1.5 - pages printed over time, and pages per cartridge. Each look at a printer (read only) keeps its page counter
// with the time in %APPDATA%\HallowPrinter\page-history.json - on this PC only, never sent anywhere, never in status.json beyond a
// count. The counter comes from the printer itself:
//   * IPP: printer-impressions-completed (else printer-media-sheets-completed), and printer-impressions-completed-col's monochrome /
//     full-color members when the printer splits them
//   * SNMP: Printer-MIB prtMarkerLifeCount (impressions or sheets)
//   * HP printers that report neither: /DevMgmt/ProductUsageDyn.xml (LEDM, the printer's own page uses it) - TotalImpressions,
//     MonochromeImpressions, ColorImpressions of the print engine. One GET, read only.
// From the readings:
//   * the pages printed per day or week (the differences between readings). A counter that goes down (a reset, a new main board) or
//     jumps by an impossible amount starts again from the new value - it never counts as pages. Pages between two readings that are
//     days apart (the PC was off) are spread evenly over those days, and those bars are drawn lighter.
//   * the cartridge changes (ink history: a level jump of 15+ points) and the cleanings Hallow Printer ran, on the same time line
//   * pages on each cartridge since it went in (black: every page; colour: the colour pages when the printer counts them, else every
//     page), and an estimate of the pages left at the rate it has gone so far: pages per point of ink x the points left. Only with
//     enough history (3 readings over 3 days on the cartridge and a 5-point drop); until then "not enough history yet".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HallowPrinter
{
    public class PageSample { public string T; public long N = -1, Mono = -1, Color = -1; }   // when (ISO, local); every page / black-and-white / colour (-1 = not said)
    public class PageTrack { public string Printer; public List<PageSample> Samples = new List<PageSample>(); }
    public class PageHistoryFile { public int Version = 1; public List<PageTrack> Tracks = new List<PageTrack>(); }

    public enum PageCounter { All, Mono, Color }
    public class PageStep { public DateTime From, To; public long Pages; public bool Reset; }   // between two readings
    public class PageEvent { public DateTime At; public string Kind, Text; }                  // Kind: cartridge | cleaning | reset
    public class PageChart
    {
        public DateTime[] Starts; public double[] Pages; public bool[] Spread;   // per bar: when it starts, pages, made from a gap between readings
        public DateTime Start, End, Now; public DateTime? First; public bool Weekly; public int Days;   // First: the oldest reading
        public int Readings, Total; public bool Enough;
        public readonly List<PageEvent> Events = new List<PageEvent>();
        // the pace over the time the range has readings for (a year chart with four months of history is four months' pace)
        public double PerWeek { get { var a = First.HasValue && First.Value > Start ? First.Value : Start; var b = Now < End && Now > a ? Now : End; return Total * 7.0 / Math.Max(1.0, (b - a).TotalDays); } }
        public bool Partial { get { return First.HasValue && First.Value.Date > Start; } }   // the history starts after the range does
    }
    public class CartridgeCount
    {
        public bool Enough;                  // pages on it are known
        public bool LeftKnown;               // and the pages left can be estimated
        public DateTime Since; public bool SinceChange;   // since the cartridge went in (SinceChange) or since the counting started
        public int Pages, PagesLeft; public double PerWeek; public int WeeksLeft;
        public bool ColourPages;             // counted from the colour pages (else every page)
    }

    public static class PageHistory
    {
        public const int MaxSamples = 2000, KeepDays = 400, MaxJump = 50000, MinReadings = 3, MinDays = 3, MinDrop = 5;
        public static string FilePath { get { return Path.Combine(Paths.Dir, "page-history.json"); } }

        public static PageHistoryFile Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var f = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<PageHistoryFile>(File.ReadAllText(FilePath));
                    if (f != null && f.Tracks != null) { f.Tracks.RemoveAll(t => t == null || t.Printer == null); foreach (var t in f.Tracks) { if (t.Samples == null) t.Samples = new List<PageSample>(); t.Samples.RemoveAll(s => s == null); } return f; }
                }
            }
            catch { }
            return new PageHistoryFile();
        }
        public static void Save(PageHistoryFile f)
        {
            if (PrinterSettings.Frozen || f == null) return;
            try
            {
                Directory.CreateDirectory(Paths.Dir);
                var tmp = FilePath + ".partial";
                File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(f), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
        }
        public static PageTrack Find(PageHistoryFile f, string key)
        {
            return f == null ? null : f.Tracks.FirstOrDefault(t => string.Equals(t.Printer, key, StringComparison.OrdinalIgnoreCase));
        }

        // one look's counters. Kept when they changed, or at most every 6 hours while they stay the same. True when something was added.
        public static bool Record(PageHistoryFile f, string key, long total, long mono, long color, DateTime now)
        {
            if (f == null || string.IsNullOrEmpty(key) || total < 0 && mono < 0 && color < 0) return false;
            var t = Find(f, key);
            if (t == null) { t = new PageTrack { Printer = key }; f.Tracks.Add(t); }
            var last = t.Samples.LastOrDefault(); var lastT = last == null ? null : InkHistory.Parse(last.T);
            bool added = false;
            if (last != null && lastT.HasValue && now < lastT.Value) { }   // the clock went back - keep what's there
            else if (last != null && last.N == total && last.Mono == mono && last.Color == color && lastT.HasValue && (now - lastT.Value).TotalHours < 6) { }
            else { t.Samples.Add(new PageSample { T = InkHistory.Iso(now), N = total, Mono = mono, Color = color }); added = true; }
            foreach (var x in f.Tracks)
            {
                x.Samples.RemoveAll(s => { var d = InkHistory.Parse(s.T); return !d.HasValue || (now - d.Value).TotalDays > KeepDays; });
                if (x.Samples.Count > MaxSamples) x.Samples.RemoveRange(0, x.Samples.Count - MaxSamples);
            }
            f.Tracks.RemoveAll(x => x.Samples.Count == 0);
            return added;
        }

        public static long Value(PageSample s, PageCounter c) { return s == null ? -1 : c == PageCounter.Mono ? s.Mono : c == PageCounter.Color ? s.Color : s.N; }
        public static bool HasColour(PageTrack t) { return t != null && t.Samples.Any(s => s.Color >= 0); }

        // the readings that have that counter, oldest first
        public static List<KeyValuePair<DateTime, long>> Readings(PageTrack t, PageCounter c)
        {
            var l = new List<KeyValuePair<DateTime, long>>(); if (t == null) return l;
            foreach (var s in t.Samples) { var d = InkHistory.Parse(s.T); var v = Value(s, c); if (d.HasValue && v >= 0) l.Add(new KeyValuePair<DateTime, long>(d.Value, v)); }
            return l.OrderBy(x => x.Key).ToList();
        }
        // the differences between readings; a counter that goes down or jumps impossibly far is a reset (0 pages, counting goes on from the new value)
        public static List<PageStep> Steps(PageTrack t, PageCounter c)
        {
            var r = Readings(t, c); var l = new List<PageStep>();
            for (int i = 1; i < r.Count; i++)
            {
                long d = r[i].Value - r[i - 1].Value;
                bool reset = d < 0 || d > MaxJump;
                l.Add(new PageStep { From = r[i - 1].Key, To = r[i].Key, Pages = reset ? 0 : d, Reset = reset });
            }
            return l;
        }
        // pages printed between two times: a step's pages are spread evenly over the time between its two readings
        public static double Between(List<PageStep> steps, DateTime from, DateTime to)
        {
            double sum = 0;
            foreach (var s in steps)
            {
                if (s.Pages <= 0) continue;
                if (s.To <= s.From) { if (s.To > from && s.To <= to) sum += s.Pages; continue; }
                var a = s.From > from ? s.From : from; var b = s.To < to ? s.To : to;
                if (b > a) sum += s.Pages * ((b - a).Ticks / (double)(s.To - s.From).Ticks);
            }
            return sum;
        }

        // every place in the ink history where a cartridge went in (a level jump up)
        public static List<PageEvent> CartridgeChanges(IEnumerable<InkTrack> tracks)
        {
            var l = new List<PageEvent>();
            if (tracks != null)
                foreach (var t in tracks)
                    for (int i = 1; i < t.Samples.Count; i++)
                        if (t.Samples[i].P - t.Samples[i - 1].P >= InkHistory.RefillJump) { var d = InkHistory.Parse(t.Samples[i].T); if (d.HasValue) l.Add(new PageEvent { At = d.Value, Kind = "cartridge", Text = "New " + t.Supply }); }
            return l;
        }

        // the chart: the last `days` days, a bar per day or per week (the last bar ends tonight)
        public static PageChart Chart(PageTrack t, DateTime now, int days, bool weekly, IEnumerable<InkTrack> ink, IEnumerable<CleanMark> cleanings)
        {
            days = Math.Max(7, Math.Min(KeepDays, days));
            var c = new PageChart { Weekly = weekly, Days = days, End = now.Date.AddDays(1), Now = now };
            int n = weekly ? (days + 6) / 7 : days, len = weekly ? 7 : 1;
            c.Start = c.End.AddDays(-n * len);
            c.Starts = new DateTime[n]; c.Pages = new double[n]; c.Spread = new bool[n];
            var steps = Steps(t, PageCounter.All);
            var all = Readings(t, PageCounter.All); c.Readings = all.Count; if (all.Count > 0) c.First = all[0].Key;
            c.Enough = c.Readings >= 2;
            for (int i = 0; i < n; i++)
            {
                var a = c.Start.AddDays(i * len); var b = a.AddDays(len);
                c.Starts[i] = a; c.Pages[i] = Between(steps, a, b);
                c.Spread[i] = steps.Any(s => s.Pages > 0 && (s.To - s.From).TotalDays > 2 && s.From < b && s.To > a);
            }
            c.Total = (int)Math.Round(c.Pages.Sum());
            Func<DateTime, bool> inside = d => d >= c.Start && d < c.End;
            c.Events.AddRange(CartridgeChanges(ink).Where(e => inside(e.At)));
            if (cleanings != null)
                foreach (var m in cleanings) { DateTime d; if (m != null && DateTime.TryParse(m.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && inside(d)) c.Events.Add(new PageEvent { At = d, Kind = "cleaning", Text = m.Deep ? "Deeper clean" : "Cleaned" }); }
            foreach (var s in steps) if (s.Reset && inside(s.To)) c.Events.Add(new PageEvent { At = s.To, Kind = "reset", Text = "Counter started again" });
            c.Events.Sort((x, y) => x.At.CompareTo(y.At));
            return c;
        }
        public static int Bar(PageChart c, DateTime at)
        {
            if (c == null || c.Starts == null || at < c.Start || at >= c.End) return -1;
            return Math.Min(c.Starts.Length - 1, (int)((at - c.Start).TotalDays / (c.Weekly ? 7 : 1)));
        }

        // pages on the cartridge since it went in, and an estimate of the pages left at the rate it has gone
        public static CartridgeCount Cartridge(PageTrack pages, InkTrack ink, bool black, DateTime now)
        {
            var r = new CartridgeCount();
            if (pages == null || ink == null || ink.Samples.Count == 0) return r;
            int start = 0;
            for (int i = 1; i < ink.Samples.Count; i++) if (ink.Samples[i].P - ink.Samples[i - 1].P >= InkHistory.RefillJump) start = i;
            var since = InkHistory.Parse(ink.Samples[start].T); if (!since.HasValue) return r;
            r.Since = since.Value; r.SinceChange = start > 0;
            r.ColourPages = !black && HasColour(pages);
            var counter = r.ColourPages ? PageCounter.Color : PageCounter.All;
            var readings = Readings(pages, counter);
            // the reading just before it went in counts as the starting point; then the ones after
            int after = readings.Count(x => x.Key >= r.Since), before = readings.Any(x => x.Key < r.Since) ? 1 : 0;
            if (after + before < 2) return r;
            var from = before == 1 ? r.Since : readings.First(x => x.Key >= r.Since).Key;
            var steps = Steps(pages, counter);
            r.Pages = (int)Math.Round(Between(steps, r.Since, now.AddSeconds(1)));
            r.Enough = true;
            if (!r.SinceChange) r.Since = from;
            // the rate lately: the last 4 weeks (or as long as there's history)
            var first = readings[0].Key; var span = Math.Min(28.0, (now - first).TotalDays);
            if (span >= 1) r.PerWeek = Between(steps, now.AddDays(-span), now.AddSeconds(1)) * 7 / span;
            int startLevel = ink.Samples[start].P, level = ink.Samples[ink.Samples.Count - 1].P, drop = startLevel - level;
            double onIt = (now - from).TotalDays;
            if (after + before >= MinReadings && onIt >= MinDays && drop >= MinDrop && r.Pages >= 10 && level > 0)
            {
                double left = level * (r.Pages / (double)drop);
                r.PagesLeft = (int)(left >= 100 ? Math.Round(left / 10) * 10 : Math.Round(left / 5) * 5);
                r.LeftKnown = true;
                if (r.PerWeek >= 1) r.WeeksLeft = (int)Math.Ceiling(left / r.PerWeek);
            }
            return r;
        }

        // HP LEDM /DevMgmt/ProductUsageDyn.xml: the print engine's counters (the PrinterSubunit, not the copy or scan parts)
        public const string HpUsagePath = "/DevMgmt/ProductUsageDyn.xml";
        public static bool ParseHpUsage(string xml, out long total, out long mono, out long color)
        {
            total = mono = color = -1;
            if (string.IsNullOrEmpty(xml) || xml.IndexOf("ProductUsageDyn", StringComparison.Ordinal) < 0) return false;
            var sub = Regex.Match(xml, @"<(?:\w+:)?PrinterSubunit\b[^>]*>(.*?)</(?:\w+:)?PrinterSubunit>", RegexOptions.Singleline);
            var part = sub.Success ? sub.Groups[1].Value : xml;
            Func<string, long> num = tag =>
            {
                var m = Regex.Match(part, @"<(?:\w+:)?" + tag + @"\b[^>]*>\s*(\d{1,10})\s*</(?:\w+:)?" + tag + ">");
                long v; return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : -1;
            };
            total = num("TotalImpressions"); mono = num("MonochromeImpressions"); color = num("ColorImpressions");
            if (total < 0 && (mono >= 0 || color >= 0)) total = Math.Max(0, mono) + Math.Max(0, color);
            return total >= 0;
        }
        public static string Count(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
    }

    public partial class Controller
    {
        public PageHistoryFile PageHist;
        // during Read (background): an HP printer whose IPP / SNMP answer had no page counter - ask its own usage page (read only)
        void ReadHpUsage(PrinterInfo p, string addr, DeviceReport rep)
        {
            if (rep == null || !rep.Ok || rep.PagesTotal >= 0 || !LooksHp(p, rep)) return;
            var res = W.Net.Send("GET", HpClean.Base(addr) + PageHistory.HpUsagePath, null, null, IppTimeout);
            long t, m, c;
            if (res.Status == 200 && PageHistory.ParseHpUsage(res.Text, out t, out m, out c)) { rep.PagesTotal = t; rep.PagesMono = m; rep.PagesColor = c; }
        }
        // after a look: the counters go into the page history (each printer once, even when Windows has it twice)
        void RecordPages(Reading r)
        {
            if (PageHist == null || !S.KeepInkHistory) return;
            bool any = false; var done = new HashSet<DeviceReport>();
            foreach (var p in r.Real)
            {
                DeviceReport rep; if (!r.Reports.TryGetValue(p.Name, out rep) || rep == null || !rep.Ok || done.Contains(rep)) continue;
                done.Add(rep);
                if (PageHistory.Record(PageHist, InkHistory.Key(p.Name, rep), rep.PagesTotal, rep.PagesMono, rep.PagesColor, Now())) any = true;
            }
            if (any && !SnapMode) PageHistory.Save(PageHist);
        }
        public PageTrack PageTrackFor(string printer, DeviceReport rep) { return PageHistory.Find(PageHist, InkHistory.Key(printer, rep)); }
        // the cleanings of this printer under any of its Windows queues
        public List<CleanMark> CleaningsOf(string printer, DeviceReport rep)
        {
            var key = InkHistory.Key(printer, rep);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { printer };
            foreach (var kv in R.Reports) if (kv.Value != null && InkHistory.Key(kv.Key, kv.Value) == key) names.Add(kv.Key);
            return (S.Cleanings ?? new List<CleanMark>()).Where(m => m != null && names.Contains(m.Printer)).ToList();
        }
        public PageChart PageChartFor(string printer, DeviceReport rep, int days, bool weekly)
        {
            var t = PageTrackFor(printer, rep); if (t == null) return null;
            var key = InkHistory.Key(printer, rep);
            var ink = InkHist == null ? new List<InkTrack>() : InkHist.Tracks.Where(x => string.Equals(x.Printer, key, StringComparison.OrdinalIgnoreCase)).ToList();
            return PageHistory.Chart(t, Now(), days, weekly, ink, CleaningsOf(printer, rep));
        }
        public CartridgeCount CartridgeFor(string printer, DeviceReport rep, Supply s)
        {
            var t = PageTrackFor(printer, rep); if (t == null || s == null) return null;
            return PageHistory.Cartridge(t, InkTrackFor(printer, rep, s), IsBlack(s), Now());
        }
        // status.json: pages in the last 30 days, all printers (a count only)
        public int PagesLast30()
        {
            if (PageHist == null) return 0; double sum = 0; var now = Now();
            foreach (var t in PageHist.Tracks) sum += PageHistory.Between(PageHistory.Steps(t, PageCounter.All), now.AddDays(-30), now.AddSeconds(1));
            return (int)Math.Round(sum);
        }
    }
}
