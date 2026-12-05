// Hallow Printer - finding printers and scanners on the home network with multicast DNS / DNS-SD (RFC 6762 / 6763), written by
// hand: one question ("who offers _ipp._tcp, _ipps._tcp, _uscan._tcp ...?") sent to 224.0.0.251:5353 from an ordinary UDP port,
// so printers answer straight back to us (the "one-shot" query of RFC 6762 6.7) and Windows' own mDNS stays untouched. The answers
// carry each device's name, host name, address, ports and a few TXT keys (model, resource path, UUID, its own web page).
// Read only - it asks, it never announces anything.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace HallowPrinter
{
    public class DnsRecord
    {
        public string Name; public int Type; public int Class; public uint Ttl;
        public string Target;                      // PTR: the instance; SRV: the host; A / AAAA: the address; CNAME
        public int Port, Priority, Weight;         // SRV
        public Dictionary<string, string> Txt;     // TXT: key=value (keys lower case)
        public override string ToString() { return Name + " " + Type + " " + Target + (Port > 0 ? ":" + Port : ""); }
    }

    public static class DnsWire
    {
        public const int A = 1, PTR = 12, TXT = 16, AAAA = 28, SRV = 33, ANY = 255;

        // ---------------------------------------------------------------- writing
        static void W16(Stream o, int v) { o.WriteByte((byte)(v >> 8)); o.WriteByte((byte)v); }
        static void W32(Stream o, uint v) { W16(o, (int)(v >> 16)); W16(o, (int)(v & 0xFFFF)); }
        public static void WriteName(Stream o, string name)
        {
            foreach (var label in (name ?? "").TrimEnd('.').Split('.'))
            {
                if (label.Length == 0) continue;
                var b = Encoding.UTF8.GetBytes(label); if (b.Length > 63) throw new FormatException("label too long");
                o.WriteByte((byte)b.Length); o.Write(b, 0, b.Length);
            }
            o.WriteByte(0);
        }
        // a query for each name (QU bit: "answer me directly" - also what a one-shot querier gets anyway)
        public static byte[] Query(ushort id, IEnumerable<string> names, int qtype, bool unicastResponse)
        {
            var o = new MemoryStream(); var list = names.ToList();
            W16(o, id); W16(o, 0); W16(o, list.Count); W16(o, 0); W16(o, 0); W16(o, 0);
            foreach (var n in list) { WriteName(o, n); W16(o, qtype); W16(o, (unicastResponse ? 0x8000 : 0) | 1); }
            return o.ToArray();
        }
        // a response with these records (the tests' fake printers and --snap use it)
        public static byte[] Response(ushort id, IList<DnsRecord> answers, IList<DnsRecord> additional)
        {
            var o = new MemoryStream();
            W16(o, id); W16(o, 0x8400); W16(o, 0); W16(o, answers.Count); W16(o, 0); W16(o, additional == null ? 0 : additional.Count);
            foreach (var r in answers.Concat(additional ?? new List<DnsRecord>()))
            {
                WriteName(o, r.Name); W16(o, r.Type); W16(o, r.Class == 0 ? 1 : r.Class); W32(o, r.Ttl == 0 ? 120 : r.Ttl);
                var d = new MemoryStream();
                if (r.Type == PTR) WriteName(d, r.Target);
                else if (r.Type == SRV) { W16(d, r.Priority); W16(d, r.Weight); W16(d, r.Port); WriteName(d, r.Target); }
                else if (r.Type == A || r.Type == AAAA) { var b = IPAddress.Parse(r.Target).GetAddressBytes(); d.Write(b, 0, b.Length); }
                else if (r.Type == TXT)
                {
                    foreach (var kv in r.Txt ?? new Dictionary<string, string>()) { var b = Encoding.UTF8.GetBytes(kv.Value == null ? kv.Key : kv.Key + "=" + kv.Value); d.WriteByte((byte)Math.Min(255, b.Length)); d.Write(b, 0, Math.Min(255, b.Length)); }
                    if (d.Length == 0) d.WriteByte(0);
                }
                W16(o, (int)d.Length); d.WriteTo(o);
            }
            return o.ToArray();
        }

        // ---------------------------------------------------------------- reading (throws FormatException on anything broken)
        static int R16(byte[] b, int p) { if (p + 2 > b.Length) throw new FormatException("cut short"); return b[p] << 8 | b[p + 1]; }
        // a name with compression pointers (each pointer must go backwards, at most 64 jumps - no loops)
        public static string ReadName(byte[] b, ref int pos)
        {
            var labels = new List<string>(); int p = pos; bool jumped = false; int jumps = 0;
            while (true)
            {
                if (p >= b.Length) throw new FormatException("name cut short");
                int len = b[p];
                if (len == 0) { p++; break; }
                if ((len & 0xC0) == 0xC0)
                {
                    int target = R16(b, p) & 0x3FFF;
                    if (target >= p || ++jumps > 64) throw new FormatException("bad name pointer");
                    if (!jumped) pos = p + 2;
                    jumped = true; p = target; continue;
                }
                if ((len & 0xC0) != 0) throw new FormatException("bad label");
                if (p + 1 + len > b.Length) throw new FormatException("label cut short");
                labels.Add(Encoding.UTF8.GetString(b, p + 1, len)); p += 1 + len;
                if (labels.Count > 128) throw new FormatException("name too long");
            }
            if (!jumped) pos = p;
            return string.Join(".", labels);
        }
        public static List<DnsRecord> Parse(byte[] b)
        {
            if (b == null || b.Length < 12) throw new FormatException("too short for DNS");
            int qd = R16(b, 4), an = R16(b, 6), ns = R16(b, 8), ar = R16(b, 10);
            int p = 12;
            for (int i = 0; i < qd; i++) { ReadName(b, ref p); p += 4; if (p > b.Length) throw new FormatException("question cut short"); }
            var l = new List<DnsRecord>();
            for (int i = 0; i < an + ns + ar; i++)
            {
                var r = new DnsRecord { Name = ReadName(b, ref p) };
                r.Type = R16(b, p); r.Class = R16(b, p + 2) & 0x7FFF; r.Ttl = (uint)(R16(b, p + 4) << 16 | R16(b, p + 6)); int len = R16(b, p + 8); p += 10;
                if (p + len > b.Length) throw new FormatException("record cut short");
                int dp = p; int end = p + len;
                if (r.Type == PTR) r.Target = ReadName(b, ref dp);
                else if (r.Type == SRV) { r.Priority = R16(b, dp); r.Weight = R16(b, dp + 2); r.Port = R16(b, dp + 4); dp += 6; r.Target = ReadName(b, ref dp); }
                else if (r.Type == A && len == 4) r.Target = new IPAddress(new[] { b[p], b[p + 1], b[p + 2], b[p + 3] }).ToString();
                else if (r.Type == AAAA && len == 16) { var x = new byte[16]; Buffer.BlockCopy(b, p, x, 0, 16); r.Target = new IPAddress(x).ToString(); }
                else if (r.Type == TXT)
                {
                    r.Txt = new Dictionary<string, string>();
                    while (dp < end)
                    {
                        int sl = b[dp++]; if (dp + sl > end) throw new FormatException("TXT cut short");
                        var s = Encoding.UTF8.GetString(b, dp, sl); dp += sl; if (s.Length == 0) continue;
                        int eq = s.IndexOf('='); var k = (eq < 0 ? s : s.Substring(0, eq)).ToLowerInvariant();
                        if (!r.Txt.ContainsKey(k)) r.Txt[k] = eq < 0 ? "" : s.Substring(eq + 1);   // the first one wins (RFC 6763 6.4)
                    }
                }
                p = end; l.Add(r);
            }
            return l;
        }
    }

    // one printer / scanner as the network describes it
    public class Found
    {
        public string Instance, Host, Ip, Model, Uuid, AdminUrl, Note, ResourcePath, ScanPath;
        public readonly Dictionary<string, int> Ports = new Dictionary<string, int>();   // service ("_ipp._tcp") -> port
        public readonly Dictionary<string, string> Txt = new Dictionary<string, string>();
        public bool Prints { get { return Ports.ContainsKey("_ipp._tcp") || Ports.ContainsKey("_ipps._tcp") || Ports.ContainsKey("_pdl-datastream._tcp") || Ports.ContainsKey("_printer._tcp") || Ports.ContainsKey("_wsd"); } }
        public readonly List<string> Via = new List<string>();   // 1.1: how it was found: "mDNS", "WS-Discovery", "address"
        public bool Scans { get { return Ports.ContainsKey("_uscan._tcp") || Ports.ContainsKey("_uscans._tcp"); } }
        public string Name { get { var i = Instance ?? ""; var cut = i.IndexOf("._"); return cut > 0 ? i.Substring(0, cut) : i; } }
        public string Address { get { return Ip ?? Host; } }
        public string IppUri
        {
            get
            {
                int p; if (Ports.TryGetValue("_ipp._tcp", out p)) return Ipp.PrinterUri(Address, p, ResourcePath, false);
                if (Ports.TryGetValue("_ipps._tcp", out p)) return Ipp.PrinterUri(Address, p, ResourcePath, true);
                return Address == null ? null : Ipp.PrinterUri(Address, 631, "ipp/print", false);
            }
        }
        public string EsclBase
        {
            get
            {
                int p; var rs = (ScanPath ?? "eSCL").Trim('/'); if (rs.Length == 0) rs = "eSCL";
                if (Ports.TryGetValue("_uscan._tcp", out p)) return "http://" + Net.HostForUrl(Address) + ":" + p + "/" + rs;
                if (Ports.TryGetValue("_uscans._tcp", out p)) return "https://" + Net.HostForUrl(Address) + ":" + p + "/" + rs;
                return null;
            }
        }
    }

    public interface IMdns { List<DnsRecord> Browse(IList<string> services, int ms); }

    public static class Discovery
    {
        public static readonly string[] Services = { "_ipp._tcp", "_ipps._tcp", "_uscan._tcp", "_uscans._tcp", "_pdl-datastream._tcp", "_printer._tcp" };

        // the records -> one Found per device (grouped by host name; PTR -> SRV -> host -> A, TXT on the instance)
        public static List<Found> Assemble(IEnumerable<DnsRecord> records)
        {
            var recs = records.ToList();
            Func<string, string> key = s => (s ?? "").TrimEnd('.').ToLowerInvariant();
            var byHost = new Dictionary<string, Found>();
            var addr = new Dictionary<string, string>();
            foreach (var r in recs.Where(x => x.Type == DnsWire.A && x.Target != null)) if (!addr.ContainsKey(key(r.Name))) addr[key(r.Name)] = r.Target;
            foreach (var r in recs.Where(x => x.Type == DnsWire.AAAA && x.Target != null)) if (!addr.ContainsKey(key(r.Name))) addr[key(r.Name)] = r.Target;
            var instances = recs.Where(x => x.Type == DnsWire.PTR && x.Target != null).Select(x => new { Service = ServiceOf(x.Name), Instance = x.Target }).Where(x => x.Service != null).ToList();
            // an SRV without its PTR still counts (some printers answer with the SRV only)
            foreach (var s in recs.Where(x => x.Type == DnsWire.SRV)) if (!instances.Any(i => key(i.Instance) == key(s.Name)) && ServiceOf(s.Name) != null) instances.Add(new { Service = ServiceOf(s.Name), Instance = s.Name });
            foreach (var i in instances)
            {
                var srv = recs.FirstOrDefault(x => x.Type == DnsWire.SRV && key(x.Name) == key(i.Instance));
                if (srv == null || string.IsNullOrEmpty(srv.Target)) continue;
                var h = key(srv.Target);
                Found f; if (!byHost.TryGetValue(h, out f)) { f = new Found { Host = srv.Target.TrimEnd('.'), Instance = i.Instance.TrimEnd('.') }; byHost[h] = f; }
                if (!f.Ports.ContainsKey(i.Service)) f.Ports[i.Service] = srv.Port;
                string ip; if (f.Ip == null && addr.TryGetValue(h, out ip)) f.Ip = ip;
                var txt = recs.FirstOrDefault(x => x.Type == DnsWire.TXT && key(x.Name) == key(i.Instance));
                if (txt != null && txt.Txt != null)
                {
                    foreach (var kv in txt.Txt) if (!f.Txt.ContainsKey(kv.Key)) f.Txt[kv.Key] = kv.Value;
                    string v;
                    if (i.Service.StartsWith("_ipp") && txt.Txt.TryGetValue("rp", out v)) f.ResourcePath = v;
                    if (i.Service.StartsWith("_uscan") && txt.Txt.TryGetValue("rs", out v)) f.ScanPath = v;
                    if (f.Model == null && txt.Txt.TryGetValue("ty", out v) && v.Length > 0) f.Model = v;
                    if (f.Uuid == null && txt.Txt.TryGetValue("uuid", out v) && v.Length > 0) f.Uuid = v.ToLowerInvariant();
                    if (f.AdminUrl == null && txt.Txt.TryGetValue("adminurl", out v) && v.Length > 0) f.AdminUrl = v;
                    if (f.Note == null && txt.Txt.TryGetValue("note", out v) && v.Length > 0) f.Note = v;
                }
                if (i.Service.StartsWith("_ipp") || f.Instance == null) f.Instance = i.Instance.TrimEnd('.');
            }
            foreach (var f in byHost.Values) if (f.Model == null) { string v; if (f.Txt.TryGetValue("product", out v)) f.Model = v.Trim('(', ')'); }
            return byHost.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // "HP DeskJet 4100 series [4A2B9C]._ipp._tcp.local" -> "_ipp._tcp"; "_ipp._tcp.local" -> "_ipp._tcp"
        public static string ServiceOf(string name)
        {
            var n = (name ?? "").TrimEnd('.').ToLowerInvariant();
            foreach (var s in Services) if (n == s + ".local" || n.EndsWith("." + s + ".local")) return s;
            return null;
        }
        public static List<Found> Browse(IMdns m, int ms)
        {
            List<DnsRecord> recs; try { recs = m.Browse(Services, ms); } catch { recs = new List<DnsRecord>(); }
            return Assemble(recs);
        }
    }

    // the real one: a one-shot multicast query on every IPv4 network this PC is on, answers collected for `ms` milliseconds.
    // Test mode: never the real network - only HALLOW_PRINTER_TEST_MDNS (127.0.0.1:<port>, the tests' fake printers), or nothing.
    public class RealMdns : IMdns
    {
        public List<DnsRecord> Browse(IList<string> services, int ms)
        {
            var all = new List<DnsRecord>();
            var targets = new List<Tuple<IPEndPoint, IPAddress>>();
            if (Paths.TestMode)
            {
                var t = Environment.GetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS"); IPEndPoint ep;
                if (string.IsNullOrEmpty(t) || !TryEndPoint(t, out ep) || !IPAddress.IsLoopback(ep.Address)) return all;
                targets.Add(Tuple.Create(ep, IPAddress.Loopback));
            }
            else
            {
                foreach (var ip in LocalAddresses()) targets.Add(Tuple.Create(new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), ip));
                if (targets.Count == 0) targets.Add(Tuple.Create(new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), IPAddress.Any));
            }
            var q = DnsWire.Query((ushort)0, services.Select(s => s + ".local"), DnsWire.PTR, true);
            var socks = new List<Socket>();
            try
            {
                foreach (var t in targets)
                {
                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    s.Bind(new IPEndPoint(t.Item2, 0));
                    if (!Paths.TestMode)
                    {
                        s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                        if (!t.Item2.Equals(IPAddress.Any)) s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, t.Item2.GetAddressBytes());
                    }
                    s.SendTo(q, t.Item1); socks.Add(s);
                }
                var deadline = DateTime.UtcNow.AddMilliseconds(ms); var buf = new byte[9000]; bool resent = false;
                while (DateTime.UtcNow < deadline && socks.Count > 0)
                {
                    if (!resent && DateTime.UtcNow > deadline.AddMilliseconds(-ms / 2.0)) { resent = true; for (int i = 0; i < socks.Count; i++) try { socks[i].SendTo(q, targets[i].Item1); } catch { } }   // once more: UDP may drop the first
                    var ready = socks.ToList(); Socket.Select(ready, null, null, 200000);
                    foreach (var s in ready)
                    {
                        try
                        {
                            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            int n = s.ReceiveFrom(buf, ref from);
                            var ip = ((IPEndPoint)from).Address;
                            if (!Paths.TestMode && !Net.IsPrivate(ip)) continue;
                            var copy = new byte[n]; Buffer.BlockCopy(buf, 0, copy, 0, n);
                            try { all.AddRange(DnsWire.Parse(copy)); } catch (FormatException) { }
                        }
                        catch (SocketException) { }
                    }
                }
            }
            finally { foreach (var s in socks) try { s.Close(); } catch { } }
            return all;
        }
        static bool TryEndPoint(string s, out IPEndPoint ep)
        {
            ep = null; var i = s.LastIndexOf(':'); int port; IPAddress ip;
            if (i <= 0 || !int.TryParse(s.Substring(i + 1), out port) || !IPAddress.TryParse(s.Substring(0, i), out ip)) return false;
            ep = new IPEndPoint(ip, port); return true;
        }
        static List<IPAddress> LocalAddresses()
        {
            var l = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || !ni.SupportsMulticast) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && Net.IsPrivate(ua.Address) && !IPAddress.IsLoopback(ua.Address)) l.Add(ua.Address);
                }
            }
            catch { }
            return l;
        }
    }
}
