// Hallow Printer - a made-up home for --snap and the tests: two printers on Wi-Fi (one of them in Windows twice, "(Copy 1)", the
// other one with a changed address), a scanner, a few print jobs. Everything answers in-process in the shapes Windows, IPP, mDNS
// and eSCL use. Nothing is started, nothing goes over the network, and none of it is anybody's real printer, address or document.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HallowPrinter
{
    // the stand-in for Windows' printers and queues: a list in memory, every change recorded (the tests read Calls)
    public class FakePrinterSystem : IPrinterSystem
    {
        public List<PrinterInfo> List = new List<PrinterInfo>(); public List<PortInfo> PortList = new List<PortInfo>(); public List<JobInfo> JobList = new List<JobInfo>();
        public readonly List<string> Calls = new List<string>();
        public Func<string, string> Answer = call => null;   // what a change returns (null = done; Printers.AdminNeeded = "needs admin")
        public List<PrinterInfo> Printers() { lock (Calls) Calls.Add("list"); foreach (var p in List) HallowPrinter.Printers.Classify(p, PortList); return List.Select(Copy).ToList(); }
        static PrinterInfo Copy(PrinterInfo p) { return (PrinterInfo)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p, null); }
        public List<PortInfo> Ports() { return PortList.ToList(); }
        public List<JobInfo> Jobs() { return JobList.ToList(); }
        string Do(string call, Action apply) { lock (Calls) Calls.Add(call); var r = Answer(call); if (r == null && apply != null) apply(); return r; }
        PrinterInfo P(string n) { return List.FirstOrDefault(p => p.Name == n); }
        public string SetDefault(string printer) { return Do("default " + printer, () => { foreach (var p in List) p.IsDefault = p.Name == printer; }); }
        public string CancelJob(string printer, int id) { return Do("cancel " + printer + " #" + id, () => JobList.RemoveAll(j => j.Printer == printer && j.Id == id)); }
        public string PauseJob(string printer, int id) { return Do("pausejob " + printer + " #" + id, () => { foreach (var j in JobList.Where(j => j.Printer == printer && j.Id == id)) j.StatusMask |= 1; }); }
        public string ResumeJob(string printer, int id) { return Do("resumejob " + printer + " #" + id, () => { foreach (var j in JobList.Where(j => j.Printer == printer && j.Id == id)) j.StatusMask &= ~1; }); }
        public string CancelAll(string printer) { return Do("cancelall " + printer, () => JobList.RemoveAll(j => j.Printer == printer)); }
        public string Pause(string printer) { return Do("pause " + printer, () => { var p = P(printer); if (p != null) p.ExtStatus = 8; }); }
        public string Resume(string printer) { return Do("resume " + printer, () => { var p = P(printer); if (p != null) p.ExtStatus = 3; }); }
        public string TestPage(string printer) { return Do("testpage " + printer, null); }
        public string Remove(string printer) { return Do("remove " + printer, () => List.RemoveAll(p => p.Name == printer)); }
        public string SetPort(string printer, string host, int port, int protocol)
        {
            return Do("port " + printer + " " + host + ":" + port + "/" + protocol, () =>
            {
                var name = HallowPrinter.Printers.PortNameFor(host);
                if (!PortList.Any(x => x.Name == name)) PortList.Add(new PortInfo { Name = name, Host = host, Number = port, Protocol = protocol });
                var p = P(printer); if (p != null) { p.PortName = name; p.Status = 3; p.ExtStatus = 3; p.ErrorState = 2; }
            });
        }
        public string SetOnline(string printer) { return Do("online " + printer, () => { var p = P(printer); if (p != null) p.WorkOffline = false; }); }
        public string Rename(string printer, string newName) { return Do("rename " + printer + " -> " + newName, () => { var p = P(printer); if (p != null) p.Name = newName; }); }
        public string RestartSpooler(bool clearStuck) { return Do("spooler" + (clearStuck ? " clear" : ""), () => { if (clearStuck) JobList.Clear(); }); }
    }

    // admin steps without the admin prompt (tests and --snap): straight to the stand-in, recorded
    public class FakeElevator : IElevator
    {
        public readonly IPrinterSystem Sys; public int Prompts; public bool Decline;
        public FakeElevator(IPrinterSystem sys) { Sys = sys; }
        public List<AdminOutcome> Run(List<AdminStep> steps, out string error)
        {
            Prompts++; error = null;
            if (Decline) { error = "Not changed - the admin prompt was cancelled."; return null; }
            return Admin.Apply(Sys, steps).Select(o => o.Error == Printers.AdminNeeded ? new AdminOutcome { Step = o.Step } : o).ToList();
        }
    }
    public class FakeWia : IWia
    {
        public List<Scanner> Found = new List<Scanner>(); public byte[] Page;
        public List<Scanner> List() { return Found.ToList(); }
        public byte[] Scan(string id, int dpi, bool color, out string error) { error = Page == null ? "No page." : null; return Page; }
    }
    // 1.6: the stand-in for Windows' OCR: Answer decides what each page says (default: no text)
    public class FakeOcr : IOcr
    {
        public string Lang = "English (United States)"; public int Max = 10000, Reads; public Func<int, byte[], int, int, OcrPage> Answer;
        public string Language { get { return Lang; } }
        public int MaxSide { get { return Max; } }
        public OcrPage Read(byte[] gray, int w, int h) { Reads++; return Answer == null ? new OcrPage { W = w, H = h } : Answer(Reads, gray, w, h); }
    }
    public class FakeMdns : IMdns
    {
        public List<DnsRecord> Records = new List<DnsRecord>(); public int Asked;
        public List<DnsRecord> Browse(IList<string> services, int ms) { Asked++; return Records.ToList(); }
    }
    public class NoUdp : IUdp { public byte[] Exchange(string host, int port, byte[] request, int timeoutMs) { return null; } }

    // the made-up printers' own answers: IPP Get-Printer-Attributes, eSCL, by address
    public class DemoNet : INet
    {
        public readonly List<string> Seen = new List<string>(); public byte[] PageJpeg; int jobs;
        public readonly List<string> CleanJobs = new List<string>(); public HttpResult CleanAnswer; public int CleanPolls, CleanDoneAfter = 2; public string CleanEnd = "Completed";   // 1.2
        public bool FeederCaps; public int FeederPages = 3; int feederLeft = -1;   // 1.1: a scanner with a document feeder
        public int Printed; public bool HpUsage = true;   // 1.5: pages printed since the start (added to every counter); the HP answers its usage page
        public HttpResult Send(string method, string url, string contentType, byte[] body, int timeoutMs)
        {
            lock (Seen) Seen.Add(method + " " + url);
            Uri u = new Uri(url); var host = u.Host;
            if (u.AbsolutePath.StartsWith("/ipp/") && method == "POST")
            {
                IppMessage req; try { req = Ipp.Decode(body); } catch { return new HttpResult { Status = 400 }; }
                var info = Demo.Ipp.FirstOrDefault(x => x.Item1 == host);
                if (info == null) return new HttpResult { Status = -1, Error = "Nothing answered at that address." };
                return new HttpResult { Status = 200, Body = Ipp.Encode(Demo.IppAnswer(req.RequestId, info.Item2, Printed)), ContentType = "application/ipp" };
            }
            if (u.AbsolutePath == PageHistory.HpUsagePath && method == "GET") return host == Demo.HpIp && HpUsage ? new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes(Demo.HpUsageXml(Demo.HpPages + Printed, Demo.HpColorPages + Printed / 3)) } : new HttpResult { Status = 404 };   // 1.5
            if (u.AbsolutePath == HpClean.CapPath && method == "GET") return host == Demo.HpIp ? new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes(Demo.CleanCap) } : new HttpResult { Status = 404 };   // 1.2
            if (u.AbsolutePath == HpClean.DefaultJobPath && method == "POST" && host == Demo.HpIp) { CleanJobs.Add(Encoding.UTF8.GetString(body ?? new byte[0])); return CleanAnswer != null ? CleanAnswer : new HttpResult { Status = 201, Location = "/Jobs/JobList/" + (100 + CleanJobs.Count) }; }
            if (u.AbsolutePath.StartsWith("/Jobs/JobList/") && method == "GET") { CleanPolls++; return new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes("<j:Job xmlns:j=\"http://www.hp.com/schemas/imaging/con/ledm/jobs/2009/04/30\"><j:JobState>" + (CleanPolls >= CleanDoneAfter ? CleanEnd : "Processing") + "</j:JobState></j:Job>") }; }
            if (u.AbsolutePath.StartsWith("/wsd") && method == "POST") { var meta = Demo.WsdMeta(host); return meta == null ? new HttpResult { Status = -1, Error = "Nothing answered at that address." } : new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes(meta) }; }   // 1.1
            if (u.AbsolutePath.EndsWith("/ScannerCapabilities")) return new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes(FeederCaps ? Demo.CapsXmlFeeder : Demo.CapsXml) };
            if (u.AbsolutePath.EndsWith("/ScanJobs") && method == "POST" && body != null && Encoding.UTF8.GetString(body).Contains(">Feeder<")) { feederLeft = FeederPages; jobs++; return new HttpResult { Status = 201, Location = "/eSCL/ScanJobs/" + jobs }; }
            if (u.AbsolutePath.EndsWith("/NextDocument") && feederLeft >= 0) { if (feederLeft == 0) { feederLeft = -1; return new HttpResult { Status = 404 }; } feederLeft--; return new HttpResult { Status = 200, Body = Demo.PageJpeg(feederLeft % 2 == 0 ? -1.5 : 0.5), ContentType = "image/jpeg" }; }
            if (u.AbsolutePath.EndsWith("/ScannerStatus")) return new HttpResult { Status = 200, Body = Encoding.UTF8.GetBytes("<scan:ScannerStatus xmlns:scan=\"" + Escl.ScanNs + "\" xmlns:pwg=\"" + Escl.PwgNs + "\"><pwg:State>Idle</pwg:State></scan:ScannerStatus>") };
            if (u.AbsolutePath.EndsWith("/ScanJobs") && method == "POST") { jobs++; return new HttpResult { Status = 201, Location = "/eSCL/ScanJobs/" + jobs }; }
            if (u.AbsolutePath.EndsWith("/NextDocument")) return new HttpResult { Status = 200, Body = PageJpeg ?? (PageJpeg = Demo.PageJpeg(2.5)), ContentType = "image/jpeg" };
            return new HttpResult { Status = -1, Error = "Nothing answered at that address." };
        }
        public string Download(string url, string file) { return "Not in --snap."; }
    }

    public static partial class Demo
    {
        public static readonly DateTime Today = new DateTime(2026, 12, 2, 14, 5, 0);
        // 1.2: what an HP DeskJet 4100 lists at /DevMgmt/InternalPrintCap.xml (trimmed)
        public const string CleanCap = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><ipcap:InternalPrintCap xmlns:ipcap=\"http://www.hp.com/schemas/imaging/con/ledm/internalprintcap/2008/03/21\" xmlns:ipdyn=\"http://www.hp.com/schemas/imaging/con/ledm/internalprintdyn/2008/03/21\">"
            + "<ipcap:JobUrl>/DevMgmt/InternalPrintDyn.xml</ipcap:JobUrl><ipcap:JobTypesSupport><ipdyn:JobType>cleaningPage</ipdyn:JobType><ipdyn:JobType>cleaningPageLevel2</ipdyn:JobType><ipdyn:JobType>configurationPage</ipdyn:JobType><ipdyn:JobType>pqDiagnosticsPage</ipdyn:JobType></ipcap:JobTypesSupport></ipcap:InternalPrintCap>";
        public const string Hp = "hp4a2b9c (HP DeskJet 4100 series)", HpCopy = "hp4a2b9c (HP DeskJet 4100 series) (Copy 1)", HpDriver = "HP DeskJet 4100 series";
        public const string Brother = "Brother HL-L2350DW series";
        public const string HpIp = "192.168.1.23", BrotherOld = "192.168.1.41", BrotherIp = "192.168.1.57", CanonIp = "192.168.1.88";

        public class Supplies { public string State = "idle"; public string[] Reasons = new string[0]; public string[] Names, Colors, Types; public int[] Levels, Lows; public string Model, Info, Media = "na_letter_8.5x11in"; public int Impressions = -1, Mono = -1, Color = -1; }   // 1.5: page counters (-1 = not sent)
        public static readonly List<Tuple<string, Supplies>> Ipp = new List<Tuple<string, Supplies>> {
            Tuple.Create(HpIp, new Supplies { Model = "HP DeskJet 4100 series", Names = new[] { "Black Cartridge", "Tri-color Cartridge" }, Colors = new[] { "#000000", "#00FFFF#FF00FF#FFFF00" }, Types = new[] { "ink-cartridge", "ink-cartridge" }, Levels = new[] { 62, 12 }, Lows = new[] { 5, 5 }, Info = "http://" + HpIp + "/" }),
            Tuple.Create(BrotherIp, new Supplies { Model = "Brother HL-L2350DW series", Names = new[] { "Black Toner" }, Colors = new[] { "#000000" }, Types = new[] { "toner-cartridge" }, Levels = new[] { 38 }, Lows = new[] { 10 }, Reasons = new[] { "media-empty-error" }, State = "stopped", Info = "http://" + BrotherIp + "/", Impressions = 8215 }),
            Tuple.Create(CanonIp, new Supplies { Model = "Canon TS5300 series", Names = new[] { "PGBK", "BK", "C", "M", "Y" }, Colors = new[] { "#000000", "#000000", "#00FFFF", "#FF00FF", "#FFFF00" }, Types = new[] { "ink-cartridge", "ink-cartridge", "ink-cartridge", "ink-cartridge", "ink-cartridge" }, Levels = new[] { 70, 55, 40, 0, 80 }, Lows = new[] { 10, 10, 10, 10, 10 }, Mono = 640, Color = 1105 }),
        };
        public static IppMessage IppAnswer(int requestId, Supplies s) { return IppAnswer(requestId, s, 0); }
        public static IppMessage IppAnswer(int requestId, Supplies s, int printed)
        {
            var m = new IppMessage { Code = 0, RequestId = requestId };
            var op = new IppGroup { Tag = HallowPrinter.Ipp.OperationGroup };
            op.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Charset, "attributes-charset", "utf-8")); op.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.NaturalLanguage, "attributes-natural-language", "en"));
            m.Groups.Add(op);
            var g = new IppGroup { Tag = HallowPrinter.Ipp.PrinterGroup };
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Text, "printer-make-and-model", s.Model));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Enum, "printer-state", s.State == "processing" ? 4 : s.State == "stopped" ? 5 : 3));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Keyword, "printer-state-reasons", s.Reasons.Length == 0 ? new object[] { "none" } : s.Reasons.Cast<object>().ToArray()));
            if (s.Info != null) g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Uri, "printer-more-info", s.Info));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Name, "marker-names", s.Names.Cast<object>().ToArray()));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Name, "marker-colors", s.Colors.Cast<object>().ToArray()));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Keyword, "marker-types", s.Types.Cast<object>().ToArray()));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Integer, "marker-levels", s.Levels.Cast<object>().ToArray()));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Integer, "marker-low-levels", s.Lows.Cast<object>().ToArray()));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Keyword, "media-ready", s.Media));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.BegCollection, "media-col-ready", new byte[0]));   // a collection, to be skipped
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.MemberAttrName, "", "media-size-name"));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Keyword, "", s.Media));
            g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.EndCollection, "", new byte[0]));
            // 1.5: page counters - a plain count, or the black-and-white / colour split as a collection
            if (s.Impressions >= 0) g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Integer, "printer-impressions-completed", s.Impressions + printed));
            if (s.Mono >= 0 || s.Color >= 0)
            {
                g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.BegCollection, "printer-impressions-completed-col", new byte[0]));
                if (s.Mono >= 0) { g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.MemberAttrName, "", "monochrome")); g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Integer, "", s.Mono + printed / 2)); }
                if (s.Color >= 0) { g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.MemberAttrName, "", "full-color")); g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.Integer, "", s.Color + printed - printed / 2)); }
                g.Attrs.Add(HallowPrinter.Ipp.Attr(HallowPrinter.Ipp.EndCollection, "", new byte[0]));
            }
            m.Groups.Add(g);
            return m;
        }

        // what the made-up printers say to an mDNS question
        public static List<DnsRecord> Network()
        {
            var l = new List<DnsRecord>();
            Action<string, string, string, string, string[], int[], Dictionary<string, string>> dev = (inst, host, ip, model, svcs, ports, txt) =>
            {
                for (int i = 0; i < svcs.Length; i++)
                {
                    var full = inst + "." + svcs[i] + ".local";
                    l.Add(new DnsRecord { Name = svcs[i] + ".local", Type = DnsWire.PTR, Target = full });
                    l.Add(new DnsRecord { Name = full, Type = DnsWire.SRV, Target = host, Port = ports[i] });
                    var t = new Dictionary<string, string>(txt);
                    if (svcs[i].StartsWith("_ipp")) t["rp"] = "ipp/print";
                    if (svcs[i].StartsWith("_uscan")) t["rs"] = "eSCL";
                    l.Add(new DnsRecord { Name = full, Type = DnsWire.TXT, Txt = t });
                }
                l.Add(new DnsRecord { Name = host, Type = DnsWire.A, Target = ip });
            };
            dev("HP DeskJet 4100 series [4A2B9C]", "HP4A2B9C.local", HpIp, "HP DeskJet 4100 series", new[] { "_ipp._tcp", "_uscan._tcp", "_pdl-datastream._tcp" }, new[] { 631, 8080, 9100 },
                new Dictionary<string, string> { { "ty", "HP DeskJet 4100 series" }, { "uuid", "1c852a4d-b800-1f08-abcd-00000a4a2b9c" }, { "adminurl", "http://HP4A2B9C.local./#hId-pgWebServices" } });
            dev("Brother HL-L2350DW series", "BRN000DEMO0001.local", BrotherIp, "Brother HL-L2350DW series", new[] { "_ipp._tcp", "_pdl-datastream._tcp" }, new[] { 631, 9100 },
                new Dictionary<string, string> { { "ty", "Brother HL-L2350DW series" }, { "product", "(Brother HL-L2350DW series)" } });
            dev("Canon TS5300 series", "CANON0DEMO.local", CanonIp, "Canon TS5300 series", new[] { "_ipp._tcp", "_uscan._tcp" }, new[] { 631, 80 },
                new Dictionary<string, string> { { "ty", "Canon TS5300 series" } });
            return l;
        }

        public static FakePrinterSystem Printers(bool withDuplicate)
        {
            var s = new FakePrinterSystem();
            s.PortList.Add(new PortInfo { Name = "IP_" + BrotherOld, Host = BrotherOld, Number = 9100, Protocol = 1 });
            if (withDuplicate) s.List.Add(new PrinterInfo { Name = Hp, Driver = HpDriver, PortName = "WSD-8c41a7f0-0000-4000-8000-00000000d3a1.003c", Status = 7, ExtStatus = 7, ErrorState = 9 });
            s.List.Add(new PrinterInfo { Name = HpCopy, Driver = HpDriver, PortName = "WSD-1f9e2b33-0000-4000-8000-00000000a2b9.003c", IsDefault = true, Status = 4, ExtStatus = 4 });
            s.List.Add(new PrinterInfo { Name = Brother, Driver = "Brother HL-L2350DW series", PortName = "IP_" + BrotherOld, Status = 7, ExtStatus = 7, ErrorState = 9 });
            s.List.Add(new PrinterInfo { Name = "Microsoft Print to PDF", Driver = "Microsoft Print To PDF", PortName = "PORTPROMPT:" });
            s.List.Add(new PrinterInfo { Name = "OneNote (Desktop)", Driver = "Send to Microsoft OneNote 16 Driver", PortName = "nul:" });
            s.JobList.Add(new JobInfo { Printer = HpCopy, Id = 12, Document = "Boarding pass.pdf", Owner = "demo", Pages = 2, PagesPrinted = 0, Size = 412000, StatusMask = 16, Submitted = Today.AddMinutes(-2) });
            s.JobList.Add(new JobInfo { Printer = HpCopy, Id = 13, Document = "Lemon cake recipe.docx", Owner = "demo", Pages = 1, Size = 96000, StatusMask = 0, Submitted = Today.AddMinutes(-1) });
            s.JobList.Add(new JobInfo { Printer = Brother, Id = 7, Document = "Invoice 2026-118.pdf", Owner = "demo", Pages = 3, Size = 1250000, StatusMask = 2 | 32, Submitted = Today.AddHours(-1) });
            return s;
        }

        public static Controller Make(bool withDuplicate)
        {
            var sys = Printers(withDuplicate);
            var w = new World { Sys = sys, Net = new DemoNet(), Udp = new NoUdp(), Mdns = new FakeMdns { Records = Network() }, Wia = new FakeWia(), Elevator = new FakeElevator(sys), Games = new FakeGames(),
                RunKey = new FileRunKey(null), Wsd = new FakeWsd { Answers = WsdAnswers() }, Printer = new FakePrintOut(),   // 1.1
                Ocr = new FakeOcr() };   // 1.6
            var s = PrinterSettings.Fix(new PrinterSettings());
            var c = new Controller(w, s, true) { Now = () => Today };
            return c;
        }

        public const string CapsXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<scan:ScannerCapabilities xmlns:scan=\"http://schemas.hp.com/imaging/escl/2011/05/03\" xmlns:pwg=\"http://www.pwg.org/schemas/2010/12/sm\">"
            + "<pwg:Version>2.63</pwg:Version><pwg:MakeAndModel>HP DeskJet 4100 series</pwg:MakeAndModel><pwg:SerialNumber>DEMO000000</pwg:SerialNumber>"
            + "<scan:Platen><scan:PlatenInputCaps><scan:MinWidth>8</scan:MinWidth><scan:MaxWidth>2550</scan:MaxWidth><scan:MinHeight>8</scan:MinHeight><scan:MaxHeight>3508</scan:MaxHeight>"
            + "<scan:SettingProfiles><scan:SettingProfile><scan:ColorModes><scan:ColorMode>BlackAndWhite1</scan:ColorMode><scan:ColorMode>Grayscale8</scan:ColorMode><scan:ColorMode>RGB24</scan:ColorMode></scan:ColorModes>"
            + "<scan:DocumentFormats><pwg:DocumentFormat>image/jpeg</pwg:DocumentFormat><pwg:DocumentFormat>application/pdf</pwg:DocumentFormat></scan:DocumentFormats>"
            + "<scan:SupportedResolutions><scan:DiscreteResolutions><scan:DiscreteResolution><scan:XResolution>75</scan:XResolution><scan:YResolution>75</scan:YResolution></scan:DiscreteResolution>"
            + "<scan:DiscreteResolution><scan:XResolution>100</scan:XResolution><scan:YResolution>100</scan:YResolution></scan:DiscreteResolution>"
            + "<scan:DiscreteResolution><scan:XResolution>200</scan:XResolution><scan:YResolution>200</scan:YResolution></scan:DiscreteResolution>"
            + "<scan:DiscreteResolution><scan:XResolution>300</scan:XResolution><scan:YResolution>300</scan:YResolution></scan:DiscreteResolution>"
            + "<scan:DiscreteResolution><scan:XResolution>600</scan:XResolution><scan:YResolution>600</scan:YResolution></scan:DiscreteResolution>"
            + "</scan:DiscreteResolutions></scan:SupportedResolutions></scan:SettingProfile></scan:SettingProfiles></scan:PlatenInputCaps></scan:Platen></scan:ScannerCapabilities>";

        // a made-up scanned page: a short letter (blocks for the heading and the lines of text) on white, turned by `deg` degrees
        public static Pix PagePix(int w, int h, double deg)
        {
            var p = new Pix(w, h); for (int i = 0; i < p.P.Length; i++) p.P[i] = 0xFCFCFA;
            var rects = new List<int[]>();   // x, y, width, height, colour
            int m = w / 8; double u = w / 850.0;
            rects.Add(new[] { m, m, (int)(260 * u), (int)(26 * u), 0x2A3A5A });
            rects.Add(new[] { w - m - (int)(150 * u), m, (int)(150 * u), (int)(70 * u), 0x36A5D0 });
            int y = m + (int)(120 * u); var rnd = new Random(7);
            for (int line = 0; line < 22; line++)
            {
                if (line == 6 || line == 14) { y += (int)(18 * u); continue; }
                int len = (int)((w - 2 * m) * (line % 7 == 6 ? 0.45 : 0.82 + rnd.NextDouble() * 0.18));
                rects.Add(new[] { m, y, len, Math.Max(2, (int)(9 * u)), 0x30302E }); y += (int)(26 * u);
            }
            rects.Add(new[] { m, y + (int)(30 * u), (int)(180 * u), Math.Max(2, (int)(9 * u)), 0x30302E });
            var a = deg * Math.PI / 180; double s = Math.Sin(a), c = Math.Cos(a), cx = w / 2.0, cy = h / 2.0;
            for (int yy = 0; yy < h; yy++)
                for (int xx = 0; xx < w; xx++)
                {
                    // the unturned point this pixel shows
                    double dx = xx - cx, dy = yy - cy; double ux = dx * c + dy * s + cx, uy = -dx * s + dy * c + cy;
                    foreach (var r in rects) if (ux >= r[0] && ux < r[0] + r[2] && uy >= r[1] && uy < r[1] + r[3]) { p.P[yy * w + xx] = r[4]; break; }
                }
            return p;
        }
        public static byte[] PageJpeg(double deg) { return Imaging.EncodeJpeg(PagePix(850, 1100, deg), 100, 85); }
    }
}
