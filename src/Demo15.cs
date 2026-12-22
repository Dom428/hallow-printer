// Hallow Printer 1.5 - more of the made-up home for --snap and the tests: the HP's own usage page (LEDM ProductUsageDyn, trimmed to
// the parts Hallow Printer reads) and four months of made-up page counts - with a few days the PC was off. None of it is anybody's
// real printer or printing.
using System;
using System.Collections.Generic;

namespace HallowPrinter
{
    public static partial class Demo
    {
        public const int HpPages = 3412, HpColorPages = 1202;
        public static string HpUsageXml(long total, long color)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?><pudyn:ProductUsageDyn xmlns:pudyn=\"http://www.hp.com/schemas/imaging/con/ledm/productusagedyn/2007/12/11\" xmlns:dd=\"http://www.hp.com/schemas/imaging/con/dictionaries/1.0/\">"
                + "<pudyn:PrinterSubunit><dd:TotalImpressions PEID=\"5082\">" + total + "</dd:TotalImpressions><dd:MonochromeImpressions>" + (total - color) + "</dd:MonochromeImpressions>"
                + "<dd:ColorImpressions>" + color + "</dd:ColorImpressions><dd:SimplexSheets>" + total + "</dd:SimplexSheets></pudyn:PrinterSubunit>"
                + "<pudyn:ScannerEngineSubunit><dd:ScanImages>311</dd:ScanImages></pudyn:ScannerEngineSubunit>"
                + "<pudyn:CopyApplicationSubunit><dd:TotalImpressions>57</dd:TotalImpressions></pudyn:CopyApplicationSubunit></pudyn:ProductUsageDyn>";
        }
        // the HP: four months, a reading every 8 hours, more on weekends, five days with the PC off three weeks ago; the Brother: six weeks
        public static void SeedPages(PageHistoryFile f, DateTime today)
        {
            var rnd = new Random(15);
            Action<string, int, int, int, int, double, bool> seed = (key, days, endTotal, endColor, perDay, colourShare, gap) =>
            {
                var steps = new List<int[]>();   // hours back, pages, colour pages
                for (int h = days * 24; h >= 1; h -= 8)
                {
                    var at = today.AddHours(-h); bool weekend = at.DayOfWeek == DayOfWeek.Saturday || at.DayOfWeek == DayOfWeek.Sunday;
                    int pages = rnd.Next(0, 4) == 0 ? 0 : rnd.Next(0, perDay * (weekend ? 2 : 1) / 2 + 1);
                    steps.Add(new[] { h, pages, (int)Math.Round(pages * colourShare * rnd.NextDouble() * 2) });
                }
                int sum = 0, sumC = 0; foreach (var s in steps) { sum += s[1]; sumC += Math.Min(s[1], s[2]); }
                long total = endTotal - sum, color = endColor - sumC;
                foreach (var s in steps)
                {
                    total += s[1]; color += Math.Min(s[1], s[2]);
                    var at = today.AddHours(-s[0]);
                    if (gap && at > today.AddDays(-22) && at < today.AddDays(-17)) continue;   // the PC was off - no readings
                    PageHistory.Record(f, key, total, endColor >= 0 ? total - color : -1, endColor >= 0 ? color : -1, at);
                }
            };
            seed("HP DeskJet 4100 series", 120, HpPages - 3, HpColorPages - 1, 12, 0.35, true);
            seed(Brother, 42, 8215, -1, 30, 0, false);
        }
    }
}
