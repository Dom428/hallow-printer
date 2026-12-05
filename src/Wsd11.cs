// Hallow Printer 1.1 - WS-Discovery, a second way to find printers (the one Windows' own "WSD" printers use) for printers that
// don't announce themselves over mDNS / Bonjour. Written by hand, read only:
//   1. one Probe for "wprt:PrintDeviceType" (SOAP over UDP) sent to 239.255.255.250:3702 from an ordinary UDP port on each home
//      network this PC is on; printers answer straight back with ProbeMatches: their endpoint (urn:uuid:...), types and XAddrs
//      (http://<address>:<port>/<path>)
//   2. for each one on the home network, one WS-Transfer Get to its XAddr for its name and model (ThisModel / ThisDevice)
// It never announces anything (no Hello / Bye), never answers other people's probes, and only keeps devices at home-network
// addresses. Test mode: never the real network - only HALLOW_PRINTER_TEST_WSD (127.0.0.1:<port>, the tests' fake printer).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml;

namespace HallowPrinter
{
    public class WsdDevice { public string Endpoint, Types; public readonly List<string> XAddrs = new List<string>(); public string RelatesTo; }
    public interface IWsd { List<string> Probe(string probeXml, int ms); }   // the raw answers (XML), as they came

    public static class Wsd
    {
        public const string Soap = "http://www.w3.org/2003/05/soap-envelope", Wsa = "http://schemas.xmlsoap.org/ws/2004/08/addressing", Disco = "http://schemas.xmlsoap.org/ws/2005/04/discovery";
        public const string PrintNs = "http://schemas.microsoft.com/windows/2006/08/wdp/print", Dpws = "http://schemas.xmlsoap.org/ws/2006/02/devprof";
        public const string Group = "239.255.255.250"; public const int Port = 3702;

        public static string ProbeXml(Guid id)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<soap:Envelope xmlns:soap=\"" + Soap + "\" xmlns:wsa=\"" + Wsa + "\" xmlns:wsd=\"" + Disco + "\" xmlns:wprt=\"" + PrintNs + "\">"
                + "<soap:Header><wsa:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</wsa:To><wsa:Action>" + Disco + "/Probe</wsa:Action>"
                + "<wsa:MessageID>urn:uuid:" + id.ToString("D") + "</wsa:MessageID></soap:Header>"
                + "<soap:Body><wsd:Probe><wsd:Types>wprt:PrintDeviceType</wsd:Types></wsd:Probe></soap:Body></soap:Envelope>";
        }
        public static string GetXml(Guid id, string endpoint)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<soap:Envelope xmlns:soap=\"" + Soap + "\" xmlns:wsa=\"" + Wsa + "\">"
                + "<soap:Header><wsa:To>" + Esc(endpoint) + "</wsa:To><wsa:Action>http://schemas.xmlsoap.org/ws/2004/09/transfer/Get</wsa:Action>"
                + "<wsa:MessageID>urn:uuid:" + id.ToString("D") + "</wsa:MessageID><wsa:ReplyTo><wsa:Address>" + Wsa + "/role/anonymous</wsa:Address></wsa:ReplyTo></soap:Header>"
                + "<soap:Body/></soap:Envelope>";
        }
        static string Esc(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }

        static List<XmlElement> Elements(string xml)
        {
            var d = new XmlDocument { XmlResolver = null };
            using (var r = XmlReader.Create(new StringReader(xml ?? ""), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024 })) d.Load(r);
            return d.GetElementsByTagName("*").OfType<XmlElement>().ToList();
        }
        // ProbeMatches -> the devices (broken XML or a DOCTYPE = nothing)
        public static List<WsdDevice> ParseMatches(string xml)
        {
            var l = new List<WsdDevice>();
            List<XmlElement> all; try { all = Elements(xml); } catch (XmlException) { return l; }
            var rel = all.FirstOrDefault(e => e.LocalName == "RelatesTo");
            foreach (var m in all.Where(e => e.LocalName == "ProbeMatch"))
            {
                var inner = m.GetElementsByTagName("*").OfType<XmlElement>().ToList();
                var d = new WsdDevice { RelatesTo = rel != null ? rel.InnerText.Trim() : null };
                var addr = inner.FirstOrDefault(e => e.LocalName == "Address"); if (addr != null) d.Endpoint = addr.InnerText.Trim();
                var types = inner.FirstOrDefault(e => e.LocalName == "Types"); if (types != null) d.Types = types.InnerText.Trim();
                var xa = inner.FirstOrDefault(e => e.LocalName == "XAddrs");
                if (xa != null) foreach (var u in xa.InnerText.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) d.XAddrs.Add(u.Trim());
                if (d.Endpoint != null) l.Add(d);
            }
            return l;
        }
        public static bool IsPrinter(WsdDevice d) { return d != null && d.Types != null && d.Types.IndexOf("PrintDeviceType", StringComparison.OrdinalIgnoreCase) >= 0; }
        // the address to talk to: the first XAddr at a home-network address (IPv4 first)
        public static Uri HomeAddr(WsdDevice d)
        {
            var ok = new List<Uri>();
            foreach (var x in d.XAddrs) { Uri u; if (Uri.TryCreate(x, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") && (Net.HomeHost(u.Host) || Paths.TestMode && u.IsLoopback)) ok.Add(u); }
            return ok.OrderBy(u => u.HostNameType == UriHostNameType.IPv4 ? 0 : 1).FirstOrDefault();
        }
        // the Get answer -> model, name, maker, its own page
        public static void ParseMetadata(string xml, Found f)
        {
            List<XmlElement> all; try { all = Elements(xml); } catch (XmlException) { return; }
            Func<string, string> v = local => { var e = all.FirstOrDefault(x => x.LocalName == local); return e == null ? null : e.InnerText.Trim(); };
            var model = v("ModelName"); var maker = v("Manufacturer"); var name = v("FriendlyName"); var page = v("PresentationUrl");
            if (!string.IsNullOrEmpty(model)) f.Model = maker != null && !model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) && maker.Length < 30 ? maker + " " + model : model;
            if (!string.IsNullOrEmpty(name)) f.Instance = name;
            Uri pu; if (!string.IsNullOrEmpty(page) && Uri.TryCreate(page, UriKind.Absolute, out pu) && (pu.Scheme == "http" || pu.Scheme == "https") && (Net.HomeHost(pu.Host) || Paths.TestMode && pu.IsLoopback)) f.AdminUrl = page;
        }
        public static string Uuid(string endpoint)
        {
            var e = (endpoint ?? "").Trim(); if (e.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase)) e = e.Substring(9);
            Guid g; return Guid.TryParse(e, out g) ? g.ToString("D") : null;
        }

        // the whole look: probe, keep printers at home addresses, ask each for its name and model
        public static List<Found> Browse(IWsd w, INet net, int ms)
        {
            var found = new List<Found>(); if (w == null) return found;
            var id = Guid.NewGuid(); List<string> answers;
            try { answers = w.Probe(ProbeXml(id), ms); } catch { answers = new List<string>(); }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in answers)
                foreach (var d in ParseMatches(a))
                {
                    if (d.RelatesTo != null && !d.RelatesTo.EndsWith(id.ToString("D"), StringComparison.OrdinalIgnoreCase)) continue;   // an answer to someone else
                    if (!IsPrinter(d) || !seen.Add(d.Endpoint)) continue;
                    var u = HomeAddr(d); if (u == null) continue;
                    var f = new Found { Host = u.Host, Ip = u.HostNameType == UriHostNameType.Dns ? null : u.Host.Trim('[', ']'), Uuid = Uuid(d.Endpoint), Instance = "Printer at " + u.Host };
                    f.Ports["_wsd"] = u.Port; f.Via.Add("WS-Discovery");
                    if (net != null)
                    {
                        var r = net.Send("POST", u.ToString(), "application/soap+xml; charset=utf-8", Encoding.UTF8.GetBytes(GetXml(Guid.NewGuid(), d.Endpoint)), 4000);
                        if (r.Status == 200) ParseMetadata(r.Text, f);
                    }
                    found.Add(f);
                }
            return found;
        }
        // adds what WS-Discovery found to what mDNS found: the same device (address or UUID) gets "WS-Discovery" too; a new one joins
        public static void Merge(List<Found> list, IEnumerable<Found> wsd)
        {
            foreach (var f in wsd)
            {
                var same = list.FirstOrDefault(x => x.Ip != null && f.Ip != null && x.Ip == f.Ip || x.Uuid != null && f.Uuid != null && string.Equals(x.Uuid, f.Uuid, StringComparison.OrdinalIgnoreCase));
                if (same != null)
                {
                    if (!same.Via.Contains("WS-Discovery")) same.Via.Add("WS-Discovery");
                    if (same.Model == null) same.Model = f.Model; if (same.AdminUrl == null) same.AdminUrl = f.AdminUrl;
                    int p; if (f.Ports.TryGetValue("_wsd", out p) && !same.Ports.ContainsKey("_wsd")) same.Ports["_wsd"] = p;
                }
                else list.Add(f);
            }
        }
    }

    // the real one: a multicast probe on every home IPv4 network, answers collected for `ms` milliseconds (sent twice - UDP may drop one)
    public class RealWsd : IWsd
    {
        public List<string> Probe(string probeXml, int ms)
        {
            var all = new List<string>(); var targets = new List<Tuple<IPEndPoint, IPAddress>>();
            if (Paths.TestMode || Snap.On)
            {
                if (Snap.On) return all;
                var t = Environment.GetEnvironmentVariable("HALLOW_PRINTER_TEST_WSD"); IPEndPoint ep;
                if (string.IsNullOrEmpty(t) || !TryEndPoint(t, out ep) || !IPAddress.IsLoopback(ep.Address)) return all;
                targets.Add(Tuple.Create(ep, IPAddress.Loopback));
            }
            else
            {
                foreach (var ip in LocalAddresses()) targets.Add(Tuple.Create(new IPEndPoint(IPAddress.Parse(Wsd.Group), Wsd.Port), ip));
                if (targets.Count == 0) return all;
            }
            var q = Encoding.UTF8.GetBytes(probeXml); var socks = new List<Socket>();
            try
            {
                foreach (var t in targets)
                {
                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    s.Bind(new IPEndPoint(t.Item2, 0));
                    if (!Paths.TestMode) { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1); s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, t.Item2.GetAddressBytes()); }
                    s.SendTo(q, t.Item1); socks.Add(s);
                }
                var deadline = DateTime.UtcNow.AddMilliseconds(ms); var buf = new byte[65536]; bool resent = false;
                while (DateTime.UtcNow < deadline && socks.Count > 0)
                {
                    if (!resent && DateTime.UtcNow > deadline.AddMilliseconds(-ms / 2.0)) { resent = true; for (int i = 0; i < socks.Count; i++) try { socks[i].SendTo(q, targets[i].Item1); } catch { } }
                    var ready = socks.ToList(); Socket.Select(ready, null, null, 200000);
                    foreach (var s in ready)
                    {
                        try
                        {
                            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            int n = s.ReceiveFrom(buf, ref from);
                            var ip = ((IPEndPoint)from).Address;
                            if (!Paths.TestMode && !Net.IsPrivate(ip)) continue;
                            if (all.Count < 200) all.Add(Encoding.UTF8.GetString(buf, 0, n));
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

    // tests and --snap: canned answers
    public class FakeWsd : IWsd
    {
        public List<string> Answers = new List<string>(); public int Asked; public string LastProbe;
        public List<string> Probe(string probeXml, int ms)
        {
            Asked++; LastProbe = probeXml;
            // answer as a printer would: RelatesTo = the probe's MessageID
            var id = System.Text.RegularExpressions.Regex.Match(probeXml ?? "", "<wsa:MessageID>([^<]+)</wsa:MessageID>").Groups[1].Value;
            return Answers.Select(a => a.Replace("{RELATES}", id)).ToList();
        }
    }
}
