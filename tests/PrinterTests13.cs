// Hallow Printer 1.3: the print quality report (HP pqDiagnosticsPage, asks first) and the cleaning history that says when
// another cleaning won't help. DemoNet answers in memory - no real printer; settings stay in the test folder.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void Tests13() { Report13(); History13(); Ui13(); }

        static void Report13()
        {
            var c = Demo.Make(false); var net = (DemoNet)c.W.Net; c.CleanPollMs = 1; c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet"));
            Ok(c.CleanFor(hpq).Has(HpClean.Report), "1.3 report: the HP lists its print quality report");
            AskSpec seen = null; Ask.Answer = a => { seen = a; return false; };
            Ok(c.PrintQualityReport(hpq) == "no" && seen != null && seen.Title.StartsWith("Print a print quality report") && net.CleanJobs.Count == 0, "1.3 report: asks first - Not now sends nothing");
            Ask.Answer = a => true;
            Ok(c.PrintQualityReport(hpq) == null && net.CleanJobs.Count == 1 && net.CleanJobs[0].Contains(">pqDiagnosticsPage<"), "1.3 report: Print it sends pqDiagnosticsPage");
            Ok(c.CleaningNow == null && c.JobKind == null && c.Message.Contains("black cartridge") && c.Message.Contains("tri-colour"), "1.3 report: followed to Completed, then says how to read the page: " + c.Message);
            Ok(c.CleanedAt(hpq).Count == 0, "1.3 report: a report isn't counted as a cleaning");
            Ok(c.PrintQualityReport(Demo.Brother, false) == "unsupported" && net.CleanJobs.Count == 1, "1.3 report: a printer that doesn't offer it is never sent anything");
            net.CleanPolls = 0; net.CleanEnd = "ProcessingError";
            c.PrintQualityReport(hpq, false); Ok(c.Message.Contains("stopped the report"), "1.3 report: a printer that stops it is said plainly: " + c.Message);
            net.CleanEnd = "Completed";
            c.R.Reports[hpq].Reasons.Add("media-empty-error");
            int before = net.CleanJobs.Count;
            Ok(c.PrintQualityReport(hpq, false) == "paper" && net.CleanJobs.Count == before && c.Message.Contains("report is a printed page"), "1.3 report: not while out of paper");
            Ask.Answer = null;
        }

        static void History13()
        {
            var c = Demo.Make(false); var net = (DemoNet)c.W.Net; c.CleanPollMs = 1; c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet"));
            var now = new DateTime(2026, 12, 20, 15, 0, 0); c.Now = () => now;
            c.S.Cleanings.Clear();
            Ok(c.CleaningsThisWeek(hpq) == 0 && c.CleanedAt(hpq).Count == 0, "1.3 history: starts empty");
            c.CleanPrintHead(hpq, false, false);
            Ok(c.CleanedAt(hpq).Count == 1 && c.Message.Contains("Deeper clean") && !c.Message.Contains("cleanings this week"), "1.3 history: one cleaning is remembered; the usual advice: " + c.Message);
            c.CleanPrintHead(hpq, true, false);
            AskSpec seen = null; Ask.Answer = a => { seen = a; return true; };
            net.CleanPolls = 0; c.CleanPrintHead(hpq, false);
            Ok(seen != null && seen.Text.Contains("cleaning 3 this week") && seen.Text.Contains("quality report"), "1.3 history: the third cleaning's question says a cartridge is more likely the problem");
            Ok(c.CleaningsThisWeek(hpq) == 3 && c.Message.Contains("3 cleanings this week") && c.Message.Contains("empty or dried out"), "1.3 history: after the third: another cleaning won't fix it: " + c.Message);
            Ask.Answer = null;
            c.Now = () => now.AddDays(8);
            Ok(c.CleaningsThisWeek(hpq) == 0 && c.CleanedAt(hpq).Count == 3, "1.3 history: a week later they're history, not 'this week'");
            Ok(c.CleaningsThisWeek(Demo.Brother) == 0, "1.3 history: kept per printer");
            var js = new JavaScriptSerializer(); var back = PrinterSettings.Fix(js.Deserialize<PrinterSettings>(js.Serialize(c.S)));
            Ok(back.Cleanings.Count == 3 && back.Cleanings.All(m => m.Printer == hpq) && back.Cleanings.Count(m => m.Deep) == 1, "1.3 history: saved in settings.json and read back");
            var old = PrinterSettings.Fix(js.Deserialize<PrinterSettings>("{\"Look\":\"follow\"}"));
            Ok(old.Cleanings != null && old.Cleanings.Count == 0, "1.3 history: a 1.2 settings file reads fine (no history yet)");
            for (int i = 0; i < 60; i++) c.MarkCleaned(hpq, false);
            Ok(c.S.Cleanings.Count == 50, "1.3 history: at most 50 kept");
        }

        static IEnumerable<string> Texts(DependencyObject root)
        {
            foreach (var o in LogicalTreeHelper.GetChildren(root))
            {
                var d = o as DependencyObject; if (d == null) continue;
                var t = d as TextBlock; if (t != null) yield return t.Text;
                foreach (var x in Texts(d)) yield return x;
            }
        }
        static void Ui13()
        {
            Ask.Answer = a => false;
            var c = Demo.Make(true); c.Apply(c.Read());
            var hps = c.R.Hosts.Keys.Where(k => c.CleanFor(k) != null).ToList();   // the demo has the HP twice ("(Copy 1)"); the card shows one of them
            Action<bool> mark = d => { foreach (var k in hps) c.MarkCleaned(k, d); };
            c.S.Cleanings.Clear();
            var w = new MainWindow(c); c.Win = w; w.Go("ink");
            var rep = Buttons(w).Where(b => (b.Content as string) == "Print quality report").ToList();
            Ok(rep.Count == 1 && rep[0].IsEnabled, "1.3 ink page: Print quality report on the HP card only");
            Ok(!Texts(w).Any(t => t != null && (t.StartsWith("Last cleaned") || t.StartsWith("Cleaned "))), "1.3 ink page: no cleaning line before any cleaning");
            mark(false); w.Go("printers"); w.Go("ink");
            Ok(Texts(w).Any(t => t != null && t.StartsWith("Last cleaned")), "1.3 ink page: 'Last cleaned <when>' after one");
            mark(true); w.Go("printers"); w.Go("ink");
            Ok(Texts(w).Any(t => t != null && t.StartsWith("Cleaned 2 times this week") && t.Contains("quality report")), "1.3 ink page: two this week = the cartridge is probably the problem");
            bool shows = false;
            foreach (var k in hps)
            {
                c.CleaningNow = k; c.JobKind = HpClean.Report; w.Go("printers"); w.Go("ink");
                var bs = Buttons(w).ToList();
                if (bs.Any(b => (b.Content as string) == "Printing report..." && !b.IsEnabled) && bs.Any(b => (b.Content as string) == "Clean print head" && !b.IsEnabled)) shows = true;
            }
            Ok(shows, "1.3 ink page: while the report prints, it says so and the cleanings wait");
            c.CleaningNow = null; c.JobKind = null; c.S.Cleanings.Clear();
            w.ClosingForQuit = true; w.Close();
            Ask.Answer = null;
        }
    }
}
