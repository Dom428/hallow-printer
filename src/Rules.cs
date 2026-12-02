// Hallow Printer - the rules, kept apart so the tests can check every one:
//  * Duplicates: the same printer added to Windows twice ("HP DeskJet 4100 series (Copy 1)", a WSD twin of a TCP/IP queue, an
//    offline ghost). Which one to keep: the one that works. Clean up removes the others (the queue only - never the driver or port).
//  * Offline fix: which network device is this Windows printer (port address, host name, name, model), did its address change,
//    and what to change: a Standard TCP/IP port at the address it has now (a new port; the old one stays, so it can go back).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HallowPrinter
{
    public class DupGroup
    {
        public PrinterInfo Keep; public readonly List<PrinterInfo> Extra = new List<PrinterInfo>();
        public string Why;
        public IEnumerable<PrinterInfo> All { get { return new[] { Keep }.Concat(Extra); } }
    }

    public static class Duplicates
    {
        // " (Copy 1)" in the languages Windows names copies in, repeated ("(Copy 1) (Copy 2)") and the redirected ones from Remote Desktop
        static readonly Regex CopySuffix = new Regex(@"\s*\((?:Copy|Kopie|Copie|Copia|Kopio|Kopia|Kopi|Cópia)\s*\d+\)\s*$", RegexOptions.IgnoreCase);
        static readonly Regex Redirected = new Regex(@"\s*\(redirected\s*\d+\)\s*$", RegexOptions.IgnoreCase);
        public static string BaseName(string name)
        {
            var n = (name ?? "").Trim(); string before;
            do { before = n; n = CopySuffix.Replace(n, ""); n = Redirected.Replace(n, ""); } while (n != before);
            return n.Trim();
        }
        public static bool IsCopyName(string name) { return CopySuffix.IsMatch(name ?? ""); }
        public static bool IsRedirected(string name) { return Redirected.IsMatch(name ?? ""); }

        // the better one to keep: works > doesn't; then the default, a fixed address over WSD, the plain name, fewer stuck jobs
        public static int Score(PrinterInfo p)
        {
            int s = 0;
            if (!p.Offline) s += 1000;
            if (!p.Problem) s += 200;
            if (p.IsDefault) s += 50;
            if (p.Port == PortKind.Tcp || p.Port == PortKind.Ipp) s += 20; else if (p.Port == PortKind.Usb) s += 15; else if (p.Port == PortKind.Wsd) s += 10;
            if (!IsCopyName(p.Name)) s += 5;
            return s;
        }

        public static List<DupGroup> Find(IList<PrinterInfo> printers)
        {
            var real = printers.Where(p => !p.Virtual && !IsRedirected(p.Name) && !(p.Name ?? "").StartsWith(@"\\")).ToList();
            int n = real.Count; var parent = Enumerable.Range(0, n).ToArray();
            Func<int, int> root = null; root = i => parent[i] == i ? i : (parent[i] = root(parent[i]));
            Action<int, int> join = (a, b) => { a = root(a); b = root(b); if (a != b) parent[b] = a; };
            Func<string, string> norm = s => (s ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    var a = real[i]; var b = real[j];
                    bool sameDriver = norm(a.Driver) == norm(b.Driver) && norm(a.Driver).Length > 0;
                    // the same name once the "(Copy n)" is off, and the same driver
                    if (sameDriver && norm(BaseName(a.Name)) == norm(BaseName(b.Name))) { join(i, j); continue; }
                    // two queues for the same address
                    if (sameDriver && a.PortHost != null && norm(a.PortHost) == norm(b.PortHost)) { join(i, j); continue; }
                    // a "(Copy n)" whose base is the other one's name, even with another driver version
                    if (IsCopyName(a.Name) && norm(BaseName(a.Name)) == norm(b.Name) || IsCopyName(b.Name) && norm(BaseName(b.Name)) == norm(a.Name)) join(i, j);
                }
            var groups = new List<DupGroup>();
            foreach (var g in Enumerable.Range(0, n).GroupBy(i => root(i)).Where(g => g.Count() > 1))
            {
                var members = g.Select(i => real[i]).OrderByDescending(Score).ThenBy(p => p.Name.Length).ToList();
                var d = new DupGroup { Keep = members[0] }; d.Extra.AddRange(members.Skip(1));
                d.Why = Explain(d);
                groups.Add(d);
            }
            return groups;
        }
        static string Explain(DupGroup d)
        {
            var k = d.Keep; var x = d.Extra;
            var head = "Windows has this printer " + (x.Count == 1 ? "twice" : (x.Count + 1) + " times") + ".";
            var off = x.Where(p => p.Offline).ToList();
            string which;
            if (!k.Offline && off.Count == x.Count) which = " " + Quote(x) + (x.Count == 1 ? " is" : " are") + " offline; \"" + k.Name + "\" works.";
            else if (!k.Offline) which = " \"" + k.Name + "\" works best (" + k.PortWords + ").";
            else which = " None of them reaches the printer right now - keep \"" + k.Name + "\" and use Fix offline on it.";
            return head + which + " Print jobs sent to a duplicate can get stuck, and apps may pick the wrong one.";
        }
        static string Quote(List<PrinterInfo> l) { return string.Join(", ", l.Select(p => "\"" + p.Name + "\"")); }
        // printers named "(Copy n)" with no twin left (the original was removed): fine to keep - the name can be tidied
        public static List<PrinterInfo> LoneCopies(IList<PrinterInfo> printers, IList<DupGroup> groups)
        {
            var inGroups = new HashSet<PrinterInfo>(groups.SelectMany(g => g.All));
            return printers.Where(p => !p.Virtual && IsCopyName(p.Name) && !inGroups.Contains(p) && !printers.Any(o => o != p && string.Equals(o.Name, BaseName(p.Name), StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }

    public class FixAdvice
    {
        public Found Device;           // the printer on the network (null = not found)
        public string Current;         // where Windows sends jobs now (an address / name, or null for WSD / USB)
        public bool AddressChanged;    // the printer answers somewhere else than Windows' port
        public bool CanRepoint;        // a Standard TCP/IP port at Device's address would fix it
        public int RawPort = 9100, Protocol = 1;
        public string Headline, Detail;
    }

    public static class OfflineFix
    {
        // which device on the network this Windows printer is (null = none of them). Rules, in order:
        //  1. the port's address is the device's address or host name
        //  2. the queue's name has the device's network name in it ("hp4a2b9c (HP DeskJet ...)" <-> HP4A2B9C.local)
        //  3. the model matches, and only one device on the network has that model
        public static Found Match(PrinterInfo p, IList<Found> found)
        {
            if (p == null || found == null || found.Count == 0) return null;
            Func<string, string> host = s => (s ?? "").Trim().TrimEnd('.').ToLowerInvariant().Replace(".local", "");
            if (!string.IsNullOrEmpty(p.PortHost))
            {
                var h = host(p.PortHost);
                var hit = found.FirstOrDefault(f => f.Ip != null && f.Ip == p.PortHost.Trim() || host(f.Host) == h);
                if (hit != null) return hit;
            }
            var token = Regex.Match(p.Name ?? "", @"^[A-Za-z0-9][A-Za-z0-9-]{3,}").Value.ToLowerInvariant();
            if (token.Length >= 5 && Regex.IsMatch(token, @"\d"))
            {
                var hit = found.FirstOrDefault(f => host(f.Host).Contains(token) || (f.Name ?? "").ToLowerInvariant().Replace(" ", "").Contains(token) || (f.Instance ?? "").ToLowerInvariant().Contains("[" + token.Substring(Math.Max(0, token.Length - 6)) + "]"));
                if (hit != null) return hit;
            }
            var model = ModelKey(p.Driver) ?? ModelKey(Duplicates.BaseName(p.Name));
            if (model != null)
            {
                var same = found.Where(f => ModelKey(f.Model) == model || ModelKey(f.Name) == model).ToList();
                if (same.Count == 1) return same[0];
            }
            return null;
        }
        // "HP DeskJet 4100 series" / "HP DeskJet 4100 series [4A2B9C]" / "HP DESKJET 4100" -> "hp deskjet 4100"
        public static string ModelKey(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var t = Regex.Replace(s.ToLowerInvariant(), @"\[.*?\]|\(.*?\)|\bseries\b|\bpcl\s*\d*\b|\bps\b|\bclass driver\b|\bprinter\b", " ");
            t = Regex.Replace(t, @"[^a-z0-9]+", " ").Trim();
            var m = Regex.Match(t, @"^(.*?\d{3,})");   // up to the model number
            t = m.Success ? m.Groups[1].Value : t;
            return t.Length >= 4 ? t : null;
        }

        public static FixAdvice Advise(PrinterInfo p, IList<Found> found)
        {
            var a = new FixAdvice { Device = Match(p, found), Current = p.PortHost };
            if (!p.NetworkPort && p.Port != PortKind.Other)
            {
                a.Headline = p.Port == PortKind.Usb ? "It's connected with a USB cable" : "This one isn't a network printer";
                a.Detail = p.Port == PortKind.Usb ? "Check the cable and that the printer is on. Restarting the Print Spooler below often wakes a stuck USB queue." : "Nothing to find on the network.";
                return a;
            }
            if (a.Device == null)
            {
                a.Headline = "The printer didn't answer on the network";
                a.Detail = "Is it switched on and on the same Wi-Fi as this PC? Printers drop off Wi-Fi after a router restart: on the printer's panel, check the Wi-Fi light or reconnect it (its Wi-Fi setup), then press Look again.";
                return a;
            }
            var d = a.Device; var now = d.Ip ?? d.Host;
            if (d.Ports.ContainsKey("_pdl-datastream._tcp")) { a.RawPort = d.Ports["_pdl-datastream._tcp"]; a.Protocol = 1; }
            else if (d.Ports.ContainsKey("_printer._tcp") && !d.Ports.ContainsKey("_ipp._tcp")) { a.RawPort = 515; a.Protocol = 2; }
            if (p.Port == PortKind.Tcp || p.Port == PortKind.Ipp)
            {
                var same = p.PortHost != null && (string.Equals(p.PortHost.Trim(), d.Ip, StringComparison.OrdinalIgnoreCase) || string.Equals(p.PortHost.Trim().TrimEnd('.'), (d.Host ?? "").TrimEnd('.'), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.PortHost.Trim().Replace(".local", ""), (d.Host ?? "").Replace(".local", "").TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
                if (same)
                {
                    a.Headline = "Windows already points at the right address";
                    a.Detail = "The printer answers at " + now + ", the same address Windows uses. " + (p.WorkOffline ? "Windows was told to \"Use printer offline\" - turning that off brings it back." : "Restarting the Print Spooler usually wakes the queue up.");
                    return a;
                }
                a.AddressChanged = true; a.CanRepoint = d.Ip != null;
                a.Headline = "The printer's address changed";
                a.Detail = "Windows sends to " + (p.PortHost ?? p.PortName) + ", but the printer now answers at " + now + " (routers hand out new addresses now and then). Pointing Windows at " + now + " fixes it.";
                return a;
            }
            // WSD and others: the address isn't visible, but WSD queues are the ones that go "offline" for no reason
            a.CanRepoint = d.Ip != null;
            a.Headline = "Found it on the network at " + now;
            a.Detail = (p.Port == PortKind.Wsd ? "Windows found this printer by WSD, which loses it when the printer wakes up or gets a new address. " : "")
                + "A Standard TCP/IP port at " + now + " is the steady way: Windows sends straight to that address. The old port stays, so you can switch back.";
            return a;
        }
    }
}
