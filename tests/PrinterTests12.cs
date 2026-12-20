// Hallow Printer 1.2 tests - Clean print head (HP's LEDM internal jobs) and the quick paper check while a job waits. Same strict
// rules: the demo printers only (DemoNet answers in memory - no real printer is ever cleaned or asked), no real queue.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void Tests12()
        {
            CleanParse12();
            CleanFlow12();
            QuickCheck12();
            CleanUi12();
        }

        static void CleanParse12()
        {
            var c = HpClean.Parse(Demo.CleanCap);
            Ok(c != null && c.Has(HpClean.Normal) && c.Has(HpClean.Deep) && c.JobPath == "/DevMgmt/InternalPrintDyn.xml", "1.2 clean: the DeskJet's list is read (cleaningPage, cleaningPageLevel2, the job address)");
            Ok(HpClean.Parse(null) == null && HpClean.Parse("<html>not a printer</html>") == null, "1.2 clean: anything else = no cleaning offered");
            var odd = HpClean.Parse("<InternalPrintCap><JobUrl>//elsewhere.example/x</JobUrl><JobType>cleaningPage</JobType></InternalPrintCap>");
            Ok(odd != null && odd.JobPath == HpClean.DefaultJobPath, "1.2 clean: a job address pointing off the printer is ignored");
            var body = System.Text.Encoding.UTF8.GetString(HpClean.Body(HpClean.Deep));
            Ok(body.Contains("<ipdyn:JobType>cleaningPageLevel2</ipdyn:JobType>") && body.Contains(HpClean.DynNs), "1.2 clean: the request is HP's InternalPrintDyn with the job type");
            Ok(HpClean.JobUrl("192.168.1.23", "/Jobs/JobList/7") == "http://192.168.1.23/Jobs/JobList/7" && HpClean.JobUrl("192.168.1.23", "http://192.168.1.23/Jobs/JobList/7") != null
                && HpClean.JobUrl("192.168.1.23", "http://evil.example/Jobs/1") == null && HpClean.JobUrl("192.168.1.23", "//evil.example/x") == null && HpClean.JobUrl("192.168.1.23", null) == null, "1.2 clean: the job is only followed on the same printer");
            Ok(HpClean.State("<j:Job><j:JobState>Processing</j:JobState></j:Job>") == "Processing" && HpClean.Done("Completed") && HpClean.Done("Canceled") && !HpClean.Done("Processing") && HpClean.Failed("ProcessingError") && !HpClean.Failed("Completed"), "1.2 clean: job states");
            Ok(Controller.LooksHp(new PrinterInfo { Name = "x", Driver = "HP DJ 4100 series PCL-3" }, null) && Controller.LooksHp(new PrinterInfo { Name = "HP1587D3 (HP DeskJet 4100 series)" }, null)
                && !Controller.LooksHp(new PrinterInfo { Name = "Brother HL-L2350DW series", Driver = "Brother" }, null) && !Controller.LooksHp(new PrinterInfo { Name = "Ship photos", Driver = "Microsoft IPP Class Driver" }, null), "1.2 clean: which printers are HP");
        }

        static void CleanFlow12()
        {
            var c = Demo.Make(false); var net = (DemoNet)c.W.Net; c.CleanPollMs = 1; c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet"));
            Ok(c.CleanFor(hpq) != null && c.CleanFor(Demo.Brother) == null, "1.2 clean: offered for the HP, not the Brother");
            Func<int> capAsks = () => { lock (net.Seen) return net.Seen.Count(s => s.Contains(HpClean.CapPath)); };
            Ok(capAsks() == 1, "1.2 clean: only the HP is asked what it offers (" + capAsks() + " asks)");
            c.Apply(c.Read()); Ok(capAsks() == 1 && c.CleanFor(hpq) != null, "1.2 clean: asked once per printer, not every look");
            Ok(c.R.Hosts.ContainsKey(hpq) && c.R.Hosts[hpq] == Demo.HpIp, "1.2: the address each printer was asked at is kept");

            int asked = 0; string title = null; Ask.Answer = a => { asked++; title = a.Title; return false; };
            Ok(c.CleanPrintHead(hpq, false) == "no" && asked == 1 && title.StartsWith("Clean the print head") && net.CleanJobs.Count == 0, "1.2 clean: asks first - Not now sends nothing");
            Ask.Answer = a => true;
            Ok(c.CleanPrintHead(hpq, false) == null && net.CleanJobs.Count == 1 && net.CleanJobs[0].Contains(">cleaningPage<"), "1.2 clean: Clean it sends cleaningPage to the printer");
            Ok(c.CleaningNow == null && c.Message.Contains("is clean") && c.Message.Contains("Deeper clean"), "1.2 clean: followed until Completed, then says so: " + c.Message);
            net.CleanPolls = 0;
            Ok(c.CleanPrintHead(hpq, true, false) == null && net.CleanJobs.Count == 2 && net.CleanJobs[1].Contains(">cleaningPageLevel2<") && c.Message.Contains("is clean"), "1.2 clean: Deeper clean sends cleaningPageLevel2");
            net.CleanPolls = 0; net.CleanEnd = "ProcessingError";
            c.CleanPrintHead(hpq, false, false); Ok(c.Message.Contains("stopped the cleaning") && c.Message.Contains("paper"), "1.2 clean: a printer that stops it is said plainly: " + c.Message);
            net.CleanEnd = "Completed"; net.CleanAnswer = new HttpResult { Status = 401 };
            c.CleanPrintHead(hpq, false, false); Ok(c.Message.Contains("admin sign-in"), "1.2 clean: a printer wanting its sign-in points to its own page: " + c.Message);
            net.CleanAnswer = new HttpResult { Status = 201 };   // no Location: started, not followed
            c.CleanPrintHead(hpq, false, false); Ok(c.Message.Contains("is running"), "1.2 clean: no job address = it says the cleaning is running: " + c.Message);
            net.CleanAnswer = null;
            int before = net.CleanJobs.Count;
            Ok(c.CleanPrintHead(Demo.Brother, false, false) == "unsupported" && net.CleanJobs.Count == before, "1.2 clean: a printer that doesn't offer it is never sent anything");
            c.R.Reports[hpq].Reasons.Add("media-empty-error");
            Ok(c.CleanPrintHead(hpq, false, false) == "paper" && net.CleanJobs.Count == before && c.Message.StartsWith("Add paper first"), "1.2 clean: not while the printer is out of paper (it ends with a test page)");
            Ask.Answer = null;
        }

        static void QuickCheck12()
        {
            var c = Demo.Make(false); var sys = (FakePrinterSystem)c.W.Sys; var net = (DemoNet)c.W.Net; c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet"));
            var hp = Demo.Ipp.First(x => x.Item1 == Demo.HpIp).Item2; var keepReasons = hp.Reasons; var keepState = hp.State;
            try
            {
                Ok(!c.AlertsNow.Any(a => a.Key == "paper:" + hpq), "1.2 quick check: the HP starts with paper");
                int checks = c.QuickChecks; c.QuickCheck(new List<JobInfo>());
                Ok(c.QuickChecks == checks, "1.2 quick check: nothing waiting = the printers aren't asked");
                hp.Reasons = new[] { "media-empty-error", "media-needed-error" }; hp.State = "stopped";   // the paper runs out mid-job
                int lists; lock (sys.Calls) lists = sys.Calls.Count(x => x == "list");
                int ipp; lock (net.Seen) ipp = net.Seen.Count(s => s.StartsWith("POST") && s.Contains(Demo.HpIp) && s.Contains("/ipp/"));
                c.QuickCheck(new List<JobInfo> { new JobInfo { Printer = hpq, Document = "Letter.pdf", Id = 9, StatusMask = 16 } });
                Ok(c.QuickChecks == checks + 1 && c.AlertsNow.Any(a => a.Key == "paper:" + hpq && a.Text.Contains("out of paper")), "1.2 quick check: a waiting job -> its printer is asked again and 'out of paper' shows now");
                int lists2, ipp2; lock (sys.Calls) lists2 = sys.Calls.Count(x => x == "list"); lock (net.Seen) ipp2 = net.Seen.Count(s => s.StartsWith("POST") && s.Contains(Demo.HpIp) && s.Contains("/ipp/"));
                Ok(lists2 == lists && ipp2 == ipp + 1, "1.2 quick check: one IPP ask, no new search or printer list (" + (ipp2 - ipp) + " asks)");
                Ok(c.R.Jobs.Count == 1 && c.R.Printer(hpq).Jobs == 1, "1.2 quick check: the queue it saw is kept");
                hp.Reasons = new string[0]; hp.State = "idle";
                c.QuickCheck(new List<JobInfo> { new JobInfo { Printer = hpq, Document = "Letter.pdf", Id = 9, StatusMask = 16 } });
                Ok(!c.AlertsNow.Any(a => a.Key == "paper:" + hpq), "1.2 quick check: paper back in = the alert goes");
                c.QuickCheck(new List<JobInfo> { new JobInfo { Printer = "Not a printer here", Id = 1 } });
                Ok(c.QuickChecks == checks + 2, "1.2 quick check: a job on an unknown queue asks nothing");
            }
            finally { hp.Reasons = keepReasons; hp.State = keepState; }
        }

        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            foreach (var o in LogicalTreeHelper.GetChildren(root))
            {
                var d = o as DependencyObject; if (d == null) continue;
                var b = d as Button; if (b != null) yield return b;
                foreach (var x in Buttons(d)) yield return x;
            }
        }
        static void CleanUi12()
        {
            Ask.Answer = a => false;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                var c = Demo.Make(true); c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet"));
                var w = new MainWindow(c); c.Win = w; w.Go("ink");
                var bs = Buttons(w).ToList();
                var clean = bs.Where(b => (b.Content as string) == "Clean print head").ToList(); var deep = bs.Where(b => (b.Content as string) == "Deeper clean").ToList();
                Ok(clean.Count == 1 && deep.Count == 1 && clean[0].IsEnabled && deep[0].IsEnabled, "1.2 ink page (" + (light ? "light" : "dark") + "): Clean print head and Deeper clean on the HP card only");
                Ok(bs.Any(b => (b.Content as string) == "Open the printer's own page"), "1.2 ink page: the printer's own page is still there");
                c.R.Reports[hpq].Reasons.Add("media-empty-error"); w.Go("printers"); w.Go("ink");
                var off = Buttons(w).Where(b => (b.Content as string) == "Clean print head").ToList();
                Ok(off.Count == 1 && !off[0].IsEnabled && (off[0].ToolTip as string ?? "").StartsWith("Add paper first"), "1.2 ink page: out of paper = the cleaning buttons wait, and say why");
                w.ClosingForQuit = true; w.Close();
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current); Ask.Answer = null;
        }
    }
}
