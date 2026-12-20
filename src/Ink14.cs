// Hallow Printer 1.4 - "is this cartridge really working?" A printer only reports an estimated level, so a cartridge can print
// nothing at 20% (the DeskJet's black on 20 Dec 2026). After a print quality report or a cleaning, the Ink card asks how the page
// came out; "Black faint or missing" / "Colour faint or missing" marks those cartridges, and the card says plainly that they're
// probably empty or dried out - until a new cartridge is noticed (the level jumps up, ink history) or you click "It's fixed".
// Kept in settings.json (printer key, cartridge name, when) - this PC only, never in status.json beyond a count.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowPrinter
{
    public class InkMark { public string Key, Supply, At; }   // 1.4: a cartridge seen printing faint (InkHistory key, supply name, ISO time)

    public partial class Controller
    {
        public string AskPageKey; public DateTime AskPageUntil;   // the printer whose test page we'd like to hear about (for 2 hours)

        public static bool IsBlack(Supply s)
        {
            if (s == null) return false;
            var n = (s.Name ?? "").ToLowerInvariant();
            // whole words: "Black Cartridge" has "tri" inside "cartridge"
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"\btri[- ]?colou?r|\bcolou?r\b|\bcyan\b|\bmagenta\b|\byellow\b|\bcmy\b")) return false;
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"\bblack\b|\bnoir\b|\bschwarz\b|\bpb?k\b|^k$")) return true;
            return s.Colors.Count == 1 && (s.Colors[0] ?? "").Trim().ToUpperInvariant() == "#000000";
        }
        string KeyFor(string printer) { DeviceReport rep; return R.Reports.TryGetValue(printer, out rep) && rep != null ? InkHistory.Key(printer, rep) : printer; }
        public bool AskingAboutPage(string printer) { return AskPageKey != null && AskPageKey == KeyFor(printer) && Now() < AskPageUntil; }
        void AskAboutPage(string printer) { AskPageKey = KeyFor(printer); AskPageUntil = Now().AddHours(2); }

        public InkMark MarkFor(string printer, Supply s)
        {
            if (S.InkMarks == null || s == null) return null; var k = KeyFor(printer);
            return S.InkMarks.FirstOrDefault(m => m.Key == k && string.Equals(m.Supply, s.Name, StringComparison.OrdinalIgnoreCase));
        }
        // the answer to "How did the page come out?": "black" | "colour" | "fine"
        public void PageCameOut(string printer, string answer)
        {
            DeviceReport rep; R.Reports.TryGetValue(printer, out rep); var k = KeyFor(printer); var name = Alerts.Short(printer);
            AskPageKey = null;
            if (S.InkMarks == null) S.InkMarks = new List<InkMark>();
            if (answer == "fine")
            {
                S.InkMarks.RemoveAll(m => m.Key == k); S.Save();
                Say("Good - " + name + " prints fine. If a page from an app still comes out faint, look at that app's print settings (\"Print in black and white\", draft or ink saver)."); Refresh(false); return;
            }
            var supplies = rep == null ? new List<Supply>() : rep.Supplies.Where(s => answer == "black" ? IsBlack(s) : !IsBlack(s)).ToList();
            foreach (var s in supplies)
                if (MarkFor(printer, s) == null) S.InkMarks.Add(new InkMark { Key = k, Supply = s.Name, At = InkHistory.Iso(Now()) });
            if (S.InkMarks.Count > 40) S.InkMarks.RemoveRange(0, S.InkMarks.Count - 40);
            S.Save();
            var which = answer == "black" ? "black" : "colour";
            Say(supplies.Count == 0 ? "Noted." : "Noted - the " + which + " cartridge is probably empty or dried out, whatever its level says. Another cleaning won't bring it back; a new cartridge will. Hallow Printer notices when it's in.");
            Refresh(false);
        }
        public void InkFixed(string printer, Supply s)
        {
            var m = MarkFor(printer, s); if (m == null) return;
            S.InkMarks.Remove(m); S.Save(); Say("Marked as working again."); Refresh(false);
        }
        // after each look: a new cartridge (ink history saw the level jump up after the mark) clears its mark
        void ClearReplaced()
        {
            if (S.InkMarks == null || S.InkMarks.Count == 0 || InkHist == null) return;
            int before = S.InkMarks.Count;
            S.InkMarks.RemoveAll(m =>
            {
                var t = InkHistory.Find(InkHist, m.Key, m.Supply); if (t == null) return false;
                var ch = InkHistory.Parse(t.Changed); var at = InkHistory.Parse(m.At);
                return ch != null && at != null && ch.Value > at.Value;
            });
            if (S.InkMarks.Count != before) S.Save();
        }
        public int SuspectCount() { return S.InkMarks == null ? 0 : S.InkMarks.Count; }
    }
}
