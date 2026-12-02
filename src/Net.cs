// Hallow Printer - the network, kept small and fenced in. Everything that goes over the network goes through INet (HTTP: IPP,
// eSCL scanning, the printer's own page check, Hallow Printer's own updates) or IUdp (SNMP). The real ones only talk to:
//   - printers on your home network: private addresses (10.x, 172.16-31.x, 192.168.x, 169.254.x) and .local / single-word names
//   - GitHub, for Hallow Printer's own update check and download (https only)
// Test mode (HALLOW_PRINTER_TESTDIR): only this PC (127.0.0.1) - the tests' stand-ins. Nothing else, ever.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace HallowPrinter
{
    public class HttpResult
    {
        public int Status; public byte[] Body = new byte[0]; public string Location, ContentType, Error;
        public string Text { get { return Body == null ? "" : Encoding.UTF8.GetString(Body); } }
    }

    public interface INet
    {
        HttpResult Send(string method, string url, string contentType, byte[] body, int timeoutMs);
        string Download(string url, string file);   // null = done, else why not (GitHub only)
    }
    public interface IUdp
    {
        byte[] Exchange(string host, int port, byte[] request, int timeoutMs);   // null = no answer
    }

    public static class Net
    {
        // "192.0.2.5" / "printer.local" -> as it goes in a URL (IPv6 in brackets)
        public static string HostForUrl(string host) { return host != null && host.Contains(":") && !host.StartsWith("[") ? "[" + host + "]" : host; }
        public static bool IsPrivate(IPAddress a)
        {
            if (a == null) return false;
            if (IPAddress.IsLoopback(a)) return true;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (a.GetAddressBytes()[0] & 0xFE) == 0xFC;
            var b = a.GetAddressBytes(); if (b.Length != 4) return false;
            return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
        }
        // a printer on the home network: a private address, or a name that only means something at home (x.local, a single word)
        public static bool HomeHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            var h = host.Trim().Trim('[', ']').ToLowerInvariant();
            IPAddress ip; if (IPAddress.TryParse(h, out ip)) return IsPrivate(ip);
            if (h.EndsWith(".local") || h.EndsWith(".home.arpa") || h.EndsWith(".lan")) return true;
            return !h.Contains(".") && h.All(c => char.IsLetterOrDigit(c) || c == '-');
        }
        public static bool Permitted(string url, bool github)
        {
            Uri u; if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out u)) return false;
            if (u.Scheme != "http" && u.Scheme != "https") return false;
            if (Paths.TestMode) return u.IsLoopback;
            if (github) { var h = u.Host.ToLowerInvariant(); return u.Scheme == "https" && (h == "github.com" || h == "api.github.com" || h.EndsWith(".githubusercontent.com") || h == "codeload.github.com"); }
            return HomeHost(u.Host);
        }
        public static bool UdpPermitted(string host)
        {
            if (Paths.TestMode) { IPAddress ip; return IPAddress.TryParse(host ?? "", out ip) && IPAddress.IsLoopback(ip); }
            return HomeHost(host);
        }
    }

    public class RealNet : INet
    {
        static bool Github(string url) { Uri u; return Uri.TryCreate(url ?? "", UriKind.Absolute, out u) && (u.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)); }
        public HttpResult Send(string method, string url, string contentType, byte[] body, int timeoutMs)
        {
            var gh = Github(url);
            if (!Net.Permitted(url, gh)) return new HttpResult { Status = -2, Error = Paths.TestMode ? "Test mode: only this PC." : "Hallow Printer only talks to printers on your home network." };
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var r = (HttpWebRequest)WebRequest.Create(url);
                r.Method = method; r.UserAgent = "HallowPrinter"; r.Timeout = timeoutMs; r.ReadWriteTimeout = timeoutMs;
                r.AllowAutoRedirect = gh; r.Proxy = gh && !Paths.TestMode ? WebRequest.DefaultWebProxy : null;   // printers: direct, never through a proxy
                if (gh) r.Accept = "application/vnd.github+json";
                // a printer's https page uses its own self-made certificate; that's accepted for addresses on the home network only
                if (!gh) r.ServerCertificateValidationCallback = (s, c, ch, e) => e == SslPolicyErrors.None || Net.HomeHost(r.RequestUri.Host);
                if (body != null)
                {
                    r.ContentType = contentType; r.ContentLength = body.Length;
                    using (var s = r.GetRequestStream()) s.Write(body, 0, body.Length);
                }
                using (var resp = (HttpWebResponse)r.GetResponse()) return Read(resp);
            }
            catch (WebException e)
            {
                var hr = e.Response as HttpWebResponse;
                if (hr != null) using (hr) return Read(hr);
                return new HttpResult { Status = -1, Error = e.Status == WebExceptionStatus.Timeout ? "No answer in time." : e.Status == WebExceptionStatus.ConnectFailure ? "Nothing answered at that address." : "Couldn't connect (" + e.Status + ")." };
            }
            catch (Exception e) { return new HttpResult { Status = -1, Error = "Couldn't connect: " + Crash.NoPaths(e.Message) }; }
        }
        static HttpResult Read(HttpWebResponse resp)
        {
            var res = new HttpResult { Status = (int)resp.StatusCode, Location = resp.Headers["Location"], ContentType = resp.ContentType };
            using (var s = resp.GetResponseStream()) using (var m = new MemoryStream())
            {
                var buf = new byte[65536]; int n; long total = 0;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); total += n; if (total > 200L * 1024 * 1024) break; }   // a scan page is a few MB at most
                res.Body = m.ToArray();
            }
            return res;
        }
        public string Download(string url, string file)
        {
            if (!Net.Permitted(url, true)) return "Downloads come only from GitHub.";
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "HallowPrinter"; r.Timeout = 60000; r.AllowAutoRedirect = true;
                using (var resp = r.GetResponse()) using (var s = resp.GetResponseStream()) using (var f = File.Create(file)) s.CopyTo(f);
                return null;
            }
            catch (Exception e) { return "The download didn't finish: " + Crash.NoPaths(e.Message); }
        }
    }

    public class RealUdp : IUdp
    {
        public byte[] Exchange(string host, int port, byte[] request, int timeoutMs)
        {
            if (!Net.UdpPermitted(host)) return null;
            try
            {
                IPAddress ip; if (!IPAddress.TryParse(host, out ip)) { var a = Dns.GetHostAddresses(host).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork); if (a == null || !Net.IsPrivate(a) && !Paths.TestMode) return null; ip = a; }
                using (var u = new UdpClient(ip.AddressFamily))
                {
                    u.Client.ReceiveTimeout = timeoutMs;
                    var ep = new IPEndPoint(ip, port);
                    u.Send(request, request.Length, ep);
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < deadline)
                    {
                        var data = u.Receive(ref from);
                        if (from.Address.Equals(ip)) return data;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}
