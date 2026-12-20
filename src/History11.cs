// Hallow Printer 1.1 - print history: what printed, when, on which printer and how many pages. Kept on this PC only, in
// %APPDATA%\HallowPrinter\print-history.json (the last 1000 jobs, at most a year) - never sent anywhere, never in status.json or
// the family pipe (they only get counts). Settings can switch it off or clear it.
//   * jobs printed from Hallow Printer are written down when they're sent (exact sheets and copies)
//   * jobs from any other app are noticed while they wait in Windows' queue (a quiet read of the queue every 20 seconds while
//     Hallow Printer runs - read only); when a job leaves the queue it's written down as printed, or cancelled when Windows
//     was cancelling it. A job that prints faster than the queue is read can be missed - the page says so.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace HallowPrinter
{
    public class PrintRecord
    {
        public string When, Printer, Document, Source, Outcome;   // Source: "Hallow Printer" | "queue"; Outcome: "Printed", "Sent", "Cancelled", "Didn't finish"
        public int Pages, Copies = 1;
    }
    public class PrintHistoryFile { public int Version = 1; public List<PrintRecord> Items = new List<PrintRecord>(); }

    // the jobs seen in the queue (in memory only): printer + id + when it was sent -> the last state seen
    public class JobWatch
    {
        public class Seen { public JobInfo Last; public int MaxPages; public bool CancelledHere; }
        public readonly Dictionary<string, Seen> Jobs = new Dictionary<string, Seen>();
        public static string Key(JobInfo j) { return (j.Printer ?? "") + "#" + j.Id + "@" + (j.Submitted.HasValue ? j.Submitted.Value.Ticks.ToString(CultureInfo.InvariantCulture) : "?"); }
    }

    public static class PrintHistory
    {
        public const int MaxItems = 1000, KeepDays = 366;
        public static string FilePath { get { return Path.Combine(Paths.Dir, "print-history.json"); } }
        public static PrintHistoryFile Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var f = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<PrintHistoryFile>(File.ReadAllText(FilePath));
                    if (f != null && f.Items != null) { f.Items.RemoveAll(x => x == null || InkHistory.Parse(x.When) == null); return f; }
                }
            }
            catch { }
            return new PrintHistoryFile();
        }
        public static void Save(PrintHistoryFile f)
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
        public static void Add(PrintHistoryFile f, PrintRecord r, DateTime now)
        {
            if (f == null || r == null) return;
            r.Document = Trim(r.Document ?? "Untitled", 200); r.Printer = Trim(r.Printer ?? "", 220);
            f.Items.Add(r);
            f.Items.RemoveAll(x => { var d = InkHistory.Parse(x.When); return !d.HasValue || (now - d.Value).TotalDays > KeepDays; });
            f.Items = f.Items.OrderBy(x => x.When, StringComparer.Ordinal).ToList();
            if (f.Items.Count > MaxItems) f.Items.RemoveRange(0, f.Items.Count - MaxItems);
        }
        static string Trim(string s, int n) { return s.Length > n ? s.Substring(0, n) : s; }

        // one read of the queue: what's still there is remembered; what has left is returned as finished jobs. Jobs Hallow Printer
        // sent itself (same printer and name in the last 15 minutes) are left out - they were written down when they were sent.
        public static List<PrintRecord> Observe(JobWatch w, IList<JobInfo> jobs, PrintHistoryFile own, DateTime now)
        {
            var done = new List<PrintRecord>();
            var here = new HashSet<string>();
            foreach (var j in jobs ?? new List<JobInfo>())
            {
                var k = JobWatch.Key(j); here.Add(k);
                JobWatch.Seen s; if (!w.Jobs.TryGetValue(k, out s)) { s = new JobWatch.Seen(); w.Jobs[k] = s; }
                s.Last = j; s.MaxPages = Math.Max(s.MaxPages, Math.Max(j.Pages, j.PagesPrinted));
            }
            foreach (var k in w.Jobs.Keys.Where(x => !here.Contains(x)).ToList())
            {
                var s = w.Jobs[k]; w.Jobs.Remove(k); var j = s.Last;
                if (own != null && own.Items.Any(x => x.Source == "Hallow Printer" && string.Equals(x.Printer, j.Printer, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Document, j.Document, StringComparison.OrdinalIgnoreCase) && InkHistory.Parse(x.When).HasValue && Math.Abs((now - InkHistory.Parse(x.When).Value).TotalMinutes) < 15)) continue;
                var outcome = s.CancelledHere || (j.StatusMask & 4) != 0 ? "Cancelled" : (j.StatusMask & 2) != 0 ? "Didn't finish" : "Printed";
                done.Add(new PrintRecord { When = InkHistory.Iso(j.Submitted ?? now), Printer = j.Printer, Document = string.IsNullOrEmpty(j.Document) ? "Untitled" : j.Document, Pages = s.MaxPages, Copies = 1, Source = "queue", Outcome = outcome });
            }
            return done;
        }
        // "this week: 12 pages in 4 jobs"
        public static int PagesSince(PrintHistoryFile f, DateTime since)
        {
            return f == null ? 0 : f.Items.Where(x => x.Outcome != "Cancelled" && InkHistory.Parse(x.When).HasValue && InkHistory.Parse(x.When).Value >= since).Sum(x => Math.Max(0, x.Pages));
        }
    }

    public partial class Controller
    {
        public PrintHistoryFile PrintHist; public readonly JobWatch Watch = new JobWatch();
        System.Windows.Threading.DispatcherTimer jobTimer; bool jobReading;
        public void RecordPrint(PrintRecord r)
        {
            if (PrintHist == null || !S.KeepPrintHistory) return;
            PrintHistory.Add(PrintHist, r, Now());
            if (!SnapMode) PrintHistory.Save(PrintHist);
        }
        // the queue as it is now -> finished jobs into the history
        public void ObserveJobs(IList<JobInfo> jobs)
        {
            if (PrintHist == null || !S.KeepPrintHistory) return;
            var fin = PrintHistory.Observe(Watch, jobs, PrintHist, Now());
            foreach (var r in fin) PrintHistory.Add(PrintHist, r, Now());
            if (fin.Count > 0) { if (!SnapMode) PrintHistory.Save(PrintHist); Fire(); }
        }
        void StartJobWatch()
        {
            if (SnapMode) return;
            jobTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            jobTimer.Tick += (s, e) =>
            {
                if (jobReading) return; jobReading = true;
                Background(() => { List<JobInfo> j = null; try { j = W.Sys.Jobs(); } catch { } OnUi(() => { jobReading = false; if (j == null) return; if (S.KeepPrintHistory) ObserveJobs(j); QuickCheck(j); }); }, "queue read");   // 1.2: QuickCheck - paper out shows while a job waits
            };
            jobTimer.Start();
        }
        public void ClearPrintHistory()
        {
            if (PrintHist == null || PrintHist.Items.Count == 0) return;
            if (!Ask.Confirm(Win, "Clear the print history?", Fmt.Count(PrintHist.Items.Count, "entry") .Replace("entrys", "entries") + " - what printed, when and how many pages - are removed from this PC. Nothing is printed or cancelled.", "Clear it", "Keep it", AskTone.Danger)) return;
            PrintHist = new PrintHistoryFile(); if (!SnapMode) PrintHistory.Save(PrintHist);
            Say("The print history is cleared.");
        }
    }
}
