// Hallow Printer 1.1 - "Tidy up printers": every duplicate queue at once ("HP DeskJet 4100 series (Copy 1)", a WSD twin, an
// offline ghost). One dialog lists exactly what goes and what stays - per printer - and nothing happens without "Remove". Only the
// extra print queues go (the same rules as Clean up: the one that works is kept, the driver, the port and the printer itself are
// never touched); a kept "(Copy 1)" gets its plain name back once the original's name is free. Windows asks for admin at most once.
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowPrinter
{
    public static class Tidy
    {
        // the steps for every group: remove the extras, then rename kept copies (renames last, after the names are free)
        public static List<AdminStep> Steps(IList<DupGroup> groups, out List<string> renamed)
        {
            var steps = new List<AdminStep>(); renamed = new List<string>();
            var keep = new HashSet<string>(groups.Select(g => g.Keep.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups)
                foreach (var p in g.Extra)
                    if (!keep.Contains(p.Name) && !steps.Any(s => s.Kind == "remove" && string.Equals(s.Printer, p.Name, StringComparison.OrdinalIgnoreCase)))
                        steps.Add(new AdminStep { Kind = "remove", Printer = p.Name });
            foreach (var g in groups)
            {
                var baseName = Duplicates.BaseName(g.Keep.Name);
                if (Duplicates.IsCopyName(g.Keep.Name) && g.Extra.Any(p => p.Name == baseName) && Printers.ValidNewName(baseName))
                {
                    steps.Add(new AdminStep { Kind = "rename", Printer = g.Keep.Name, NewName = baseName }); renamed.Add(baseName);
                }
            }
            return steps;
        }
        // the dialog's text: per printer, what stays and what goes
        public static string Text(IList<DupGroup> groups)
        {
            var parts = new List<string>();
            foreach (var g in groups)
            {
                var baseName = Duplicates.BaseName(g.Keep.Name);
                bool rename = Duplicates.IsCopyName(g.Keep.Name) && g.Extra.Any(p => p.Name == baseName) && Printers.ValidNewName(baseName);
                parts.Add(Alerts.Short(g.Keep.Name) + ":\n  Keep  \"" + g.Keep.Name + "\" (" + g.Keep.Plain + ")" + (rename ? ", renamed to \"" + baseName + "\"" : "") + "\n"
                    + string.Join("\n", g.Extra.Select(p => "  Remove  \"" + p.Name + "\" (" + p.Plain + ")")));
            }
            return string.Join("\n\n", parts)
                + "\n\nOnly the extra print queues go: drivers, ports and the printers themselves aren't touched, and nothing is deleted from your PC. "
                + (groups.Any(g => g.Extra.Any(p => p.Jobs > 0)) ? "Their waiting print jobs are cancelled with them. " : "")
                + "Windows may ask for admin once. To get one back: Windows Settings > Bluetooth & devices > Printers & scanners > Add device.";
        }
    }

    public partial class Controller
    {
        public string TidyUp()
        {
            if (Busy) return "busy";
            var groups = R.Dups.ToList(); if (groups.Count == 0) return "nothing to tidy";
            List<string> renamed; var steps = Tidy.Steps(groups, out renamed);
            int n = steps.Count(s => s.Kind == "remove"); if (n == 0) return "nothing to tidy";
            if (!Ask.Confirm(Win, "Tidy up printers: remove " + (n == 1 ? "1 duplicate" : n + " duplicates") + "?", Tidy.Text(groups), n == 1 ? "Remove the duplicate" : "Remove " + n + " duplicates", "Keep them all", AskTone.Danger)) return "declined";
            RunChange("tidying up", steps, res =>
            {
                var s = Summary(res);
                Say(s ?? "Tidied up - " + (n == 1 ? "1 duplicate" : n + " duplicates") + " removed" + (renamed.Count > 0 ? ", and " + string.Join(", ", renamed.Select(x => "\"" + x + "\"")) + " has its plain name back" : "") + ".");
            });
            return null;
        }
    }
}
