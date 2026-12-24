// Hallow Printer - scanning over the network with eSCL ("AirScan" / Mopria scan), the plain HTTP + XML protocol most all-in-one
// printers made since ~2014 speak (HP, Brother, Canon, Epson ...). No driver, no vendor app:
//   GET  <base>/ScannerCapabilities        what it can do (resolutions, colour modes, glass size, feeder)
//   GET  <base>/ScannerStatus              idle / processing
//   POST <base>/ScanJobs  (ScanSettings)   start a scan; the answer's Location is the job
//   GET  <job>/NextDocument                the page as a JPEG (404 = no more pages)
// <base> is http://<printer>:<port>/eSCL (from the _uscan._tcp answer's "rs" key).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;

namespace HallowPrinter
{
    public class ScannerCaps
    {
        public string MakeAndModel, Error;
        public List<int> Resolutions = new List<int>();
        public List<string> ColorModes = new List<string>();   // "RGB24", "Grayscale8", "BlackAndWhite1"
        public int MaxWidth = 2550, MaxHeight = 3508;           // in 1/300 inch (A4-ish when the scanner doesn't say)
        public bool Feeder;
        public int FeederWidth, FeederHeight;                   // 1.1: the document feeder's largest page (0 = not said)
        public bool FeederDuplex;                               // 1.1: the feeder can scan both sides (not used yet - one side)
        public bool Color { get { return ColorModes.Contains("RGB24"); } }
    }

    public class ScanRequest
    {
        public int Dpi = 300; public bool Color = true; public string Source = "Platen";
        public int Width = 2550, Height = 3508;                 // 1/300 inch: the whole glass unless the scanner says less
        public string Format = "image/jpeg";
    }

    public static class Escl
    {
        public const string PwgNs = "http://www.pwg.org/schemas/2010/12/sm", ScanNs = "http://schemas.hp.com/imaging/escl/2011/05/03";

        public const string FeederEmpty = "The document feeder is empty - put the pages in (face up, top first) and scan again.";
        // 1.1: the feeder's state from ScannerStatus ("ScannerAdfLoaded", "ScannerAdfEmpty" ...), or null when the scanner doesn't say
        public static string AdfState(string statusXml)
        {
            var t = statusXml ?? ""; var i = t.IndexOf("AdfState>", StringComparison.Ordinal);
            if (i < 0) return null; var j = t.IndexOf('<', i);
            return j > i ? t.Substring(i + 9, j - i - 9).Trim() : null;
        }
        public static string FeederState(INet net, string baseUrl)
        {
            var r = net.Send("GET", baseUrl.TrimEnd('/') + "/ScannerStatus", null, null, 5000);
            return r.Status == 200 ? AdfState(r.Text) : null;
        }

        public static ScannerCaps ParseCaps(string xml)
        {
            var c = new ScannerCaps();
            try
            {
                var d = new XmlDocument { XmlResolver = null };
                using (var r = XmlReader.Create(new System.IO.StringReader(xml ?? ""), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) d.Load(r);
                Func<string, IEnumerable<XmlElement>> all = local => d.GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName == local);
                var mm = all("MakeAndModel").FirstOrDefault(); if (mm != null) c.MakeAndModel = mm.InnerText.Trim();
                var platen = all("Platen").FirstOrDefault();
                var scope = platen != null ? platen.GetElementsByTagName("*").OfType<XmlElement>().ToList() : d.GetElementsByTagName("*").OfType<XmlElement>().ToList();
                foreach (var e in scope.Where(x => x.LocalName == "ColorMode")) { var v = e.InnerText.Trim(); if (v.Length > 0 && !c.ColorModes.Contains(v)) c.ColorModes.Add(v); }
                foreach (var e in scope.Where(x => x.LocalName == "XResolution" && x.ParentNode != null && x.ParentNode.LocalName == "DiscreteResolution"))
                { int n; if (int.TryParse(e.InnerText.Trim(), out n) && n > 0 && n <= 4800 && !c.Resolutions.Contains(n)) c.Resolutions.Add(n); }
                Func<string, int> num = local => { var e = scope.FirstOrDefault(x => x.LocalName == local); int n; return e != null && int.TryParse(e.InnerText.Trim(), out n) ? n : 0; };
                var mw = num("MaxWidth"); var mh = num("MaxHeight");
                if (mw > 0) c.MaxWidth = mw; if (mh > 0) c.MaxHeight = mh;
                c.Feeder = all("Adf").Any();
                // 1.1: the feeder's own page size (its MaxWidth / MaxHeight live under Adf, not Platen)
                var adf = all("Adf").FirstOrDefault();
                if (adf != null)
                {
                    var inner = adf.GetElementsByTagName("*").OfType<XmlElement>().ToList();
                    Func<string, int> anum = local => { var e = inner.FirstOrDefault(x => x.LocalName == local); int n; return e != null && int.TryParse(e.InnerText.Trim(), out n) ? n : 0; };
                    c.FeederWidth = anum("MaxWidth"); c.FeederHeight = anum("MaxHeight");
                    c.FeederDuplex = inner.Any(x => x.LocalName == "AdfDuplexInputCaps");
                }
                c.Resolutions.Sort();
                if (c.Resolutions.Count == 0) c.Resolutions.AddRange(new[] { 150, 300 });
                if (c.ColorModes.Count == 0) c.ColorModes.AddRange(new[] { "RGB24", "Grayscale8" });
            }
            catch (XmlException) { c.Error = "The scanner's description couldn't be read."; }
            return c;
        }

        public static string ScanSettingsXml(ScanRequest r)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<scan:ScanSettings xmlns:scan=\"" + ScanNs + "\" xmlns:pwg=\"" + PwgNs + "\">\n");
            sb.Append("  <pwg:Version>2.63</pwg:Version>\n");
            sb.Append("  <pwg:ScanRegions>\n    <pwg:ScanRegion>\n");
            sb.Append("      <pwg:Height>" + r.Height.ToString(inv) + "</pwg:Height>\n      <pwg:ContentRegionUnits>escl:ThreeHundredthsOfInches</pwg:ContentRegionUnits>\n");
            sb.Append("      <pwg:Width>" + r.Width.ToString(inv) + "</pwg:Width>\n      <pwg:XOffset>0</pwg:XOffset>\n      <pwg:YOffset>0</pwg:YOffset>\n");
            sb.Append("    </pwg:ScanRegion>\n  </pwg:ScanRegions>\n");
            sb.Append("  <pwg:InputSource>" + (r.Source == "Feeder" ? "Feeder" : "Platen") + "</pwg:InputSource>\n");
            sb.Append("  <pwg:DocumentFormat>" + r.Format + "</pwg:DocumentFormat>\n  <scan:DocumentFormatExt>" + r.Format + "</scan:DocumentFormatExt>\n");
            sb.Append("  <scan:ColorMode>" + (r.Color ? "RGB24" : "Grayscale8") + "</scan:ColorMode>\n");
            sb.Append("  <scan:XResolution>" + r.Dpi.ToString(inv) + "</scan:XResolution>\n  <scan:YResolution>" + r.Dpi.ToString(inv) + "</scan:YResolution>\n");
            sb.Append("</scan:ScanSettings>\n");
            return sb.ToString();
        }

        // the job's address from the Location header ("http://x/eSCL/ScanJobs/12" or "/eSCL/ScanJobs/12")
        public static string JobUrl(string baseUrl, string location)
        {
            if (string.IsNullOrEmpty(location)) return null;
            Uri b, u; if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/", UriKind.Absolute, out b)) return null;
            if (!Uri.TryCreate(b, location, out u)) return null;
            if (u.Host != b.Host) return null;   // the scanner may only point at itself
            return u.ToString().TrimEnd('/');
        }

        public static ScannerCaps Caps(INet net, string baseUrl)
        {
            var r = net.Send("GET", baseUrl.TrimEnd('/') + "/ScannerCapabilities", null, null, 8000);
            if (r.Error != null) return new ScannerCaps { Error = r.Error };
            if (r.Status != 200) return new ScannerCaps { Error = "The scanner answered " + r.Status + "." };
            return ParseCaps(r.Text);
        }
        public static string Status(INet net, string baseUrl)
        {
            var r = net.Send("GET", baseUrl.TrimEnd('/') + "/ScannerStatus", null, null, 5000);
            if (r.Status != 200) return null;
            var t = r.Text; var i = t.IndexOf("State>", StringComparison.Ordinal);
            if (i < 0) return null; var j = t.IndexOf('<', i);
            return j > i ? t.Substring(i + 6, j - i - 6).Trim() : null;   // "Idle", "Processing", "Testing", "Stopped", "Down"
        }

        // one scan: start the job, fetch every page it has (flatbed: one). Pages are JPEG bytes; error = why not (null = fine).
        public static List<byte[]> Scan(INet net, string baseUrl, ScanRequest req, Func<bool> cancelled, out string error)
        {
            var pages = new List<byte[]>(); Scan(net, baseUrl, req, cancelled, pages.Add, out error); return pages;
        }
        // 1.6: each page is handed over as it comes (a full feeder at 600 dpi isn't held in memory); returns how many came. An error after
        // the first page is said too - it means pages are missing.
        public static int Scan(INet net, string baseUrl, ScanRequest req, Func<bool> cancelled, Action<byte[]> got, out string error)
        {
            error = null; int pages = 0;
            var body = Encoding.UTF8.GetBytes(ScanSettingsXml(req));
            var start = net.Send("POST", baseUrl.TrimEnd('/') + "/ScanJobs", "text/xml", body, 20000);
            if (start.Error != null) { error = start.Error; return pages; }
            if (start.Status == 409 && req.Source == "Feeder") { error = Escl.FeederEmpty; return pages; }   // 1.1: most scanners say 409 when the feeder is empty
            if (start.Status == 503) { error = req.Source == "Feeder" ? "The scanner is busy, or its document feeder is empty - check the pages and try again." : "The scanner is busy - try again in a moment."; return pages; }
            if (start.Status != 201 && start.Status != 200) { error = "The scanner didn't start (it answered " + start.Status + ")."; return pages; }
            var job = JobUrl(baseUrl, start.Location);
            if (job == null) { error = "The scanner didn't say where the scan is."; return pages; }
            for (int i = 0; i < 100; i++)
            {
                if (cancelled != null && cancelled()) { net.Send("DELETE", job, null, null, 5000); error = "Cancelled."; return pages; }
                HttpResult doc = null;
                for (int tries = 0; tries < 30; tries++)   // a scanner says 503 while it's still scanning
                {
                    doc = net.Send("GET", job + "/NextDocument", null, null, 120000);
                    if (doc.Status != 503) break;
                    System.Threading.Thread.Sleep(Paths.TestMode ? 5 : 1000);
                }
                if (doc.Status == 404 || doc.Status == 410) break;   // no more pages
                if (doc.Error != null || doc.Status != 200) { error = doc.Error ?? "The scanner stopped (it answered " + doc.Status + ")."; break; }
                if (!Jpeg.IsJpeg(doc.Body)) { error = "The scanner sent something that isn't a JPEG."; break; }
                pages++; got(doc.Body);
                if (req.Source != "Feeder") break;   // the glass has one page; asking again would only get a 404
            }
            if (pages == 0 && error == null) error = req.Source == "Feeder" ? FeederEmpty : "The scanner didn't send a page.";
            return pages;
        }
    }
}
