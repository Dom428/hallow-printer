// Hallow Printer 1.2 - two things the printer's own app does:
//   * Clean print head (and Deeper clean) for HP printers that offer it over the network: the printer lists the internal jobs it
//     takes at /DevMgmt/InternalPrintCap.xml (HP's LEDM, the same thing the printer's own page uses - no sign-in, no HP account);
//     Hallow Printer only offers cleaningPage / cleaningPageLevel2 when the printer lists them. The job is a POST of
//     <ipdyn:JobType> to the printer's JobUrl; the printer answers with the job's address (Location) and reports its j:JobState
//     there (Processing -> Completed, or Canceled / Aborted / ProcessingError). It always asks first, and not while the printer
//     is out of paper - a cleaning ends by printing a test page.
//   * Paper out sooner: while something waits in Windows' print queue, the printers with jobs are asked again every 20 seconds
//     (IPP / SNMP only, no network search), so "out of paper" or a jam shows within moments instead of at the next 30-minute look.
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HallowPrinter
{
    public static class HpClean
    {
        public const string Normal = "cleaningPage", Deep = "cleaningPageLevel2", Report = "pqDiagnosticsPage";   // 1.3: the print quality report
        public const string CapPath = "/DevMgmt/InternalPrintCap.xml", DefaultJobPath = "/DevMgmt/InternalPrintDyn.xml";
        public const string DynNs = "http://www.hp.com/schemas/imaging/con/ledm/internalprintdyn/2008/03/21";

        public sealed class Caps { public readonly List<string> Jobs = new List<string>(); public string JobPath = DefaultJobPath; public bool Has(string t) { return Jobs.Contains(t); } }

        public static string Base(string host) { return "http://" + Net.HostForUrl(host); }
        // what the printer lists (null = not an HP LEDM printer, or it didn't answer)
        public static Caps Parse(string xml)
        {
            if (string.IsNullOrEmpty(xml) || xml.IndexOf("InternalPrintCap", StringComparison.Ordinal) < 0) return null;
            var c = new Caps();
            foreach (Match m in Regex.Matches(xml, @"<(?:\w+:)?JobType>\s*([A-Za-z0-9]+)\s*</(?:\w+:)?JobType>")) if (!c.Jobs.Contains(m.Groups[1].Value)) c.Jobs.Add(m.Groups[1].Value);
            var u = Regex.Match(xml, @"<(?:\w+:)?JobUrl>\s*(/[^<\s]*)\s*</(?:\w+:)?JobUrl>");
            if (u.Success && u.Groups[1].Value.StartsWith("/") && !u.Groups[1].Value.StartsWith("//")) c.JobPath = u.Groups[1].Value;
            return c;
        }
        public static Caps Ask(INet net, string host, int timeoutMs)
        {
            var r = net.Send("GET", Base(host) + CapPath, null, null, timeoutMs);
            return r.Status == 200 ? Parse(r.Text) : null;
        }
        public static byte[] Body(string jobType)
        {
            return Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?><ipdyn:InternalPrintDyn xmlns:ipdyn=\"" + DynNs + "\" xmlns:dd=\"http://www.hp.com/schemas/imaging/con/dictionaries/1.0/\"><ipdyn:JobType>" + jobType + "</ipdyn:JobType></ipdyn:InternalPrintDyn>");
        }
        // starts it; null error = started (jobUrl = where its state is, or null when the printer didn't say)
        public static string Start(INet net, string host, Caps caps, string jobType, int timeoutMs, out string jobUrl)
        {
            jobUrl = null;
            if (caps == null || !caps.Has(jobType)) return "This printer doesn't offer that cleaning over the network.";
            var res = net.Send("POST", Base(host) + caps.JobPath, "text/xml", Body(jobType), timeoutMs);
            if (res.Status >= 300 && res.Status < 400 || res.Status == 403)   // some printers only take changes over https
                res = net.Send("POST", "https://" + Net.HostForUrl(host) + caps.JobPath, "text/xml", Body(jobType), timeoutMs);
            if (res.Status == 401 || res.Status == 403) return "The printer wants its admin sign-in for this - use the printer's own page (Tools > Print Quality Toolbox).";
            if (res.Status < 0) return res.Error ?? "The printer didn't answer.";
            if (res.Status < 200 || res.Status >= 300) return "The printer said no (" + res.Status + ").";
            jobUrl = JobUrl(host, res.Location);
            return null;
        }
        // the job's address, only on the same printer
        public static string JobUrl(string host, string location)
        {
            if (string.IsNullOrEmpty(location)) return null;
            if (location.StartsWith("/") && !location.StartsWith("//")) return Base(host) + location;
            Uri u; if (Uri.TryCreate(location, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && string.Equals(u.Host.Trim('[', ']'), host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase)) return location;
            return null;
        }
        public static string State(string jobXml) { var m = Regex.Match(jobXml ?? "", @"<(?:\w+:)?JobState>\s*([A-Za-z]+)\s*</(?:\w+:)?JobState>"); return m.Success ? m.Groups[1].Value : null; }
        public static bool Done(string state) { return state == "Completed" || state == "Canceled" || state == "Aborted" || state == "ProcessingError"; }
        public static bool Failed(string state) { return state == "Canceled" || state == "Aborted" || state == "ProcessingError"; }
    }

    public partial class Reading
    {
        public readonly Dictionary<string, string> Hosts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);            // Windows printer -> the address it was asked at
        public readonly Dictionary<string, HpClean.Caps> Clean = new Dictionary<string, HpClean.Caps>(StringComparer.OrdinalIgnoreCase); // Windows printer -> cleanings it offers
    }

    public partial class Controller
    {
        public int CleanTimeout = 8000, CleanPollMs = 3000, CleanMaxMs = 6 * 60 * 1000;
        readonly Dictionary<string, HpClean.Caps> cleanCaps = new Dictionary<string, HpClean.Caps>(StringComparer.OrdinalIgnoreCase);   // per address, asked once
        public string CleaningNow;   // the printer being cleaned (the Ink card shows it)
        public static bool LooksHp(PrinterInfo p, DeviceReport rep)
        {
            Func<string, bool> hp = t => t != null && Regex.IsMatch(t, @"(^|[^A-Za-z])(HP|Hewlett)", RegexOptions.IgnoreCase);
            return hp(p.Driver) || hp(p.Name) || rep != null && rep.Ok && hp(rep.Model);
        }
        // during Read (background): what an HP printer offers, asked once per address
        void ReadClean(Reading r, PrinterInfo p, string addr, DeviceReport rep)
        {
            r.Hosts[p.Name] = addr;
            if (!rep.Ok || !LooksHp(p, rep)) return;
            HpClean.Caps caps; bool have; lock (cleanCaps) have = cleanCaps.TryGetValue(addr, out caps);
            if (!have) { caps = HpClean.Ask(W.Net, addr, IppTimeout); lock (cleanCaps) cleanCaps[addr] = caps; }
            if (caps != null && (caps.Has(HpClean.Normal) || caps.Has(HpClean.Deep))) r.Clean[p.Name] = caps;
        }
        public HpClean.Caps CleanFor(string printer) { HpClean.Caps c; return R.Clean.TryGetValue(printer, out c) ? c : null; }

        // Clean print head / Deeper clean / (1.3) the print quality report - asks first. Returns null when it started, else why not.
        public string CleanPrintHead(string printer, bool deep, bool ask = true) { return HpJob(printer, deep ? HpClean.Deep : HpClean.Normal, ask); }
        public string PrintQualityReport(string printer, bool ask = true) { return HpJob(printer, HpClean.Report, ask); }
        public string JobKind;   // 1.3: what CleaningNow is doing (HpClean.Normal / Deep / Report)
        string HpJob(string printer, string type, bool ask)
        {
            if (Busy || CleaningNow != null) return "busy";
            bool report = type == HpClean.Report, deep = type == HpClean.Deep;
            var caps = CleanFor(printer); string host;
            if (caps == null || !caps.Has(type) || !R.Hosts.TryGetValue(printer, out host)) { Say(report ? "This printer doesn't offer its print quality report over the network - its own screen or page has it." : "This printer doesn't offer that cleaning over the network - its own page or screen has it."); return "unsupported"; }
            DeviceReport rep; R.Reports.TryGetValue(printer, out rep);
            if (rep != null && rep.Ok && (rep.PaperOut || rep.Jammed)) { Say("Add paper first" + (rep.Jammed ? " and clear the jam" : "") + (report ? " - the report is a printed page." : " - the cleaning ends by printing a test page.")); return "paper"; }
            var name = Alerts.Short(printer);
            string title, text, yes;
            if (report) { title = "Print a print quality report on " + name + "?"; text = "One page with black text and a block of each colour, printed by the printer itself (not through Windows). Whatever is missing or faded on it shows which cartridge is the problem. It uses a little ink. Keep paper in the tray."; yes = "Print it"; }
            else
            {
                title = deep ? "Deeper clean on " + name + "?" : "Clean the print head on " + name + "?";
                text = (deep ? "A longer cleaning for gaps a normal one didn't clear. It uses more ink" : "Clears dried ink from the nozzles - for faded pages or gaps in the text. It uses a little ink") +
                    " and takes a few minutes, then the printer prints a test page. Keep paper in the tray.";
                int n = CleaningsThisWeek(printer);
                if (n >= 2) text += " This would be cleaning " + (n + 1) + " this week - if pages still come out faint, the cartridge is more likely empty or dried out, and a quality report shows which one.";
                yes = deep ? "Deeper clean" : "Clean it";
            }
            if (ask && !Ask.Confirm(Win, title, text, yes, "Not now", AskTone.Plain)) return "no";
            CleaningNow = printer; JobKind = type;
            Say(report ? "Printing the print quality report on " + name + "..." : (deep ? "Deeper clean" : "Cleaning") + " started on " + name + " - it takes a few minutes, then prints a test page.");
            Background(() =>
            {
                string jobUrl; var err = HpClean.Start(W.Net, host, caps, type, CleanTimeout, out jobUrl);
                string state = null;
                if (err == null && jobUrl != null)
                {
                    var until = DateTime.UtcNow.AddMilliseconds(CleanMaxMs);
                    while (DateTime.UtcNow < until)
                    {
                        System.Threading.Thread.Sleep(CleanPollMs);
                        var j = W.Net.Send("GET", jobUrl, null, null, CleanTimeout);
                        if (j.Status == 404) { state = "Completed"; break; }   // a finished job can be gone already
                        if (j.Status == 200) { state = HpClean.State(j.Text); if (HpClean.Done(state)) break; }
                    }
                }
                OnUi(() =>
                {
                    CleaningNow = null; JobKind = null;
                    if (err != null) Say((report ? "The report didn't print: " : "The cleaning didn't start: ") + err);
                    else if (HpClean.Failed(state)) Say("The printer stopped " + (report ? "the report" : "the cleaning") + " (" + state + "). Is there paper in the tray and the ink door closed?");
                    else
                    {
                        if (!report) MarkCleaned(printer, deep);
                        if (report) Say(state == "Completed" ? ReportDone(name) : "The print quality report is printing on " + name + ".");
                        else if (state == "Completed") Say(CleanDone(printer, name, deep));
                        if (state == "Completed") AskAboutPage(printer);   // 1.4: the Ink card asks how the page came out
                        else Say("The cleaning is running on " + name + " - the test page comes out when it's done.");
                    }
                    Refresh(false);
                });
            }, report ? "report" : "clean");
            return null;
        }

        // 1.3: what the report shows, in plain words (the printer can't tell us - the page can)
        public static string ReportDone(string name)
        {
            return "The print quality report is out on " + name + ". Black text or the black block missing or faded? The black cartridge is empty or dried out, whatever its level says. " +
                "A colour block missing or streaky? The tri-colour one. Everything solid? The printer is fine - look at the app you printed from.";
        }
        string CleanDone(string printer, string name, bool deep)
        {
            int n = CleaningsThisWeek(printer);
            if (n >= 3) return name + " is clean - that's " + n + " cleanings this week. If pages still come out faint, another cleaning won't fix it: the cartridge is probably empty or dried out (its level is only the printer's estimate). Print a quality report to see which one.";
            return name + " is clean - look at the test page. Gaps still there? Try " + (deep ? "it once more, then let it rest for half an hour" : "Deeper clean") + ".";
        }

        // 1.3: cleaning history (settings.json, this PC only) - so "cleaned 3 times this week" can say the cartridge is the problem
        public void MarkCleaned(string printer, bool deep)
        {
            if (S.Cleanings == null) S.Cleanings = new List<CleanMark>();
            S.Cleanings.Add(new CleanMark { Printer = printer, At = Now().ToString("s"), Deep = deep });
            if (S.Cleanings.Count > 50) S.Cleanings.RemoveRange(0, S.Cleanings.Count - 50);
            S.Save();
        }
        public List<DateTime> CleanedAt(string printer)
        {
            var r = new List<DateTime>(); if (S.Cleanings == null) return r;
            foreach (var m in S.Cleanings) { DateTime t; if (m != null && string.Equals(m.Printer, printer, StringComparison.OrdinalIgnoreCase) && DateTime.TryParse(m.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) r.Add(t); }
            r.Sort(); return r;
        }
        public int CleaningsThisWeek(string printer) { var since = Now().AddDays(-7); return CleanedAt(printer).Count(t => t > since); }
        // 1.2: a job waiting in the queue -> ask its printer again (every 20 s, from the job watch), so paper out / a jam shows now
        bool quickAsking; public int QuickChecks;   // tests
        public void QuickCheck(IList<JobInfo> jobs)
        {
            if (quickAsking || Checking || Busy || jobs == null || jobs.Count == 0 || R == null || !R.Looked) return;
            var names = jobs.Select(j => j.Printer).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var hosts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                string h; if (!R.Hosts.TryGetValue(n, out h)) continue;
                List<string> l; if (!hosts.TryGetValue(h, out l)) hosts[h] = l = new List<string>();
                foreach (var kv in R.Hosts) if (string.Equals(kv.Value, h, StringComparison.OrdinalIgnoreCase) && !l.Contains(kv.Key)) l.Add(kv.Key);   // its other queues too
            }
            if (hosts.Count == 0) return;
            quickAsking = true; QuickChecks++;
            var devices = new Dictionary<string, Found>(R.Devices, StringComparer.OrdinalIgnoreCase);
            Background(() =>
            {
                var got = new Dictionary<string, DeviceReport>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in hosts)
                {
                    Found d; devices.TryGetValue(kv.Value[0], out d);
                    var rep = AskDevice(d, kv.Key);
                    if (rep.Ok) foreach (var n in kv.Value) got[n] = rep;   // no answer: keep what was known
                }
                OnUi(() =>
                {
                    quickAsking = false;
                    if (got.Count == 0) return;
                    foreach (var kv in got) R.Reports[kv.Key] = kv.Value;
                    R.Jobs = jobs.ToList(); foreach (var p in R.Printers) p.Jobs = R.Jobs.Count(j => j.Printer == p.Name);
                    AlertsNow = Alerts.From(S, R.Printers, R.Reports, R.Dups);
                    AlertsNow.AddRange(BuyAlerts(R));
                    Announce(); Fire();
                });
            }, "quick check");
        }
    }
}

namespace HallowPrinter
{
    public class CleanMark { public string Printer, At; public bool Deep; }   // 1.3: one cleaning (settings.json)
}
