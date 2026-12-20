// Hallow Printer 1.4: "How did the page come out?" after a report / cleaning, cartridges marked as printing faint, cleared by a new
// cartridge or "It's fixed". DemoNet / demo printers only; settings stay in the test folder.
using System;
using System.Linq;
using System.Web.Script.Serialization;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void Tests14() { Marks14(); Ui14(); }

        static void Marks14()
        {
            var c = Demo.Make(false); c.CleanPollMs = 1; c.Apply(c.Read()); var hpq = c.R.Hosts.Keys.First(k => k.Contains("HP DeskJet") && c.R.Reports.ContainsKey(k) && c.R.Reports[k].Supplies.Count > 0);
            c.S.InkMarks.Clear(); c.AskPageKey = null;
            var rep = c.R.Reports[hpq]; var black = rep.Supplies.First(s => Controller.IsBlack(s)); var tri = rep.Supplies.First(s => !Controller.IsBlack(s));
            Ok(black.Name.ToLower().Contains("black") && tri.Name.ToLower().Contains("tri"), "1.4: black and tri-colour told apart (" + black.Name + " / " + tri.Name + ")");
            Ok(Controller.IsBlack(new Supply { Name = "black ink" }) && !Controller.IsBlack(new Supply { Name = "tri-color ink" }) && Controller.IsBlack(new Supply { Name = "Black Toner Cartridge" }) && !Controller.IsBlack(new Supply { Name = "Cyan Cartridge" }) && !Controller.IsBlack(new Supply { Name = "Tricolour" }), "1.4: names like your DeskJet's (black ink / tri-color ink) and toner, cyan, tricolour");
            Ok(!c.AskingAboutPage(hpq), "1.4: no question before a report");
            Ask.Answer = a => true; c.PrintQualityReport(hpq); Ask.Answer = null;
            Ok(c.AskingAboutPage(hpq), "1.4: after the report, the card asks how the page came out");
            var other = c.R.Hosts.Keys.Where(k => k != hpq && k.Contains("HP DeskJet")).ToList();
            Ok(other.All(k => c.AskingAboutPage(k)), "1.4: both Windows queues of the same HP ask (one printer)");
            c.PageCameOut(hpq, "black");
            Ok(!c.AskingAboutPage(hpq) && c.MarkFor(hpq, black) != null && c.MarkFor(hpq, tri) == null && c.Message.Contains("black cartridge is probably empty"), "1.4: Black faint = the black cartridge is marked, not the colour: " + c.Message);
            Ok(c.SuspectCount() == 1 && c.StatusJson().Contains("\"suppliesSuspect\":1") && !c.StatusJson().Contains(black.Name), "1.4: status.json gets a count, never the cartridge's name");
            c.PageCameOut(hpq, "black"); Ok(c.SuspectCount() == 1, "1.4: marked once");
            c.Apply(c.Read()); Ok(c.MarkFor(hpq, black) != null, "1.4: the mark stays through the next look (same cartridge)");
            // a new cartridge: ink history notices the jump after the mark
            var key = InkHistory.Key(hpq, c.R.Reports[hpq]); var t = InkHistory.Find(c.InkHist, key, black.Name);
            Ok(t != null, "1.4: the black cartridge has an ink history");
            if (t != null) { t.Changed = InkHistory.Iso(c.Now().AddMinutes(5)); c.Apply(c.Read()); }
            Ok(c.MarkFor(hpq, black) == null, "1.4: a new black cartridge clears the mark by itself");
            if (t != null) t.Changed = InkHistory.Iso(c.Now().AddDays(-1));   // time moves on: that cartridge went in before the marks below
            c.PageCameOut(hpq, "colour"); var triNow = c.R.Reports[hpq].Supplies.First(s => !Controller.IsBlack(s));
            Ok(c.MarkFor(hpq, triNow) != null, "1.4: Colour faint marks the tri-colour");
            c.InkFixed(hpq, triNow); Ok(c.MarkFor(hpq, triNow) == null && c.SuspectCount() == 0, "1.4: It's fixed forgets it");
            c.PageCameOut(hpq, "black"); c.PageCameOut(hpq, "fine");
            Ok(c.SuspectCount() == 0 && c.Message.StartsWith("Good"), "1.4: Looks fine clears that printer's marks and points at the app's print settings");
            c.PageCameOut(hpq, "black");
            var js = new JavaScriptSerializer(); var back = PrinterSettings.Fix(js.Deserialize<PrinterSettings>(js.Serialize(c.S)));
            Ok(back.InkMarks.Count == 1 && back.InkMarks[0].Key == key, "1.4: kept in settings.json and read back (" + back.InkMarks.Count + " " + string.Join(",", back.InkMarks.Select(m => m.Key)) + " vs " + key + ")");
            Ok(PrinterSettings.Fix(js.Deserialize<PrinterSettings>("{\"Look\":\"follow\"}")).InkMarks.Count == 0, "1.4: a 1.3 settings file reads fine");
            Ok(c.PrintQualityReport(Demo.Brother, false) == "unsupported" && !c.AskingAboutPage(Demo.Brother), "1.4: no question for a printer that printed nothing");
            c.Now = () => DateTime.Now.AddHours(3); c.AskPageKey = key; c.AskPageUntil = DateTime.Now.AddHours(2);
            Ok(!c.AskingAboutPage(hpq), "1.4: the question goes away after 2 hours");
            c.S.InkMarks.Clear();
        }

        static void Ui14()
        {
            Ask.Answer = a => false;
            var c = Demo.Make(true); c.Apply(c.Read()); c.S.InkMarks.Clear();
            var hpq = c.R.Hosts.Keys.First(k => c.CleanFor(k) != null && c.R.Reports[k].Supplies.Count > 0);
            var w = new MainWindow(c); c.Win = w; w.Go("ink");
            Ok(!Buttons(w).Any(b => (b.Content as string) == "Looks fine"), "1.4 ink page: no question before a report");
            c.AskPageKey = InkHistory.Key(hpq, c.R.Reports[hpq]); c.AskPageUntil = c.Now().AddHours(1); w.Go("printers"); w.Go("ink");
            var bs = Buttons(w).Select(b => b.Content as string).ToList();
            Ok(bs.Contains("Black faint or missing") && bs.Contains("Colour faint or missing") && bs.Contains("Looks fine") && Texts(w).Contains("How did the page come out?"), "1.4 ink page: How did the page come out? with three answers");
            Buttons(w).First(b => (b.Content as string) == "Black faint or missing").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            w.Go("printers"); w.Go("ink");
            Ok(!Buttons(w).Any(b => (b.Content as string) == "Looks fine"), "1.4 ink page: answered = the question goes");
            Ok(Texts(w).Any(t => t != null && t.StartsWith("Printed faint or nothing") && t.Contains("whatever its level says")) && Buttons(w).Any(b => (b.Content as string) == "It's fixed"), "1.4 ink page: the black cartridge says it's probably empty, with It's fixed");
            Ok(Texts(w).Count(t => t != null && t.StartsWith("Printed faint or nothing")) == 1, "1.4 ink page: only under the black cartridge");
            Buttons(w).First(b => (b.Content as string) == "It's fixed").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            w.Go("printers"); w.Go("ink");
            Ok(!Texts(w).Any(t => t != null && t.StartsWith("Printed faint")), "1.4 ink page: It's fixed takes the warning away");
            w.ClosingForQuit = true; w.Close(); Ask.Answer = null;
        }
    }
}
