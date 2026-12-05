// Hallow Printer 1.1 - more of the made-up home for --snap and the tests: a scanner with a document feeder, a printer that only
// answers WS-Discovery, a month of ink levels, a few printed jobs, and things to print (a two-page PDF made by Hallow Printer's own
// PDF writer, and three made-up photos). None of it is anybody's real printer, address, document or picture.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HallowPrinter
{
    public static partial class Demo
    {
        public const string EpsonIp = "192.168.1.64";
        public const string HpWsdUuid = "1c852a4d-b800-1f08-abcd-00000a4a2b9c", EpsonWsdUuid = "cfe92100-67c4-11d4-a45f-00000e1a2b3c";

        // the same scanner with a document feeder (Adf) next to the glass
        public static string CapsXmlFeeder
        {
            get
            {
                var adf = "<scan:Adf><scan:AdfSimplexInputCaps><scan:MinWidth>8</scan:MinWidth><scan:MaxWidth>2550</scan:MaxWidth><scan:MinHeight>8</scan:MinHeight><scan:MaxHeight>4200</scan:MaxHeight>"
                    + "<scan:SettingProfiles><scan:SettingProfile><scan:ColorModes><scan:ColorMode>Grayscale8</scan:ColorMode><scan:ColorMode>RGB24</scan:ColorMode></scan:ColorModes></scan:SettingProfile></scan:SettingProfiles>"
                    + "</scan:AdfSimplexInputCaps><scan:FeederCapacity>35</scan:FeederCapacity><scan:AdfOptions><scan:AdfOption>DetectPaperLoaded</scan:AdfOption></scan:AdfOptions></scan:Adf>";
                return CapsXml.Replace("</scan:Platen></scan:ScannerCapabilities>", "</scan:Platen>" + adf + "</scan:ScannerCapabilities>");
            }
        }

        // WS-Discovery: the HP (also on mDNS) and an Epson that only speaks WSD. {RELATES} becomes the probe's MessageID.
        public static string WsdMatch(string uuid, string ip, int port, string types)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"" + Wsd.Soap + "\" xmlns:wsa=\"" + Wsd.Wsa + "\" xmlns:wsd=\"" + Wsd.Disco + "\" xmlns:wprt=\"" + Wsd.PrintNs + "\" xmlns:wsdp=\"" + Wsd.Dpws + "\">"
                + "<soap:Header><wsa:To>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</wsa:To><wsa:Action>" + Wsd.Disco + "/ProbeMatches</wsa:Action>"
                + "<wsa:MessageID>urn:uuid:" + Guid.NewGuid().ToString("D") + "</wsa:MessageID><wsa:RelatesTo>{RELATES}</wsa:RelatesTo></soap:Header>"
                + "<soap:Body><wsd:ProbeMatches><wsd:ProbeMatch><wsa:EndpointReference><wsa:Address>urn:uuid:" + uuid + "</wsa:Address></wsa:EndpointReference>"
                + "<wsd:Types>" + types + "</wsd:Types><wsd:XAddrs>http://" + ip + ":" + port + "/wsd/" + uuid.Substring(0, 8) + "</wsd:XAddrs><wsd:MetadataVersion>3</wsd:MetadataVersion></wsd:ProbeMatch></wsd:ProbeMatches></soap:Body></soap:Envelope>";
        }
        public static List<string> WsdAnswers()
        {
            return new List<string> {
                WsdMatch(HpWsdUuid, HpIp, 3911, "wsdp:Device wprt:PrintDeviceType wscn:ScanDeviceType"),
                WsdMatch(EpsonWsdUuid, EpsonIp, 80, "wsdp:Device wprt:PrintDeviceType"),
            };
        }
        public static string MetaXml(string maker, string model, string name, string page)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:soap=\"" + Wsd.Soap + "\" xmlns:wsa=\"" + Wsd.Wsa + "\" xmlns:wsx=\"http://schemas.xmlsoap.org/ws/2004/09/mex\" xmlns:wsdp=\"" + Wsd.Dpws + "\"><soap:Header/>"
                + "<soap:Body><wsx:Metadata><wsx:MetadataSection Dialect=\"http://schemas.xmlsoap.org/ws/2006/02/devprof/ThisModel\"><wsdp:ThisModel><wsdp:Manufacturer>" + maker + "</wsdp:Manufacturer><wsdp:ModelName>" + model + "</wsdp:ModelName>"
                + (page != null ? "<wsdp:PresentationUrl>" + page + "</wsdp:PresentationUrl>" : "") + "</wsdp:ThisModel></wsx:MetadataSection>"
                + "<wsx:MetadataSection Dialect=\"http://schemas.xmlsoap.org/ws/2006/02/devprof/ThisDevice\"><wsdp:ThisDevice><wsdp:FriendlyName>" + name + "</wsdp:FriendlyName></wsdp:ThisDevice></wsx:MetadataSection></wsx:Metadata></soap:Body></soap:Envelope>";
        }
        public static string WsdMeta(string host)
        {
            if (host == HpIp) return MetaXml("HP", "DeskJet 4100 series", "HP DeskJet 4100 series [4A2B9C]", "http://" + HpIp + "/");
            if (host == EpsonIp) return MetaXml("EPSON", "ET-2850 Series", "EPSON ET-2850 Series", "http://" + EpsonIp + ":80/PRESENTATION/BONJOUR");
            return null;
        }

        // a month of levels: the HP's black going steadily, its tri-colour already low, the Brother's toner going fast (buy soon)
        public static void SeedInk(InkHistoryFile f, DateTime today)
        {
            Action<string, string, int, int, int> track = (printer, supply, from, to, days) =>
            {
                for (int d = days; d >= 0; d -= 2)
                {
                    var p = (int)Math.Round(to + (from - to) * d / (double)days);
                    InkHistory.Record(f, printer, new[] { new Supply { Name = supply, Percent = p } }, today.AddDays(-d).AddHours(-1));
                }
            };
            track("HP DeskJet 4100 series", "Black Cartridge", 90, 62, 28);
            InkHistory.Record(f, "HP DeskJet 4100 series", new[] { new Supply { Name = "Tri-color Cartridge", Percent = 8 } }, today.AddDays(-40));   // the old one ran out ...
            track("HP DeskJet 4100 series", "Tri-color Cartridge", 34, 12, 24);                                                                         // ... a new one went in
            track(Brother, "Black Toner", 78, 38, 10);
        }
        public static void SeedHistory(PrintHistoryFile f, DateTime today)
        {
            Action<int, string, string, int, string, string> add = (minsAgo, printer, doc, pages, src, outcome) =>
                PrintHistory.Add(f, new PrintRecord { When = InkHistory.Iso(today.AddMinutes(-minsAgo)), Printer = printer, Document = doc, Pages = pages, Source = src, Outcome = outcome }, today);
            add(60 * 24 * 6, HpCopy, "School trip form.pdf", 2, "queue", "Printed");
            add(60 * 24 * 3, Brother, "Invoice 2026-117.pdf", 3, "queue", "Printed");
            add(60 * 26, HpCopy, "Garden photos (4 pictures)", 2, "Hallow Printer", "Sent");
            add(60 * 5, Brother, "Draft letter.docx", 1, "queue", "Cancelled");
            add(35, HpCopy, "Concert tickets.pdf", 2, "Hallow Printer", "Sent");
        }

        // things to print: a two-page PDF (Hallow Printer's own PDF writer, from the made-up letter) and three made-up photos
        public static byte[] LetterPdf() { return Pdf.FromJpegs(new List<byte[]> { PageJpeg(0), PageJpeg(0) }, new List<int> { 100, 100 }, Today); }
        public static Pix PhotoPix(int w, int h, int seed)
        {
            var p = new Pix(w, h); var rnd = new Random(seed);
            int skyTop = new[] { 0x4A90D9, 0xF08A5D, 0x6C5B9E }[seed % 3], skyLow = new[] { 0xBFE3F5, 0xFBD38D, 0xF3B5C8 }[seed % 3];
            double sunX = w * (0.25 + 0.5 * rnd.NextDouble()), sunY = h * 0.32, sunR = h * 0.11;
            for (int y = 0; y < h; y++)
            {
                double t = y / (double)h;
                for (int x = 0; x < w; x++)
                {
                    int c = Mix(skyTop, skyLow, Math.Min(1, t * 1.6));
                    double hill1 = h * (0.62 + 0.06 * Math.Sin(x / (double)w * 6.3 + seed)), hill2 = h * (0.74 + 0.05 * Math.Sin(x / (double)w * 9.1 + seed * 2));
                    if (y > hill2) c = Mix(0x2F6B3A, 0x1E4A27, (y - hill2) / (h - hill2 + 1));
                    else if (y > hill1) c = Mix(0x5E9E4F, 0x3F7D3A, (y - hill1) / (hill2 - hill1 + 1));
                    else { double dx = x - sunX, dy = y - sunY; if (dx * dx + dy * dy < sunR * sunR) c = 0xFFF2B0; }
                    p.P[y * w + x] = c;
                }
            }
            return p;
        }
        static int Mix(int a, int b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            Func<int, int> ch = sh => (int)Math.Round(((a >> sh) & 0xFF) * (1 - t) + ((b >> sh) & 0xFF) * t);
            return ch(16) << 16 | ch(8) << 8 | ch(0);
        }
        public static IPrintDoc Photos()
        {
            string err;
            return ImageDoc.FromBytes(new List<Tuple<string, byte[]>> {
                Tuple.Create("Beach.jpg", Imaging.EncodeJpeg(PhotoPix(900, 600, 1), 150, 88)),
                Tuple.Create("Hills.jpg", Imaging.EncodeJpeg(PhotoPix(900, 600, 2), 150, 88)),
                Tuple.Create("Sunset.jpg", Imaging.EncodeJpeg(PhotoPix(600, 900, 3), 150, 88)),
            }, out err);
        }
        public static IPrintDoc Letter() { string err; return PdfDoc.FromBytes("Boarding pass.pdf", LetterPdf(), out err); }
    }
}
