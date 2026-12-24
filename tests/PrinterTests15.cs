// Hallow Printer 1.5: the pages-printed chart and pages per cartridge. Made-up counter histories (gaps, resets, impossible jumps),
// the page counters from IPP / SNMP / HP's usage page in the shapes printers send, and the Ink page - DemoNet / demo printers only,
// files only in the test folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Web.Script.Serialization;

namespace HallowPrinter.Tests
{
    public static partial class Run
    {
        static void Tests15() { Record15(); Chart15(); Cartridge15(); Parse15(); Live15(); Ui15(); }

        static readonly DateTime T0 = new DateTime(2026, 11, 1, 9, 0, 0);
        // a made-up history: (days after T0, counter) - counter -1 = the printer didn't say
        static PageTrack Track(params double[] pairs)
        {
            var f = new PageHistoryFile();
            for (int i = 0; i + 1 < pairs.Length; i += 2) PageHistory.Record(f, "p", (long)pairs[i + 1], -1, -1, T0.AddDays(pairs[i]));
            return PageHistory.Find(f, "p") ?? new PageTrack { Printer = "p" };
        }

        static void Record15()
        {
            var f = new PageHistoryFile();
            Ok(!PageHistory.Record(f, "p", -1, -1, -1, T0) && f.Tracks.Count == 0, "1.5 record: no counter = nothing kept");
            Ok(PageHistory.Record(f, "p", 100, -1, -1, T0), "1.5 record: the first reading is kept");
            Ok(!PageHistory.Record(f, "p", 100, -1, -1, T0.AddHours(2)), "1.5 record: the same count within 6 hours isn't kept again");
            Ok(PageHistory.Record(f, "p", 100, -1, -1, T0.AddHours(7)), "1.5 record: the same count after 6 hours is (the printer sat unused)");
            Ok(PageHistory.Record(f, "p", 104, -1, -1, T0.AddHours(8)), "1.5 record: a new count is kept straight away");
            Ok(!PageHistory.Record(f, "p", 110, -1, -1, T0.AddHours(1)), "1.5 record: the clock went back - nothing is changed");
            Ok(PageHistory.Record(f, "q", 5, 3, 2, T0) && f.Tracks.Count == 2, "1.5 record: one track per printer");
            PageHistory.Record(f, "p", 120, -1, -1, T0.AddDays(500));
            Ok(PageHistory.Find(f, "p").Samples.Count == 1 && PageHistory.Find(f, "q") == null, "1.5 record: readings older than 400 days go (and a printer with none left)");
            var big = new PageHistoryFile();
            for (int i = 0; i < PageHistory.MaxSamples + 50; i++) PageHistory.Record(big, "p", i, -1, -1, T0.AddHours(i * 0.1));
            Ok(big.Tracks[0].Samples.Count == PageHistory.MaxSamples, "1.5 record: at most " + PageHistory.MaxSamples + " readings per printer");
            // the file: written in the test folder, read back, a broken one = empty
            var js = new JavaScriptSerializer();
            var back = js.Deserialize<PageHistoryFile>(js.Serialize(f));
            Ok(back.Tracks.Count == 1 && back.Tracks[0].Samples[0].N == 120 && back.Tracks[0].Samples[0].Mono == -1, "1.5 file: JSON round trip keeps the counts");
            PageHistory.Save(f); var loaded = PageHistory.Load();
            Ok(PageHistory.FilePath.StartsWith(Dir) && loaded.Tracks.Count == 1 && loaded.Tracks[0].Samples[0].N == 120, "1.5 file: page-history.json in the test folder, read back");
            File.WriteAllText(PageHistory.FilePath, "{ not json");
            Ok(PageHistory.Load().Tracks.Count == 0, "1.5 file: a broken file reads as no history (no crash)");
            File.Delete(PageHistory.FilePath);
            Ok(PageHistory.Load().Tracks.Count == 0, "1.5 file: no file = no history");
        }

        static void Chart15()
        {
            var now = T0.AddDays(12).AddHours(3);
            // steady: 10 pages a day for 12 days
            var steady = Track(0, 1000, 1, 1010, 2, 1020, 3, 1030, 4, 1040, 5, 1050, 6, 1060, 7, 1070, 8, 1080, 9, 1090, 10, 1100, 11, 1110, 12, 1120);
            var c = PageHistory.Chart(steady, now, 30, false, null, null);
            Ok(c.Pages.Length == 30 && c.Total == 120 && c.Enough && c.Readings == 13, "1.5 chart: 30 bars, 120 pages from 13 readings (" + c.Total + ")");
            Ok(c.Starts[29] == now.Date && Math.Abs(c.Pages[29] - 0) < 1e-9 + 10 && c.Pages.Take(17).All(p => p == 0), "1.5 chart: the last bar is today, nothing before the history starts");
            Ok(Math.Abs(c.Pages[20] - 10) < 0.01, "1.5 chart: a day in the middle has its 10 pages (" + c.Pages[20] + ")");
            var w = PageHistory.Chart(steady, now, 90, true, null, null);
            Ok(w.Pages.Length == 13 && w.Total == 120 && w.Weekly, "1.5 chart: 90 days by week = 13 bars, same 120 pages");
            var y = PageHistory.Chart(steady, now, 365, true, null, null);
            Ok(y.Pages.Length == 53 && y.Total == 120 && y.Partial && Math.Abs(y.PerWeek - 120 * 7 / (now - T0).TotalDays) < 0.01, "1.5 chart: a year by week = 53 bars, the pace over the 12 days it has (" + y.PerWeek + ")");
            Ok(PageHistory.Chart(steady, now, 365, false, null, null).Pages.Length == 365, "1.5 chart: a year by day = 365 bars");
            // missing readings: nothing between day 0 and day 10 (the PC was off) - the 100 pages are spread over those days
            var gap = Track(0, 1000, 10, 1100, 11, 1105);
            var g = PageHistory.Chart(gap, T0.AddDays(11).AddHours(1), 30, false, null, null);
            int d3 = PageHistory.Bar(g, T0.AddDays(3).Date.AddHours(12));
            Ok(g.Total == 105 && Math.Abs(g.Pages[d3] - 10) < 0.01 && g.Spread[d3], "1.5 chart: a 10-day gap spreads its 100 pages evenly (10 a day) and marks those bars (" + g.Pages[d3] + ")");
            Ok(!g.Spread[PageHistory.Bar(g, T0.AddDays(11))] || g.Pages[PageHistory.Bar(g, T0.AddDays(11))] > 0, "1.5 chart: the day after the gap is a real reading");
            // a printer that didn't say (-1) is no reading at all
            var miss = Track(0, 1000, 1, -1, 2, 1020);
            Ok(PageHistory.Readings(miss, PageCounter.All).Count == 2 && PageHistory.Chart(miss, T0.AddDays(3), 30, false, null, null).Total == 20, "1.5 chart: a look without a count isn't a reading");
            // counter reset: 1000 -> 1050, then the printer starts again at 20 -> 45
            var reset = Track(0, 1000, 1, 1050, 2, 20, 3, 45);
            var r = PageHistory.Chart(reset, T0.AddDays(4), 30, false, null, null);
            Ok(r.Total == 75 && r.Pages.All(p => p >= 0), "1.5 chart: a counter reset never counts as negative pages (" + r.Total + ")");
            Ok(r.Events.Count(e => e.Kind == "reset") == 1 && r.Events.First(e => e.Kind == "reset").At == T0.AddDays(2), "1.5 chart: the reset is marked on the time line");
            // an impossible jump (a misread or a replaced board) is a reset too, counting goes on from there
            var jump = Track(0, 1000, 1, 900000, 2, 900010);
            Ok(PageHistory.Chart(jump, T0.AddDays(3), 30, false, null, null).Total == 10, "1.5 chart: a jump of 899000 pages in a day isn't believed");
            // only one reading = not enough yet
            Ok(!PageHistory.Chart(Track(0, 1000), T0.AddDays(1), 30, false, null, null).Enough, "1.5 chart: one reading = not enough history yet");
            // events: a cartridge change (ink level jump) and cleanings, in range and out
            var ink = new InkHistoryFile();
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 8 } }, T0.AddDays(2));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 100 } }, T0.AddDays(5));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 95 } }, T0.AddDays(8));
            var cl = new List<CleanMark> { new CleanMark { Printer = "x", At = T0.AddDays(4).ToString("s") }, new CleanMark { Printer = "x", At = T0.AddDays(4).AddMinutes(20).ToString("s"), Deep = true }, new CleanMark { Printer = "x", At = T0.AddDays(-200).ToString("s") } };
            var e1 = PageHistory.Chart(steady, now, 30, false, ink.Tracks, cl);
            var cart = e1.Events.Where(e => e.Kind == "cartridge").ToList(); var cls = e1.Events.Where(e => e.Kind == "cleaning").ToList();
            Ok(cart.Count == 1 && cart[0].At == T0.AddDays(5) && cart[0].Text == "New Black" && PageHistory.Bar(e1, cart[0].At) == PageHistory.Bar(e1, T0.AddDays(5).Date), "1.5 chart: the new cartridge is on its day");
            Ok(cls.Count == 2 && cls[1].Text == "Deeper clean", "1.5 chart: the two cleanings that day are there, the one 200 days ago isn't");
            Ok(PageHistory.Bar(e1, now.AddDays(3)) == -1 && PageHistory.Bar(e1, e1.Start.AddDays(-1)) == -1, "1.5 chart: times outside the range have no bar");
        }

        static void Cartridge15()
        {
            var now = T0.AddDays(20);
            // pages: 10 a day, also before the cartridge went in; colour pages 4 a day
            var f = new PageHistoryFile();
            for (int d = 0; d <= 20; d++) PageHistory.Record(f, "p", 5000 + 10 * d, 5000 + 6 * d - 2000, 2000 + 4 * d, T0.AddDays(d));
            var pages = PageHistory.Find(f, "p");
            // ink: the black ran out, a new one went in on day 4 at 100%, now 60%
            var ink = new InkHistoryFile();
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 6 } }, T0.AddDays(1));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 100 } }, T0.AddDays(4));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 80 } }, T0.AddDays(12));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Black", Percent = 60 } }, T0.AddDays(20));
            var k = PageHistory.Cartridge(pages, InkHistory.Find(ink, "p", "Black"), true, now);
            Ok(k.Enough && k.SinceChange && k.Since == T0.AddDays(4) && k.Pages == 160 && !k.ColourPages, "1.5 cartridge: 160 pages since it went in on day 4 (" + k.Pages + ")");
            Ok(k.LeftKnown && k.PagesLeft == 240 && Math.Abs(k.PerWeek - 70) < 0.5 && k.WeeksLeft == 4, "1.5 cartridge: 40 points for 160 pages = 4 a point, 60 left = about 240 pages, ~4 weeks at 70 a week (" + k.PagesLeft + ", " + k.PerWeek + ", " + k.WeeksLeft + ")");
            // the colour cartridge counts colour pages when the printer splits them
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Tri-color", Percent = 90 } }, T0.AddDays(2));
            InkHistory.Record(ink, "p", new[] { new Supply { Name = "Tri-color", Percent = 70 } }, T0.AddDays(20));
            var col = PageHistory.Cartridge(pages, InkHistory.Find(ink, "p", "Tri-color"), false, now);
            Ok(col.Enough && col.ColourPages && !col.SinceChange && col.Since == T0.AddDays(2) && col.Pages == 72, "1.5 cartridge: tri-colour = colour pages, at least 72 since the counting started (" + col.Pages + ")");
            Ok(col.LeftKnown && col.PagesLeft == 250, "1.5 cartridge: 20 points for 72 colour pages, 70 left = about 250 (" + col.PagesLeft + ")");
            // no colour split: the colour cartridge counts every page
            var f2 = new PageHistoryFile(); for (int d = 0; d <= 20; d++) PageHistory.Record(f2, "p", 100 + 10 * d, -1, -1, T0.AddDays(d));
            var all = PageHistory.Cartridge(PageHistory.Find(f2, "p"), InkHistory.Find(ink, "p", "Tri-color"), false, now);
            Ok(all.Enough && !all.ColourPages && all.Pages == 180, "1.5 cartridge: without a colour count, every page counts (" + all.Pages + ")");
            // not enough history: one page reading, or a drop too small, or only a day
            var one = new PageHistoryFile(); PageHistory.Record(one, "p", 100, -1, -1, now);
            Ok(!PageHistory.Cartridge(PageHistory.Find(one, "p"), InkHistory.Find(ink, "p", "Black"), true, now).Enough, "1.5 cartridge: one reading = not enough history yet");
            var flatInk = new InkHistoryFile();
            InkHistory.Record(flatInk, "p", new[] { new Supply { Name = "Black", Percent = 80 } }, T0.AddDays(10));
            InkHistory.Record(flatInk, "p", new[] { new Supply { Name = "Black", Percent = 78 } }, T0.AddDays(20));
            var flat = PageHistory.Cartridge(pages, InkHistory.Find(flatInk, "p", "Black"), true, now);
            Ok(flat.Enough && !flat.LeftKnown && flat.Pages == 100, "1.5 cartridge: a 2-point drop = pages counted, pages left not yet (" + flat.Pages + ")");
            var dayInk = new InkHistoryFile();
            InkHistory.Record(dayInk, "p", new[] { new Supply { Name = "Black", Percent = 5 } }, T0.AddDays(18));
            InkHistory.Record(dayInk, "p", new[] { new Supply { Name = "Black", Percent = 100 } }, T0.AddDays(19));
            InkHistory.Record(dayInk, "p", new[] { new Supply { Name = "Black", Percent = 90 } }, T0.AddDays(20));
            Ok(!PageHistory.Cartridge(pages, InkHistory.Find(dayInk, "p", "Black"), true, now).LeftKnown, "1.5 cartridge: a cartridge put in yesterday has no estimate yet");
            Ok(PageHistory.Cartridge(pages, null, true, now).Enough == false && PageHistory.Cartridge(null, InkHistory.Find(ink, "p", "Black"), true, now).Enough == false, "1.5 cartridge: no ink or page history = not enough");
            // a counter reset while the cartridge is in: only real pages count
            var f3 = new PageHistoryFile();
            long[] counts = { 5000, 5010, 5020, 5030, 5040, 5050, 5060, 5070, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150 };
            for (int d = 0; d <= 20; d++) PageHistory.Record(f3, "p", counts[d], -1, -1, T0.AddDays(d));
            var rs = PageHistory.Cartridge(PageHistory.Find(f3, "p"), InkHistory.Find(ink, "p", "Black"), true, now);
            Ok(rs.Enough && rs.Pages == 150 && rs.Pages > 0, "1.5 cartridge: a counter reset on day 8 loses that one day, never goes negative (" + rs.Pages + ")");
            // missing readings while the cartridge is in: days 6..15 without a reading
            var f4 = new PageHistoryFile();
            for (int d = 0; d <= 20; d++) if (d < 6 || d > 15) PageHistory.Record(f4, "p", 5000 + 10 * d, -1, -1, T0.AddDays(d));
            var gp = PageHistory.Cartridge(PageHistory.Find(f4, "p"), InkHistory.Find(ink, "p", "Black"), true, now);
            Ok(gp.Enough && gp.Pages == 160 && gp.LeftKnown && gp.PagesLeft == 240, "1.5 cartridge: ten days without readings - the same 160 pages and estimate (" + gp.Pages + ")");
            // an empty cartridge has no "pages left"
            var empty = new InkHistoryFile();
            InkHistory.Record(empty, "p", new[] { new Supply { Name = "Black", Percent = 50 } }, T0.AddDays(2));
            InkHistory.Record(empty, "p", new[] { new Supply { Name = "Black", Percent = 0 } }, T0.AddDays(20));
            Ok(!PageHistory.Cartridge(pages, InkHistory.Find(empty, "p", "Black"), true, now).LeftKnown, "1.5 cartridge: an empty cartridge gets no pages-left estimate");
        }

        static void Parse15()
        {
            // IPP: a plain count (the Brother), the black / colour split (the Canon), none (the HP)
            Func<string, DeviceReport> ipp = ip => Ipp.Report(Ipp.Decode(Ipp.Encode(Demo.IppAnswer(1, Demo.Ipp.First(x => x.Item1 == ip).Item2, 7))));
            var br = ipp(Demo.BrotherIp); var ca = ipp(Demo.CanonIp); var hp = ipp(Demo.HpIp);
            Ok(br.PagesTotal == 8222 && br.PagesMono == -1 && br.PagesColor == -1, "1.5 IPP: printer-impressions-completed (" + br.PagesTotal + ")");
            Ok(ca.PagesMono == 643 && ca.PagesColor == 1109 && ca.PagesTotal == 1752, "1.5 IPP: printer-impressions-completed-col monochrome / full-color, total from the two (" + ca.PagesMono + "/" + ca.PagesColor + "/" + ca.PagesTotal + ")");
            Ok(hp.PagesTotal == -1 && hp.Supplies.Count == 2 && hp.MediaReady.Count == 1, "1.5 IPP: no counter = -1, and the rest reads as before");
            var m = Ipp.Decode(Ipp.Encode(Demo.IppAnswer(1, Demo.Ipp.First(x => x.Item1 == Demo.CanonIp).Item2)));
            var mc = m.Find("media-col-ready");
            Ok(mc != null && mc.Values.Count == 1 && (mc.Values[0] as string) == "(collection)" && m.Find("media-size-name") == null, "1.5 IPP: collections still count as one value, members don't leak out as attributes");
            Ok(Ipp.Wanted.Contains("printer-impressions-completed") && Ipp.Wanted.Contains("printer-impressions-completed-col") && Ipp.Wanted.Contains("printer-media-sheets-completed"), "1.5 IPP: the counters are asked for");
            // a printer that says the counter is unsupported (unsupported-attributes group) - not a number
            var u = new IppMessage { Code = 0 }; var ug = new IppGroup { Tag = Ipp.UnsupportedGroup }; ug.Attrs.Add(Ipp.Attr(Ipp.Unsupported, "printer-impressions-completed", new byte[0])); u.Groups.Add(ug);
            var sheets = new IppGroup { Tag = Ipp.PrinterGroup }; sheets.Attrs.Add(Ipp.Attr(Ipp.Integer, "printer-media-sheets-completed", 321)); u.Groups.Add(sheets);
            var ur = Ipp.Report(Ipp.Decode(Ipp.Encode(u)));
            Ok(ur.PagesTotal == 321, "1.5 IPP: 'unsupported' impressions are skipped, sheets are used instead (" + ur.PagesTotal + ")");
            var neg = new IppMessage { Code = 0 }; var ng = new IppGroup { Tag = Ipp.PrinterGroup }; ng.Attrs.Add(Ipp.Attr(Ipp.Integer, "printer-impressions-completed", -5)); neg.Groups.Add(ng);
            Ok(Ipp.Report(Ipp.Decode(Ipp.Encode(neg))).PagesTotal == -1, "1.5 IPP: a negative count isn't a count");
            // SNMP: prtMarkerLifeCount with its unit
            Func<string, long, SnmpVar> v = (oid, n) => new SnmpVar { Oid = oid, Tag = Snmp.Counter32, Value = n };
            var lc = new List<SnmpVar> { v(Snmp.MarkerLifeCount + ".1.1", 4321) };
            Ok(Snmp.LifeCount(lc, new List<SnmpVar> { new SnmpVar { Oid = Snmp.MarkerCounterUnit + ".1.1", Tag = Snmp.Integer, Value = 7L } }) == 4321, "1.5 SNMP: prtMarkerLifeCount in impressions");
            Ok(Snmp.LifeCount(lc, new List<SnmpVar> { new SnmpVar { Oid = Snmp.MarkerCounterUnit + ".1.1", Tag = Snmp.Integer, Value = 8L } }) == 4321, "1.5 SNMP: ... or in sheets");
            Ok(Snmp.LifeCount(lc, new List<SnmpVar> { new SnmpVar { Oid = Snmp.MarkerCounterUnit + ".1.1", Tag = Snmp.Integer, Value = 3L } }) == -1, "1.5 SNMP: a counter in ten-thousandths of an inch isn't pages");
            Ok(Snmp.LifeCount(lc, new List<SnmpVar>()) == 4321 && Snmp.LifeCount(new List<SnmpVar>(), null) == -1, "1.5 SNMP: no unit = pages; no counter = -1");
            // HP's usage page: the print engine's counters, not the copy part's
            long t, mo, co;
            Ok(PageHistory.ParseHpUsage(Demo.HpUsageXml(3412, 1202), out t, out mo, out co) && t == 3412 && mo == 2210 && co == 1202, "1.5 HP usage: TotalImpressions / Monochrome / Color of the PrinterSubunit (" + t + "/" + mo + "/" + co + ")");
            Ok(!PageHistory.ParseHpUsage("<html>sign in</html>", out t, out mo, out co) && t == -1, "1.5 HP usage: anything else = no count");
            Ok(PageHistory.ParseHpUsage("<ProductUsageDyn><TotalImpressions>77</TotalImpressions></ProductUsageDyn>", out t, out mo, out co) && t == 77 && co == -1, "1.5 HP usage: without prefixes or a PrinterSubunit");
        }

        static void Live15()
        {
            var c = Demo.Make(true); var net = (DemoNet)c.W.Net; var start = c.Now();
            c.Apply(c.Read());
            var hpq = c.R.Reports.Keys.First(k => k.Contains("HP DeskJet")); var hp = c.R.Reports[hpq]; var br = c.R.Reports[Demo.Brother];
            Ok(hp.PagesTotal == Demo.HpPages && hp.PagesColor == Demo.HpColorPages && br.PagesTotal == 8215, "1.5 look: the HP's count from its usage page, the Brother's from IPP");
            lock (net.Seen)
            {
                Ok(net.Seen.Count(s => s.Contains(PageHistory.HpUsagePath)) == 1 && net.Seen.All(s => !s.Contains(PageHistory.HpUsagePath) || s == "GET http://" + Demo.HpIp + PageHistory.HpUsagePath), "1.5 look: the usage page is asked once, only of the HP, as a GET");
                Ok(net.Seen.All(s => !s.Contains(HpClean.DefaultJobPath)) && net.Seen.All(s => !s.StartsWith("PUT")), "1.5 look: a look starts no printer job (no cleaning, no report)");
            }
            Ok(c.PageHist.Tracks.Count == 2 && c.PageHist.Tracks.All(t => t.Samples.Count == 1), "1.5 look: one reading per printer (the HP once, though Windows has it twice)");
            Ok(!c.PageChartFor(hpq, hp, 30, false).Enough, "1.5 look: one reading = the chart says not enough history yet");
            c.Now = () => start.AddDays(1); net.Printed = 40; c.Apply(c.Read());
            c.Now = () => start.AddDays(2); net.Printed = 55; c.Apply(c.Read());
            var ch = c.PageChartFor(hpq, c.R.Reports[hpq], 30, false);
            Ok(ch.Enough && ch.Total == 55, "1.5 look: two days later the chart has the HP's 55 pages (" + ch.Total + ")");
            Ok(c.PagesLast30() == 110 && c.StatusJson().Contains("\"pagesLast30\":110"), "1.5 status.json: pagesLast30 - a count for all printers (" + c.PagesLast30() + ")");
            Ok(!c.StatusJson().Contains("DeskJet") && !c.StatusJson().Contains(Demo.HpIp), "1.5 status.json: still no printer name or address");
            var queues = c.R.Reports.Keys.Where(k => k.Contains("HP DeskJet")).ToList();
            c.S.Cleanings.Add(new CleanMark { Printer = queues.Last(), At = start.AddDays(1).ToString("s") });
            Ok(c.PageChartFor(queues.First(), c.R.Reports[queues.First()], 30, false).Events.Count(e => e.Kind == "cleaning") == 1, "1.5 look: a cleaning under the printer's other Windows queue is on its chart");
            c.S.Cleanings.Clear();
            // ink history off = no page history either
            c.S.KeepInkHistory = false; c.Now = () => start.AddDays(3); net.Printed = 60; int before = c.PageHist.Tracks.Sum(t => t.Samples.Count); c.Apply(c.Read());
            Ok(c.PageHist.Tracks.Sum(t => t.Samples.Count) == before, "1.5 look: with the ink history off, no page counts are kept");
            c.S.KeepInkHistory = true;
            // Forget the ink history forgets the page counts too
            Ask.Answer = a => true; c.ClearInkHistory(); Ask.Answer = null;
            Ok(c.PageHist.Tracks.Count == 0, "1.5: Forget the ink history also forgets the page counts");
            // an HP that doesn't answer its usage page
            var c2 = Demo.Make(false); ((DemoNet)c2.W.Net).HpUsage = false; c2.Apply(c2.Read());
            var hp2 = c2.R.Reports.First(kv => kv.Key.Contains("HP DeskJet")).Value;
            Ok(hp2.Ok && hp2.PagesTotal == -1 && c2.PageHist.Tracks.Count == 1, "1.5 look: an HP without a usage page has no count (and the look is still fine)");
        }

        static IEnumerable<ToggleButton> Toggles(DependencyObject root)
        {
            foreach (var o in LogicalTreeHelper.GetChildren(root))
            {
                var d = o as DependencyObject; if (d == null) continue;
                var b = d as ToggleButton; if (b != null) yield return b;
                foreach (var x in Toggles(d)) yield return x;
            }
        }
        static void Ui15()
        {
            Ask.Answer = a => false;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                // a fresh start: one look, nothing to chart yet
                var c0 = Demo.Make(true); c0.Apply(c0.Read());
                var w0 = new MainWindow(c0); c0.Win = w0; w0.Go("ink"); var t0 = Texts(w0).Where(x => x != null).ToList();
                Ok(t0.Contains("PAGES PRINTED") && t0.Any(x => x.StartsWith("Not enough history yet")), "1.5 ink page (" + (light ? "light" : "dark") + "): Pages printed says not enough history yet");
                Ok(t0.Any(x => x == "Pages on this cartridge: not enough history yet"), "1.5 ink page: pages on a cartridge - not enough history yet");
                w0.ClosingForQuit = true; w0.Close();
                // with history (like --snap)
                var c = Demo.Make(true); Demo.SeedInk(c.InkHist, Demo.Today); Demo.SeedPages(c.PageHist, Demo.Today); c.S.Cleanings.Add(new CleanMark { Printer = Demo.HpCopy, At = Demo.Today.AddDays(-9).ToString("s") }); c.Apply(c.Read());
                var w = new MainWindow(c); c.Win = w; w.Go("ink");
                var ts = Texts(w).Where(x => x != null).ToList();
                Ok(ts.Any(x => x.Contains(" pages in the last 30 days")), "1.5 ink page: the total for the last 30 days");
                Ok(ts.Any(x => x.Contains("colour pages since it went in on")) && ts.Any(x => x.StartsWith("At least ") && x.Contains("pages on it")), "1.5 ink page: the tri-colour since it went in (colour pages), the black since counting started");
                Ok(ts.Any(x => x.Contains("left at this rate (estimate)")), "1.5 ink page: pages left, labelled as an estimate");
                Ok(ts.Contains("new cartridge") && ts.Contains("cleaning") && ts.Contains("spread over days without readings"), "1.5 ink page: the chart's key (new cartridge, cleaning, the PC-off days)");
                var tg = Toggles(w).Where(b => b.GetType() == typeof(SwitchToggle)).ToList();
                Ok(tg.Count(b => (b.Content as string) == "30 days" && b.IsChecked == true) >= 1 && tg.Any(b => (b.Content as string) == "By day" && b.IsChecked == true), "1.5 ink page: 30 days by day to start with");
                tg.First(b => (b.Content as string) == "By week").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Ok(w.PageWeekly && Toggles(w).Any(b => (b.Content as string) == "By week" && b.IsChecked == true), "1.5 ink page: By week switches the bars");
                Toggles(w).First(b => (b.Content as string) == "Year").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Ok(w.PageDays == 365 && Texts(w).Any(x => x != null && x.Contains("in the last year") && x.Contains("counted since")), "1.5 ink page: Year shows the last year, and says since when it counted");
                Ok(Texts(w).Count(x => x == "cleaning") == 1, "1.5 ink page: the key lists cleanings only where there were some");
                // printers that don't report a count
                c.R.Reports.First(kv => kv.Key.Contains("HP DeskJet")).Value.PagesTotal = -1; c.PageHist.Tracks.Clear(); w.Go("printers"); w.Go("ink");
                Ok(Texts(w).Any(x => x != null && x.StartsWith("This printer doesn't report its page count")), "1.5 ink page: a printer without a page count says so");
                w.ClosingForQuit = true; w.Close();
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current); Ask.Answer = null;
        }
    }
}
