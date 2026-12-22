// Hallow Printer - what a printer says about itself (from IPP or SNMP): its state, the reasons in plain words, and each ink or
// toner supply with its level and colour.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HallowPrinter
{
    public class Supply
    {
        public const int UnknownLevel = -1, SomeLeft = -3;
        public string Name, Kind;                        // Kind: "ink-cartridge", "toner", ... (IPP marker-types / SNMP supply type)
        public int Percent = UnknownLevel;               // 0-100, or UnknownLevel / SomeLeft
        public int LowPercent = -1;                      // the printer's own "low" mark (IPP marker-low-levels), -1 = not given
        public List<string> Colors = new List<string>(); // "#RRGGBB" each; a tri-colour cartridge has three
        public bool Known { get { return Percent >= 0; } }
        public bool Low(int threshold) { return Known && (Percent <= Math.Max(threshold, LowPercent) || Percent <= 0); }
        public bool Empty { get { return Known && Percent <= 0; } }
        public string Level { get { return Percent >= 0 ? Percent + "%" : Percent == SomeLeft ? "some left" : "unknown"; } }

        // "#00FFFF" or "#00FFFF#FF00FF#FFFF00" (IPP marker-colors); "none" / "" = no colours
        public static List<string> ParseColors(string s)
        {
            var l = new List<string>();
            if (string.IsNullOrWhiteSpace(s)) return l;
            foreach (var p in s.Split(new[] { '#' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var h = p.Trim(); int dummy;
                if (h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out dummy)) l.Add("#" + h.ToUpperInvariant());
            }
            return l;
        }
        // from a name like "Tri-color ink", "Cyan Cartridge", "Black toner" (SNMP has no colour codes of its own, only names)
        public static List<string> GuessColors(string name)
        {
            var n = (name ?? "").ToLowerInvariant(); var l = new List<string>();
            if (n.Contains("tri") || n.Contains("cmy") || n.Contains("color") && !n.Contains("black") || n.Contains("colour") && !n.Contains("black"))
            { l.Add("#00FFFF"); l.Add("#FF00FF"); l.Add("#FFFF00"); return l; }
            if (n.Contains("photo black") || n.Contains("black") || n.Contains("noir") || n.Contains("schwarz") || n.Contains("bk") && n.Length < 6) l.Add("#000000");
            else if (n.Contains("light cyan")) l.Add("#80FFFF");
            else if (n.Contains("light magenta")) l.Add("#FF80FF");
            else if (n.Contains("cyan")) l.Add("#00FFFF");
            else if (n.Contains("magenta")) l.Add("#FF00FF");
            else if (n.Contains("yellow")) l.Add("#FFFF00");
            else if (n.Contains("gray") || n.Contains("grey")) l.Add("#808080");
            return l;
        }
        public static string ColorWord(string hex)
        {
            switch ((hex ?? "").ToUpperInvariant())
            {
                case "#000000": return "black"; case "#00FFFF": return "cyan"; case "#FF00FF": return "magenta"; case "#FFFF00": return "yellow";
                case "#80FFFF": return "light cyan"; case "#FF80FF": return "light magenta"; case "#808080": return "grey";
            }
            return "colour";
        }
    }

    public class DeviceReport
    {
        public string Source;                         // "IPP" or "SNMP"
        public string Name, Model, Location, State, Message, MoreInfo, Uuid, Error;
        public readonly List<string> Reasons = new List<string>();      // IPP printer-state-reasons keywords (also made from SNMP's error bits)
        public readonly List<string> MediaReady = new List<string>();
        public readonly List<Supply> Supplies = new List<Supply>();
        public DateTime When;
        public long PagesTotal = -1, PagesMono = -1, PagesColor = -1;   // 1.5: the printer's page counters (-1 = it didn't say)
        public bool Ok { get { return Error == null; } }
        public bool Has(string reason) { return Reasons.Any(r => Base(r) == reason); }
        public bool PaperOut { get { return Has("media-empty") || Has("media-needed") || Has("input-tray-empty"); } }
        public bool Jammed { get { return Has("media-jam"); } }
        public bool DoorOpen { get { return Has("door-open") || Has("cover-open"); } }
        public bool Offline { get { return Has("offline") || Has("shutdown"); } }
        // "media-empty-error" -> "media-empty"
        public static string Base(string reason)
        {
            var r = (reason ?? "").Trim().ToLowerInvariant();
            foreach (var suf in new[] { "-report", "-warning", "-error" }) if (r.EndsWith(suf)) { r = r.Substring(0, r.Length - suf.Length); break; }
            return r;
        }
        // the reasons in plain words (unknown ones are left out; "none" / "paused" handled by the caller)
        public static string Plain(string reason)
        {
            switch (Base(reason))
            {
                case "media-empty": case "media-needed": case "input-tray-empty": return "Out of paper - put paper in the tray";
                case "media-low": return "Paper is running low";
                case "media-jam": return "Paper jam - open the printer and pull the sheet out gently";
                case "door-open": case "cover-open": return "A door or cover is open";
                case "marker-supply-empty": case "toner-empty": return "A cartridge is empty";
                case "marker-supply-low": case "toner-low": return "Ink or toner is low";
                case "marker-supply-missing": case "cartridge-missing": return "A cartridge is missing or not seated";
                case "marker-waste-full": case "marker-waste-almost-full": return "The waste ink / toner box is (almost) full";
                case "output-area-full": case "output-area-almost-full": return "The output tray is full";
                case "offline": return "The printer says it's offline";
                case "shutdown": return "The printer is shutting down";
                case "paused": return "Paused on the printer";
                case "spool-area-full": return "The printer's memory is full";
                case "service-requested": case "other": return "The printer needs attention (see its screen)";
                case "input-tray-missing": return "The paper tray is missing";
                case "connecting-to-device": return "Connecting...";
                case "cleaning-in-progress": return "Cleaning the print head";
            }
            return null;
        }
        public List<string> PlainReasons()
        {
            var l = new List<string>();
            foreach (var r in Reasons) { var p = Plain(r); if (p != null && !l.Contains(p)) l.Add(p); }
            return l;
        }
    }
}
