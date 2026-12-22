// Hallow Printer 1.1 - ink history: each look at the printers (read only) keeps the level of every cartridge with the time, in
// %APPDATA%\HallowPrinter\ink-history.json - on this PC only, never sent anywhere, never in status.json. From that:
//   * how fast each cartridge goes (a straight line through the levels since it was put in: "about 4% a week")
//   * "runs out around <date>" (only when there's enough to go on: two weeks' worth isn't needed, but at least two days and a drop)
//   * a new cartridge is noticed (the level jumps up by 15 points or more) and the count starts again
//   * "Buy soon": a quiet reminder when a cartridge is expected to run out within your reminder time (14 days by default) - one
//     tray notice per cartridge, never during a game. No shop, no links, no brand pushed: just which cartridge and when.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace HallowPrinter
{
    public class InkSample { public string T; public int P; }   // when (ISO 8601, local) and the level in percent
    public class InkTrack
    {
        public string Printer, Supply, Changed;                  // Changed: when a new cartridge was noticed (ISO), or null
        public List<InkSample> Samples = new List<InkSample>();
    }
    public class InkHistoryFile { public int Version = 1; public List<InkTrack> Tracks = new List<InkTrack>(); }

    public class InkForecast
    {
        public double PerDay;            // points a day (> 0), 0 = not enough to go on yet
        public DateTime? RunsOut;        // estimated, at the current pace
        public DateTime? Changed;        // a new cartridge was noticed then
        public int Days;                 // how many days of history the estimate is made from
        public bool BuySoon;
        public string Pace
        {
            get
            {
                if (PerDay <= 0) return null;
                var week = PerDay * 7;
                if (week >= 1) return "about " + Math.Round(week).ToString(CultureInfo.InvariantCulture) + "% a week";
                return "about " + Math.Max(1, Math.Round(PerDay * 30)).ToString(CultureInfo.InvariantCulture) + "% a month";
            }
        }
    }

    public static class InkHistory
    {
        public const int MaxSamples = 400, KeepDays = 400, RefillJump = 15;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static string FilePath { get { return Path.Combine(Paths.Dir, "ink-history.json"); } }
        public static string Iso(DateTime t) { return t.ToString("yyyy-MM-ddTHH:mm:ss", Inv); }
        public static DateTime? Parse(string s) { DateTime d; return DateTime.TryParseExact(s ?? "", "yyyy-MM-ddTHH:mm:ss", Inv, DateTimeStyles.None, out d) ? d : (DateTime?)null; }

        public static InkHistoryFile Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var f = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<InkHistoryFile>(File.ReadAllText(FilePath));
                    if (f != null && f.Tracks != null) { f.Tracks.RemoveAll(t => t == null || t.Printer == null || t.Supply == null); foreach (var t in f.Tracks) if (t.Samples == null) t.Samples = new List<InkSample>(); return f; }
                }
            }
            catch { }
            return new InkHistoryFile();
        }
        public static void Save(InkHistoryFile f)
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
        public static InkTrack Find(InkHistoryFile f, string printer, string supply)
        {
            return f.Tracks.FirstOrDefault(t => string.Equals(t.Printer, printer, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Supply, supply, StringComparison.OrdinalIgnoreCase));
        }
        // the printer's key in the history: what stays the same when Windows' queue is renamed or added twice
        public static string Key(string printerName, DeviceReport r)
        {
            if (r != null && !string.IsNullOrEmpty(r.Uuid)) return "uuid:" + r.Uuid.ToLowerInvariant();
            return Alerts.Short(printerName);
        }

        // one look's levels. A sample is kept when the level changed, or at most every 6 hours while it stays the same (so the
        // history knows the cartridge sat unused). Returns true when something was added.
        public static bool Record(InkHistoryFile f, string printer, IEnumerable<Supply> supplies, DateTime now)
        {
            bool added = false;
            foreach (var s in supplies)
            {
                if (s == null || !s.Known || string.IsNullOrEmpty(s.Name)) continue;
                var t = Find(f, printer, s.Name);
                if (t == null) { t = new InkTrack { Printer = printer, Supply = s.Name }; f.Tracks.Add(t); }
                var last = t.Samples.LastOrDefault(); var lastT = last == null ? null : Parse(last.T);
                if (last != null && lastT.HasValue && now < lastT.Value) continue;   // the clock went back - keep what's there
                if (last != null && last.P == s.Percent && lastT.HasValue && (now - lastT.Value).TotalHours < 6) continue;
                if (last != null && s.Percent - last.P >= RefillJump) t.Changed = Iso(now);   // a new (or refilled) cartridge
                t.Samples.Add(new InkSample { T = Iso(now), P = Math.Max(0, Math.Min(100, s.Percent)) });
                added = true;
            }
            foreach (var t in f.Tracks)
            {
                t.Samples.RemoveAll(x => { var d = Parse(x.T); return !d.HasValue || (now - d.Value).TotalDays > KeepDays; });
                if (t.Samples.Count > MaxSamples) t.Samples.RemoveRange(0, t.Samples.Count - MaxSamples);
            }
            f.Tracks.RemoveAll(t => t.Samples.Count == 0);
            return added;
        }

        // the pace and the date it runs out at that pace, from the samples since the cartridge went in
        public static InkForecast Forecast(InkTrack t, DateTime now, int buyDays, int lowPercent)
        {
            var fc = new InkForecast();
            if (t == null || t.Samples.Count == 0) return fc;
            fc.Changed = Parse(t.Changed);
            // only the current cartridge: the samples after the last jump up
            var pts = new List<Tuple<double, int>>();
            int start = 0;
            for (int i = 1; i < t.Samples.Count; i++) if (t.Samples[i].P - t.Samples[i - 1].P >= RefillJump) start = i;
            for (int i = start; i < t.Samples.Count; i++) { var d = Parse(t.Samples[i].T); if (d.HasValue) pts.Add(Tuple.Create(d.Value.ToOADate(), t.Samples[i].P)); }
            var lastP = t.Samples[t.Samples.Count - 1].P;
            if (pts.Count >= 2)
            {
                double span = pts[pts.Count - 1].Item1 - pts[0].Item1;
                int drop = pts[0].Item2 - pts[pts.Count - 1].Item2;
                fc.Days = (int)Math.Floor(span);
                if (span >= 2 && drop >= 1)
                {
                    // least squares: level = a + b * day
                    double n = pts.Count, sx = pts.Sum(p => p.Item1), sy = pts.Sum(p => (double)p.Item2), sxx = pts.Sum(p => p.Item1 * p.Item1), sxy = pts.Sum(p => p.Item1 * p.Item2);
                    double den = n * sxx - sx * sx;
                    double b = Math.Abs(den) < 1e-9 ? -drop / span : (n * sxy - sx * sy) / den;
                    if (b < 0)
                    {
                        fc.PerDay = -b;
                        var lastDay = DateTime.FromOADate(pts[pts.Count - 1].Item1);
                        var daysLeft = lastP / fc.PerDay;
                        if (daysLeft < 3650) fc.RunsOut = lastDay.AddDays(daysLeft).Date;
                    }
                }
            }
            bool low = lastP <= Math.Max(lowPercent, 0);
            fc.BuySoon = low || fc.RunsOut.HasValue && fc.RunsOut.Value <= now.Date.AddDays(Math.Max(1, buyDays));
            return fc;
        }
        // "runs out around 18 Dec" (this year) / "around 3 Feb 2027"
        public static string Around(DateTime d, DateTime now)
        {
            if (d.Date <= now.Date) return "any day now";
            return "around " + d.ToString(d.Year == now.Year ? "d MMM" : "d MMM yyyy", Inv);
        }
    }

    public partial class Controller
    {
        public InkHistoryFile InkHist;
        // the forecast for one cartridge of one Windows printer (null = no history yet)
        public InkForecast InkFor(string printerName, DeviceReport r, Supply s)
        {
            if (InkHist == null || s == null) return null;
            var t = InkHistory.Find(InkHist, InkHistory.Key(printerName, r), s.Name);
            return t == null ? null : InkHistory.Forecast(t, Now(), S.BuyDays, S.LowInkPercent);
        }
        public InkTrack InkTrackFor(string printerName, DeviceReport r, Supply s)
        {
            return InkHist == null || s == null ? null : InkHistory.Find(InkHist, InkHistory.Key(printerName, r), s.Name);
        }
        // after a look: the levels go into the history (each printer once, even when Windows has it twice)
        void RecordInk(Reading r)
        {
            if (InkHist == null || !S.KeepInkHistory) return;
            bool any = false; var done = new HashSet<DeviceReport>();
            foreach (var p in r.Real)
            {
                DeviceReport rep; if (!r.Reports.TryGetValue(p.Name, out rep) || rep == null || !rep.Ok || done.Contains(rep)) continue;
                done.Add(rep);
                if (InkHistory.Record(InkHist, InkHistory.Key(p.Name, rep), rep.Supplies, Now())) any = true;
            }
            if (any && !SnapMode) InkHistory.Save(InkHist);
        }
        // the "Buy soon" reminders: cartridges expected to run out within the reminder time that aren't low yet (low has its own notice)
        public List<Alert> BuyAlerts(Reading r)
        {
            var l = new List<Alert>(); if (InkHist == null) return l;
            var done = new HashSet<DeviceReport>();
            foreach (var p in r.Real)
            {
                DeviceReport rep; if (!r.Reports.TryGetValue(p.Name, out rep) || rep == null || !rep.Ok || done.Contains(rep)) continue;
                if (r.Dups.Any(g => g.Extra.Contains(p))) continue;
                done.Add(rep);
                foreach (var s in rep.Supplies)
                {
                    if (s.Low(S.LowInkPercent)) continue;
                    var f = InkFor(p.Name, rep, s);
                    if (f == null || !f.BuySoon || !f.RunsOut.HasValue) continue;
                    l.Add(new Alert { Key = "buy:" + InkHistory.Key(p.Name, rep) + ":" + s.Name + ":" + InkHistory.Iso(f.Changed ?? DateTime.MinValue), Kind = "buy", Printer = p.Name,
                        Text = Alerts.Short(p.Name) + ": buy a new " + s.Name + " soon - at this pace it runs out " + InkHistory.Around(f.RunsOut.Value, Now()) + "." });
                }
            }
            return l;
        }
        public void ClearInkHistory()
        {
            if (!Ask.Confirm(Win, "Forget the ink history?", "The levels and page counts Hallow Printer kept for every printer are removed from this PC, so the \"runs out around\" dates, the pages chart and pages per cartridge start again from the next look. Your printers aren't changed.", "Forget it", "Keep it", AskTone.Danger)) return;
            InkHist = new InkHistoryFile(); if (!SnapMode) InkHistory.Save(InkHist);
            PageHist = new PageHistoryFile(); if (!SnapMode) PageHistory.Save(PageHist);   // 1.5: the page counters go with it
            Say("The ink history is cleared.");
        }
    }
}
