// Hallow Printer - what needs a look: ink or toner low / empty, out of paper, a jam or an open door, a printer Windows can't reach,
// a duplicate queue. The Printers page lists them all; the tray says each new one once (quiet, one balloon, never while a game
// runs - it waits until the game ends), for the kinds switched on in Settings > Alerts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowPrinter
{
    public class Alert { public string Key, Kind, Text, Printer; public bool Red, Notify = true; }

    public static class Alerts
    {
        public static List<Alert> From(PrinterSettings s, IList<PrinterInfo> printers, IDictionary<string, DeviceReport> reports, IList<DupGroup> dups)
        {
            var l = new List<Alert>();
            foreach (var p in printers.Where(x => !x.Virtual))
            {
                var short1 = Short(p.Name);
                DeviceReport r; reports.TryGetValue(p.Name, out r);
                var extra = dups.Any(g => g.Extra.Contains(p));   // a duplicate queue: its printer is announced once, through the queue that's kept
                if (r != null && r.Ok && !extra)
                {
                    foreach (var sup in r.Supplies)
                    {
                        if (sup.Empty) l.Add(new Alert { Key = "ink:" + p.Name + ":" + sup.Name + ":empty", Kind = "ink", Red = true, Printer = p.Name, Text = short1 + ": " + sup.Name + " is empty." });
                        else if (sup.Low(s.LowInkPercent)) l.Add(new Alert { Key = "ink:" + p.Name + ":" + sup.Name + ":low", Kind = "ink", Printer = p.Name, Text = short1 + ": " + sup.Name + " is low (" + sup.Level + ")." });
                    }
                    if (r.PaperOut) l.Add(new Alert { Key = "paper:" + p.Name, Kind = "paper", Red = true, Printer = p.Name, Text = short1 + " is out of paper." });
                    if (r.Jammed) l.Add(new Alert { Key = "jam:" + p.Name, Kind = "paper", Red = true, Printer = p.Name, Text = short1 + " has a paper jam." });
                    if (r.DoorOpen) l.Add(new Alert { Key = "door:" + p.Name, Kind = "paper", Printer = p.Name, Text = short1 + ": a door or cover is open." });
                }
                else if (p.ErrorState == 4 && !extra) l.Add(new Alert { Key = "paper:" + p.Name, Kind = "paper", Red = true, Printer = p.Name, Text = short1 + " is out of paper." });
                if (p.Offline && !extra)
                    l.Add(new Alert { Key = "offline:" + p.Name, Kind = "offline", Printer = p.Name, Text = short1 + (p.WorkOffline ? " is set to \"Use printer offline\"." : " is offline - Windows can't reach it.") });
            }
            foreach (var g in dups)
                l.Add(new Alert { Key = "dup:" + g.Keep.Name, Kind = "dup", Notify = false, Printer = g.Keep.Name, Text = "\"" + Short(g.Keep.Name) + "\" is in Windows " + (g.Extra.Count == 1 ? "twice" : (g.Extra.Count + 1) + " times") + " - Clean up removes the extra " + (g.Extra.Count == 1 ? "one" : "ones") + "." });
            return l;
        }
        // "hp4a2b9c (HP DeskJet 4100 series)" -> "HP DeskJet 4100 series"; long names cut
        public static string Short(string name)
        {
            var n = Duplicates.BaseName(name ?? "");
            var m = System.Text.RegularExpressions.Regex.Match(n, @"^\S+\s+\((.+)\)$");
            if (m.Success) n = m.Groups[1].Value;
            return n.Length > 48 ? n.Substring(0, 46) + "..." : n;
        }
        public static bool KindOn(PrinterSettings s, string kind)
        {
            switch (kind) { case "ink": return s.AlertInk; case "paper": return s.AlertPaper; case "offline": return s.AlertOffline; case "buy": return s.AlertBuy && s.AlertInk; }
            return false;
        }
        // the tray text for alerts that weren't announced yet (null = nothing new). While a game runs nothing is said and nothing is
        // marked as said, so it comes after the game.
        public static string Notice(PrinterSettings s, List<Alert> now, bool game)
        {
            var on = now.Where(a => a.Notify && KindOn(s, a.Kind)).ToList();
            var said = new HashSet<string>((s.LastAlertKeys ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
            var fresh = on.Where(a => !said.Contains(a.Key)).ToList();
            if (game) return null;
            var keys = string.Join("\n", on.Select(a => a.Key).OrderBy(k => k, StringComparer.Ordinal));
            if (keys != (s.LastAlertKeys ?? "")) { s.LastAlertKeys = keys; s.Save(); }
            if (fresh.Count == 0) return null;
            var first = fresh.OrderByDescending(a => a.Red).First().Text;
            return fresh.Count == 1 ? first : fresh.Count + " things on your printers need a look. " + first;
        }
    }
}
