// Hallow Printer tests. Strict rules: no real printer, no real spooler, no admin prompt, no network beyond 127.0.0.1.
// HALLOW_PRINTER_TESTDIR = %TEMP%\HallowPrinterTest<pid>, so settings, status.json and saved scans go there. Stand-ins in this
// process: a fake IPP / eSCL printer and a fake GitHub (HTTP on 127.0.0.1), a fake SNMP responder and fake mDNS printers (UDP on
// 127.0.0.1), and FakePrinterSystem (Demo.cs) for Windows' printers and queues. Everything is made-up data; the temp folder is
// removed file by file at the end.
//   tests\PrinterTests.exe
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;

namespace HallowPrinter.Tests
{
    public class Req { public string Method, Path, ContentType; public byte[] Body; }
    public class Resp { public int Status = 200; public byte[] Body = new byte[0]; public string Location, ContentType = "application/octet-stream"; }

    // a tiny HTTP server on 127.0.0.1 (a printer's IPP and eSCL pages, the GitHub API)
    public class StandIn : IDisposable
    {
        readonly TcpListener l; public int Port; public Func<Req, Resp> Handle; public readonly List<Req> Seen = new List<Req>(); volatile bool stop;
        public string Url { get { return "http://127.0.0.1:" + Port; } }
        public StandIn(Func<Req, Resp> h)
        {
            Handle = h; l = new TcpListener(IPAddress.Loopback, 0); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port;
            new Thread(() =>
            {
                while (!stop)
                {
                    TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                    new Thread(() => Serve(c)) { IsBackground = true }.Start();
                }
            }) { IsBackground = true }.Start();
        }
        static string Line(Stream s)
        {
            var b = new List<byte>(); int x;
            while ((x = s.ReadByte()) >= 0 && x != '\n') b.Add((byte)x);
            return Encoding.ASCII.GetString(b.ToArray()).TrimEnd('\r');
        }
        void Serve(TcpClient c)
        {
            try
            {
                using (c) using (var s = c.GetStream())
                {
                    var first = Line(s); var parts = first.Split(' ');
                    var req = new Req { Method = parts[0], Path = parts.Length > 1 ? parts[1] : "/" };
                    int len = 0; string line;
                    while (!string.IsNullOrEmpty(line = Line(s)))
                    {
                        var i = line.IndexOf(':'); if (i < 0) continue;
                        var k = line.Substring(0, i).Trim().ToLowerInvariant(); var v = line.Substring(i + 1).Trim();
                        if (k == "content-length") int.TryParse(v, out len); if (k == "content-type") req.ContentType = v;
                    }
                    req.Body = new byte[len]; int got = 0; while (got < len) { int n = s.Read(req.Body, got, len - got); if (n <= 0) break; got += n; }
                    lock (Seen) Seen.Add(req);
                    var res = Handle(req) ?? new Resp { Status = 404 };
                    var head = "HTTP/1.1 " + res.Status + " X\r\nContent-Length: " + res.Body.Length + "\r\nConnection: close\r\nContent-Type: " + res.ContentType + "\r\n" + (res.Location != null ? "Location: " + res.Location + "\r\n" : "") + "\r\n";
                    var hb = Encoding.ASCII.GetBytes(head); s.Write(hb, 0, hb.Length); s.Write(res.Body, 0, res.Body.Length); s.Flush();
                }
            }
            catch { }
        }
        public void Dispose() { stop = true; try { l.Stop(); } catch { } }
    }

    // a UDP stand-in on 127.0.0.1 (SNMP agent or mDNS responder): answer(request) -> reply or null
    public class UdpStandIn : IDisposable
    {
        readonly UdpClient u; public int Port; volatile bool stop; public readonly List<byte[]> Seen = new List<byte[]>();
        public UdpStandIn(Func<byte[], byte[]> answer)
        {
            u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); Port = ((IPEndPoint)u.Client.LocalEndPoint).Port;
            new Thread(() =>
            {
                while (!stop)
                {
                    try
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0); var b = u.Receive(ref from);
                        lock (Seen) Seen.Add(b);
                        var r = answer(b); if (r != null) u.Send(r, r.Length, from);
                    }
                    catch { if (stop) return; }
                }
            }) { IsBackground = true }.Start();
        }
        public void Dispose() { stop = true; try { u.Close(); } catch { } }
    }

    public static partial class Run
    {
        static int pass, fail;
        static void Ok(bool c, string name) { if (c) { pass++; Console.WriteLine("ok   " + name); } else { fail++; Console.WriteLine("FAIL " + name); } }
        static string Dir;

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Dir = Path.Combine(Path.GetTempPath(), "HallowPrinterTest" + Process.GetCurrentProcess().Id);
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TESTDIR", Dir);
            Environment.SetEnvironmentVariable("HALLOW_SYSTEM_LIGHT", "0");
            Directory.CreateDirectory(Dir);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Program.LoadTheme(app);
            try
            {
                Ok(Paths.TestMode && Paths.Dir == Dir && Paths.DefaultScans.StartsWith(Dir), "test mode is on (settings and scans are in the temp folder)");
                Ok(typeof(Program).Assembly.GetName().Version.ToString() == "1.6.0.0" && FileVersion() == "1.6.0.0" && Program.Version == "1.6", "version 1.6 / FileVersion 1.6.0.0");
                Safety();
                ArgParser();
                HomeNetwork();
                IppEncoding();
                IppDecoding();
                IppOverHttp();
                SnmpEncoding();
                SnmpOverUdp();
                MdnsWire();
                MdnsOverUdp();
                DuplicateRules();
                PortClassify();
                RepointRules();
                AdminChecks();
                ChangesAskFirst();
                PdfWriter();
                ImagingRules();
                EsclRules();
                ScanSaving();
                AlertRules();
                SettingsDefaults();
                StatusPrivacy();
                PipeRoundTrip();
                UpdateCheck();
                Tests11();
                Tests12();   // tests\PrinterTests12.cs (1.2: Clean print head, quick paper check)
                Tests13();   // tests\PrinterTests13.cs (1.3: print quality report, cleaning history)
                Tests14();   // tests\PrinterTests14.cs (1.4: how did the page come out, cartridges that print faint)
                Tests15();   // tests\PrinterTests15.cs (1.5: pages printed chart, pages per cartridge)
                Tests16();   // tests\PrinterTests16.cs (1.6: scan documents, searchable PDFs, tidying per page)
                UiSmoke();
                CloseQuits();   // tests\QuitTests.cs (1.3: closing the window no longer crashes) - last: quitting stops the app's pipe
            }
            catch (Exception e) { fail++; Console.WriteLine("FAIL exception: " + e); }
            Family.Stopping = true;
            Cleanup();
            Console.WriteLine();
            Console.WriteLine(pass + " passed, " + fail + " failed");
            return fail == 0 ? 0 : 1;
        }
        static string FileVersion() { var a = (System.Reflection.AssemblyFileVersionAttribute)Attribute.GetCustomAttribute(typeof(Program).Assembly, typeof(System.Reflection.AssemblyFileVersionAttribute)); return a == null ? null : a.Version; }
        static void Cleanup()
        {
            try
            {
                var root = Path.GetFullPath(Dir); var tmp = Path.GetFullPath(Path.GetTempPath());
                if (!Path.GetFileName(root).StartsWith("HallowPrinterTest") || !root.StartsWith(tmp, StringComparison.OrdinalIgnoreCase)) return;
                foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) if (f.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } catch { }
                foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length)) if (d.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) try { Directory.Delete(d, false); } catch { }
                Directory.Delete(root, false);
            }
            catch { }
        }
        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", " "); }

        // ================================================================ safety: the real parts do nothing in test mode
        static void Safety()
        {
            var real = new RealPrinterSystem();
            Ok(real.Printers().Count == 0 && real.Jobs().Count == 0 && real.Ports().Count == 0, "test mode: Windows' real printers and queues are never listed");
            var refusals = new[] { real.Remove("x"), real.SetPort("x", "192.168.1.5", 9100, 1), real.SetOnline("x"), real.Rename("x", "y"), real.RestartSpooler(true), real.CancelAll("x"), real.SetDefault("x"), real.TestPage("x"), real.CancelJob("x", 1), real.Pause("x") };
            Ok(refusals.All(r => r != null && r.StartsWith("Test mode")), "test mode: every change to a real printer or the spooler is refused");
            string err; var el = new RealElevator().Run(new List<AdminStep> { new AdminStep { Kind = "spooler" } }, out err);
            Ok(el == null && err != null && err.Contains("never"), "test mode: never asks for admin");
            Ok(Admin.Main(Admin.Encode(new List<AdminStep> { new AdminStep { Kind = "spooler" } }), Path.Combine(Dir, @"HallowPrinter\admin\result-" + new string('a', 32) + ".json")) == 3, "test mode: the elevated helper refuses to run");
            Ok(new RealWia().List().Count == 0, "test mode: no real scanner is asked (WIA)");
            string werr; Ok(new RealWia().Scan("x", 300, true, out werr) == null && werr != null, "test mode: no real scan");
            Ok(Net.Permitted("http://127.0.0.1:1234/ipp/print", false) && !Net.Permitted("http://192.168.1.23:631/ipp/print", false) && !Net.Permitted("https://api.github.com/repos", true), "test mode: HTTP only to this PC (the stand-ins)");
            var hr = new RealNet().Send("POST", "http://192.168.1.23:631/ipp/print", "application/ipp", new byte[] { 1 }, 500);
            Ok(hr.Status == -2 && hr.Error != null, "test mode: a home-network printer address is refused before anything is sent");
            Ok(new RealUdp().Exchange("192.168.1.23", 161, new byte[] { 0x30, 0 }, 200) == null && !Net.UdpPermitted("192.168.1.23") && Net.UdpPermitted("127.0.0.1"), "test mode: UDP (SNMP) only to this PC");
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS", null);
            Ok(new RealMdns().Browse(Discovery.Services, 200).Count == 0, "test mode: no multicast query on the real network");
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS", "192.168.1.5:5353");
            Ok(new RealMdns().Browse(Discovery.Services, 200).Count == 0, "test mode: the mDNS stand-in must be on this PC");
            Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS", null);
            Ok(Updater.Api.StartsWith("http://127.0.0.1"), "test mode: the GitHub API is the stand-in");
            var srcDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), @"..\src"));
            var code = Directory.Exists(srcDir) ? string.Join("\n", Directory.GetFiles(srcDir, "*.cs").Select(File.ReadAllText)) : "";
            Ok(code.Length > 0 && !Regex.IsMatch(code, @"PrinterDriver|DeletePrinterDriver|Remove-PrinterDriver|pnputil", RegexOptions.IgnoreCase), "drivers are never removed (no driver API anywhere in the code)");
            Ok(code.Length > 0 && !code.Contains("SetRequest") && !code.Contains("0xA3"), "SNMP is read only (no SET request in the code)");
        }
        static void ArgParser()
        {
            Ok(Program.Main(new[] { "--snap" }) == 2, "a bare --snap returns at once (never starts the real app)");
            Ok(Program.Main(new[] { "--bogus" }) == 2, "an unknown flag returns at once (never starts the real app)");
            Ok(Program.Main(new[] { "--admin" }) == 2, "--admin without a plan returns at once");
            Ok(Program.Main(new[] { "--admin", "e30=", "x.json" }) == 3, "--admin in test mode returns at once (never elevated work)");
        }
        static void HomeNetwork()
        {
            Ok(Net.HomeHost("192.168.1.23") && Net.HomeHost("10.0.0.5") && Net.HomeHost("172.20.1.1") && Net.HomeHost("169.254.3.4") && Net.HomeHost("HP4A2B9C.local") && Net.HomeHost("printer") && Net.HomeHost("fe80::1"), "home network: private addresses, .local and single-word names");
            Ok(!Net.HomeHost("8.8.8.8") && !Net.HomeHost("example.com") && !Net.HomeHost("172.32.0.1") && !Net.HomeHost("") && !Net.HomeHost("printer.example.org"), "home network: public addresses and internet names are not");
        }

        // ================================================================ IPP
        static void IppEncoding()
        {
            var m = Ipp.GetPrinterAttributes("ipp://192.168.1.23:631/ipp/print", 0x01020304);
            var b = Ipp.Encode(m);
            Ok(b[0] == 2 && b[1] == 0 && b[2] == 0 && b[3] == 0x0B && b[4] == 1 && b[5] == 2 && b[6] == 3 && b[7] == 4 && b[8] == Ipp.OperationGroup, "IPP: header = version 2.0, Get-Printer-Attributes, request id, operation group");
            Ok(b[9] == Ipp.Charset && b[10] == 0 && b[11] == 18 && Encoding.ASCII.GetString(b, 12, 18) == "attributes-charset" && b[30] == 0 && b[31] == 5 && Encoding.ASCII.GetString(b, 32, 5) == "utf-8", "IPP: attributes-charset first, exactly as RFC 8010 lays it out");
            Ok(b[b.Length - 1] == Ipp.EndOfAttributes, "IPP: ends with end-of-attributes");
            var back = Ipp.Decode(b); var ra = back.Find("requested-attributes");
            Ok(back.Code == 0x0B && back.RequestId == 0x01020304 && ra != null && ra.Values.Count == Ipp.Wanted.Length && ra.Texts.Contains("marker-levels"), "IPP: the request decodes back (extra values have no name)");
            int nameless = 0; for (int i = 0; i + 2 < b.Length; i++) if (b[i] == Ipp.Keyword && b[i + 1] == 0 && b[i + 2] == 0) nameless++;
            Ok(nameless == Ipp.Wanted.Length - 1, "IPP: requested-attributes values 2..n are sent with an empty name");
            Ok(Ipp.HttpUrl("ipp://h:631/ipp/print") == "http://h:631/ipp/print" && Ipp.HttpUrl("ipps://h:443/ipp/print") == "https://h:443/ipp/print" && Ipp.PrinterUri("fe80::1", 631, "/ipp/print", false) == "ipp://[fe80::1]:631/ipp/print", "IPP: ipp:// -> http://, IPv6 in brackets");
        }
        static void IppDecoding()
        {
            var ans = Ipp.Encode(Demo.IppAnswer(5, Demo.Ipp[0].Item2));
            var m = Ipp.Decode(ans); var r = Ipp.Report(m);
            Ok(m.Ok && m.RequestId == 5 && r.Ok && r.Model == "HP DeskJet 4100 series" && r.State == "idle", "IPP: model and state from the answer");
            Ok(r.Supplies.Count == 2 && r.Supplies[0].Name == "Black Cartridge" && r.Supplies[0].Percent == 62 && r.Supplies[0].Colors.SequenceEqual(new[] { "#000000" }), "IPP: marker-names / levels / colors -> the black cartridge at 62%");
            Ok(r.Supplies[1].Percent == 12 && r.Supplies[1].Colors.Count == 3 && r.Supplies[1].Low(15) && !r.Supplies[1].Empty && r.Supplies[1].LowPercent == 5, "IPP: the tri-colour cartridge: three colours, 12% = low at 15%");
            Ok(r.Reasons.Count == 0 && r.MediaReady.SequenceEqual(new[] { "na_letter_8.5x11in" }) && m.Find("media-col-ready") != null && m.Find("media-size-name") == null, "IPP: \"none\" is no reason; a collection is one value and its members are skipped");
            var br = Ipp.Report(Ipp.Decode(Ipp.Encode(Demo.IppAnswer(6, Demo.Ipp[1].Item2))));
            Ok(br.PaperOut && br.State == "stopped" && br.PlainReasons().Any(x => x.StartsWith("Out of paper")), "IPP: media-empty-error -> out of paper, in plain words");
            Ok(DeviceReport.Base("marker-supply-low-warning") == "marker-supply-low" && DeviceReport.Plain("toner-low-report") != null && DeviceReport.Plain("frobnicate") == null, "IPP: reason suffixes (-report / -warning / -error) understood; unknown ones left out");
            // special levels: -1 unknown, -3 some left, out of range
            var sm = Demo.IppAnswer(7, new Demo.Supplies { Model = "X", Names = new[] { "a", "b", "c" }, Colors = new[] { "none", "#ff00ff", "" }, Types = new[] { "ink", "ink", "ink" }, Levels = new[] { -1, -3, 250 }, Lows = new[] { 0, 0, 0 } });
            var sr = Ipp.Report(Ipp.Decode(Ipp.Encode(sm)));
            Ok(sr.Supplies[0].Percent == Supply.UnknownLevel && sr.Supplies[1].Percent == Supply.SomeLeft && sr.Supplies[1].Level == "some left" && sr.Supplies[2].Percent == Supply.UnknownLevel && !sr.Supplies[0].Low(15) && sr.Supplies[1].Colors.SequenceEqual(new[] { "#FF00FF" }), "IPP: unknown / \"some left\" / out-of-range levels are never called low");
            // textWithLanguage
            var tw = new IppMessage { Code = 0 }; var g = new IppGroup { Tag = Ipp.PrinterGroup };
            var lang = Encoding.ASCII.GetBytes("en"); var txt = Encoding.UTF8.GetBytes("Büro");
            var v = new List<byte> { 0, (byte)lang.Length }; v.AddRange(lang); v.Add(0); v.Add((byte)txt.Length); v.AddRange(txt);
            g.Attrs.Add(Ipp.Attr(Ipp.TextWithLanguage, "printer-location", v.ToArray())); tw.Groups.Add(g);
            Ok(Ipp.Decode(Ipp.Encode(tw)).Find("printer-location").Text == "Büro", "IPP: textWithLanguage values decode to their text");
            Func<byte[], bool> throws = x => { try { Ipp.Decode(x); return false; } catch (FormatException) { return true; } };
            Ok(throws(ans.Take(ans.Length - 7).ToArray()) && throws(new byte[] { 9, 9, 0, 0, 0, 0, 0, 1, 3 }) && throws(new byte[3]) && throws(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n<html>")), "IPP: cut-short, wrong-version and non-IPP answers are refused cleanly");
            var bad = Ipp.Report(new IppMessage { Code = 0x0406 });
            Ok(!bad.Ok && bad.Error.Contains("0406"), "IPP: an error status is reported, not read as supplies");
        }
        static void IppOverHttp()
        {
            using (var pr = new StandIn(q =>
            {
                if (q.Method != "POST" || q.Path != "/ipp/print" || q.ContentType != "application/ipp") return new Resp { Status = 400 };
                var m = Ipp.Decode(q.Body);
                return new Resp { Body = Ipp.Encode(Demo.IppAnswer(m.RequestId, Demo.Ipp[0].Item2)), ContentType = "application/ipp" };
            }))
            {
                var r = Ipp.Ask(new RealNet(), "ipp://127.0.0.1:" + pr.Port + "/ipp/print", 5000);
                Ok(r.Ok && r.Supplies.Count == 2 && pr.Seen.Count == 1 && Ipp.Decode(pr.Seen[0].Body).Find("printer-uri").Text.EndsWith(":" + pr.Port + "/ipp/print"), "IPP over HTTP: one POST (application/ipp) to the fake printer, the report comes back");
            }
            var none = Ipp.Ask(new RealNet(), "ipp://127.0.0.1:9/ipp/print", 1500);
            Ok(!none.Ok && none.Error != null, "IPP over HTTP: nothing listening = a clean \"no answer\"");
        }

        // ================================================================ SNMP
        static void SnmpEncoding()
        {
            Ok(Hex(Snmp.Int(0)) == "00" && Hex(Snmp.Int(127)) == "7F" && Hex(Snmp.Int(128)) == "00 80" && Hex(Snmp.Int(256)) == "01 00" && Hex(Snmp.Int(-1)) == "FF" && Hex(Snmp.Int(-129)) == "FF 7F", "SNMP: BER integers (two's complement, shortest form)");
            Ok(Hex(Snmp.OidBytes("1.3.6.1.2.1.1.1.0")) == "2B 06 01 02 01 01 01 00" && Hex(Snmp.OidBytes("1.3.6.1.2.1.43.11.1.1.9.1.200")) == "2B 06 01 02 01 2B 0B 01 01 09 01 81 48", "SNMP: OIDs (first two arcs together, base-128 for big arcs)");
            var req = new SnmpPdu { Version = 1, Community = "public", Type = Snmp.GetRequest, RequestId = 4242 };
            req.Vars.Add(new SnmpVar { Oid = Snmp.SysDescr, Tag = Snmp.Null });
            var b = Snmp.Encode(req);
            Ok(Hex(b) == "30 27 02 01 01 04 06 70 75 62 6C 69 63 A0 1A 02 02 10 92 02 01 00 02 01 00 30 0E 30 0C 06 08 2B 06 01 02 01 01 01 00 05 00", "SNMP: a v2c GET for sysDescr, byte for byte");
            var back = Snmp.Decode(b);
            Ok(back.Version == 1 && back.Community == "public" && back.Type == Snmp.GetRequest && back.RequestId == 4242 && back.Vars[0].Oid == Snmp.SysDescr, "SNMP: the request decodes back");
            var resp = new SnmpPdu { Type = Snmp.Response, RequestId = 9 };
            resp.Vars.Add(new SnmpVar { Oid = "1.3.6.1.2.1.43.11.1.1.9.1.1", Tag = Snmp.Integer, Value = -3L });
            resp.Vars.Add(new SnmpVar { Oid = "1.3.6.1.2.1.43.11.1.1.6.1.1", Tag = Snmp.OctetString, Value = Encoding.ASCII.GetBytes("Black Toner\0") });
            resp.Vars.Add(new SnmpVar { Oid = "1.3.6.1.2.1.25.3.5.1.2.1", Tag = Snmp.Gauge32, Value = 4000000000L });
            var rb = Snmp.Decode(Snmp.Encode(resp));
            Ok(rb.Vars[0].Num == -3 && rb.Vars[1].Str == "Black Toner" && rb.Vars[2].Num == 4000000000L, "SNMP: negative INTEGER, OCTET STRING (NUL trimmed) and an unsigned Gauge32 round-trip");
            Func<byte[], bool> throws = x => { try { Snmp.Decode(x); return false; } catch (FormatException) { return true; } };
            Ok(throws(b.Take(b.Length - 3).ToArray()) && throws(new byte[] { 0x30, 0x84, 0xFF, 0xFF, 0xFF, 0xFF }) && throws(new byte[] { 0x04, 0x01, 0x41 }), "SNMP: cut-short, huge-length and non-SNMP packets are refused cleanly");
            Ok(Snmp.Percent(50, 200) == 25 && Snmp.Percent(-3, 100) == Supply.SomeLeft && Snmp.Percent(-2, 100) == Supply.UnknownLevel && Snmp.Percent(40, -2) == 40 && Snmp.Percent(400, -2) == Supply.UnknownLevel && Snmp.Percent(120, 100) == 100 && Snmp.Percent(null, 100) == Supply.UnknownLevel, "SNMP: level / max-capacity as a percentage (-3 some left, -2 unknown, no max)");
            Ok(Snmp.ErrorBits(new byte[] { 0x40, 0x00 }).SequenceEqual(new[] { "media-empty" }) && Snmp.ErrorBits(new byte[] { 0x0C, 0x20 }).SequenceEqual(new[] { "door-open", "media-jam", "marker-supply-missing" }), "SNMP: hrPrinterDetectedErrorState bits -> reasons");
        }
        // a made-up SNMP agent: a Printer-MIB with a toner and a cyan ink, out of paper; GET and GET-NEXT only
        static void SnmpOverUdp()
        {
            var mib = new SortedDictionary<string, SnmpVar>(Comparer<string>.Create(CompareOid));
            Action<string, byte, object> put = (o, t, v) => mib[o] = new SnmpVar { Oid = o, Tag = t, Value = v };
            put(Snmp.SysDescr, Snmp.OctetString, Encoding.ASCII.GetBytes("Made Up LaserJet 100"));
            var e = Snmp.SuppliesEntry;
            put(e + ".3.1.1", Snmp.Integer, 1L); put(e + ".3.1.2", Snmp.Integer, 2L);
            put(e + ".5.1.1", Snmp.Integer, 3L); put(e + ".5.1.2", Snmp.Integer, 5L); put(e + ".5.1.3", Snmp.Integer, 4L);   // toner, ink, waste toner (not shown)
            put(e + ".6.1.1", Snmp.OctetString, Encoding.ASCII.GetBytes("Toner Cartridge")); put(e + ".6.1.2", Snmp.OctetString, Encoding.ASCII.GetBytes("Ink Cartridge 2")); put(e + ".6.1.3", Snmp.OctetString, Encoding.ASCII.GetBytes("Waste Toner Box"));
            put(e + ".8.1.1", Snmp.Integer, 2000L); put(e + ".8.1.2", Snmp.Integer, 100L); put(e + ".8.1.3", Snmp.Integer, 100L);
            put(e + ".9.1.1", Snmp.Integer, 300L); put(e + ".9.1.2", Snmp.Integer, 64L); put(e + ".9.1.3", Snmp.Integer, 90L);
            put(Snmp.ColorantValue + ".1", Snmp.OctetString, Encoding.ASCII.GetBytes("black")); put(Snmp.ColorantValue + ".2", Snmp.OctetString, Encoding.ASCII.GetBytes("cyan"));
            put(Snmp.ErrorState + ".1", Snmp.OctetString, new byte[] { 0x40, 0x00 });
            var types = new List<byte>(); var communities = new List<string>();
            using (var agent = new UdpStandIn(raw =>
            {
                var q = Snmp.Decode(raw); lock (types) { types.Add(q.Type); communities.Add(q.Community); }
                var a = new SnmpPdu { Version = q.Version, Community = q.Community, Type = Snmp.Response, RequestId = q.RequestId };
                foreach (var v in q.Vars)
                {
                    SnmpVar hit = null;
                    if (q.Type == Snmp.GetRequest) mib.TryGetValue(v.Oid, out hit);
                    else if (q.Type == Snmp.GetNextRequest) hit = mib.Values.FirstOrDefault(x => CompareOid(x.Oid, v.Oid) > 0);
                    a.Vars.Add(hit ?? new SnmpVar { Oid = v.Oid, Tag = q.Type == Snmp.GetNextRequest ? Snmp.EndOfMib : Snmp.NoSuchObject });
                }
                return Snmp.Encode(a);
            }))
            {
                Snmp.TestPort = agent.Port;
                var r = Snmp.Report(new RealUdp(), "127.0.0.1", "public", 2000);
                Ok(r.Ok && r.Source == "SNMP" && r.Model == "Made Up LaserJet 100", "SNMP over UDP: the fake agent on 127.0.0.1 answers sysDescr");
                Ok(r.Supplies.Count == 2 && r.Supplies[0].Name == "Toner Cartridge" && r.Supplies[0].Percent == 15 && r.Supplies[0].Kind == "toner" && r.Supplies[0].Colors.SequenceEqual(new[] { "#000000" }), "SNMP over UDP: the toner at 300 / 2000 = 15%, black from the colorant table");
                Ok(r.Supplies[1].Percent == 64 && r.Supplies[1].Colors.SequenceEqual(new[] { "#00FFFF" }), "SNMP over UDP: the ink at 64%, cyan from its colorant (not its name); the waste box isn't a supply");
                Ok(r.PaperOut, "SNMP over UDP: the error bits say out of paper");
                Ok(types.Count > 3 && types.All(t => t == Snmp.GetRequest || t == Snmp.GetNextRequest) && communities.All(c => c == "public"), "SNMP over UDP: only GET / GET-NEXT were sent, with the community \"public\" (" + types.Count + " requests)");
            }
            Snmp.TestPort = 9;
            var none = Snmp.Report(new RealUdp(), "127.0.0.1", "public", 300);
            Ok(!none.Ok, "SNMP over UDP: no agent = a clean \"didn't answer\"");
            Snmp.TestPort = 0;
        }
        static int CompareOid(string a, string b)
        {
            var x = a.Split('.').Select(long.Parse).ToArray(); var y = b.Split('.').Select(long.Parse).ToArray();
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
            return x.Length.CompareTo(y.Length);
        }

        // ================================================================ mDNS
        static void MdnsWire()
        {
            var q = DnsWire.Query(0, new[] { "_ipp._tcp.local", "_uscan._tcp.local" }, DnsWire.PTR, true);
            Ok(q[4] == 0 && q[5] == 2 && q[6] == 0 && q[7] == 0 && Encoding.ASCII.GetString(q, 13, 4) == "_ipp" && q[12] == 4, "mDNS: a query with two questions, labels length-prefixed");
            int qtypeAt = 12 + "_ipp._tcp.local".Length + 2;
            Ok(q[qtypeAt] == 0 && q[qtypeAt + 1] == 12 && q[qtypeAt + 2] == 0x80 && q[qtypeAt + 3] == 1, "mDNS: PTR questions with the unicast-response (QU) bit");
            var resp = DnsWire.Response(0, Demo.Network(), null);
            var recs = DnsWire.Parse(resp);
            var found = Discovery.Assemble(recs);
            var hp = found.FirstOrDefault(f => f.Ip == Demo.HpIp);
            Ok(found.Count == 3 && hp != null && hp.Host == "HP4A2B9C.local" && hp.Model == "HP DeskJet 4100 series" && hp.Ports["_ipp._tcp"] == 631 && hp.Ports["_uscan._tcp"] == 8080 && hp.Prints && hp.Scans, "mDNS: PTR -> SRV -> A assembled into one device per printer, with its ports");
            Ok(hp.IppUri == "ipp://192.168.1.23:631/ipp/print" && hp.EsclBase == "http://192.168.1.23:8080/eSCL" && hp.Uuid.StartsWith("1c852a4d") && hp.AdminUrl.Contains("HP4A2B9C"), "mDNS: TXT rp / rs / UUID / adminurl -> the IPP and eSCL addresses");
            var br = found.First(f => f.Ip == Demo.BrotherIp);
            Ok(!br.Scans && br.Ports["_pdl-datastream._tcp"] == 9100, "mDNS: a printer without a scanner isn't a scanner");
            // compression pointers: a name that points back at an earlier one
            var ms = new MemoryStream(); Action<int> w16 = v => { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); };
            w16(0); w16(0x8400); w16(0); w16(2); w16(0); w16(0);
            int ptrAt = (int)ms.Length; DnsWire.WriteName(ms, "_ipp._tcp.local"); w16(DnsWire.PTR); w16(1); w16(0); w16(120);
            var rd = new MemoryStream(); var lbl = Encoding.ASCII.GetBytes("Printer X"); rd.WriteByte((byte)lbl.Length); rd.Write(lbl, 0, lbl.Length); rd.WriteByte((byte)(0xC0 | (ptrAt >> 8))); rd.WriteByte((byte)ptrAt);
            w16((int)rd.Length); rd.WriteTo(ms);
            ms.WriteByte((byte)(0xC0 | (ptrAt >> 8))); ms.WriteByte((byte)ptrAt); w16(DnsWire.A); w16(1); w16(0); w16(120); w16(4); ms.Write(new byte[] { 192, 168, 1, 99 }, 0, 4);
            var cr = DnsWire.Parse(ms.ToArray());
            Ok(cr.Count == 2 && cr[0].Target == "Printer X._ipp._tcp.local" && cr[1].Name == "_ipp._tcp.local" && cr[1].Target == "192.168.1.99", "mDNS: compressed names (pointers) are followed");
            var loop = ms.ToArray(); int rdStart = ptrAt + 17 + 10; loop[rdStart + 11] = (byte)(rdStart + 10);   // the PTR's pointer now points at itself
            Func<byte[], bool> throws = x => { try { DnsWire.Parse(x); return false; } catch (FormatException) { return true; } };
            Ok(throws(loop) && throws(resp.Take(resp.Length - 5).ToArray()) && throws(new byte[5]), "mDNS: pointer loops and cut-short packets are refused cleanly");
            Ok(Discovery.ServiceOf("HP X [1]._ipps._tcp.local.") == "_ipps._tcp" && Discovery.ServiceOf("_uscan._tcp.local") == "_uscan._tcp" && Discovery.ServiceOf("_http._tcp.local") == null, "mDNS: service names recognised");
        }
        static void MdnsOverUdp()
        {
            int asked = 0;
            using (var responder = new UdpStandIn(raw =>
            {
                var b = raw; if (b.Length < 12 || (b[2] & 0x80) != 0) return null;   // only questions are answered
                Interlocked.Increment(ref asked);
                return DnsWire.Response(0, Demo.Network(), null);
            }))
            {
                Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS", "127.0.0.1:" + responder.Port);
                var found = Discovery.Browse(new RealMdns(), 700);
                Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_MDNS", null);
                Ok(asked >= 1 && found.Count == 3 && found.Any(f => f.Ip == Demo.BrotherIp), "mDNS over UDP: the fake responder on 127.0.0.1 is asked and its printers are found");
            }
        }

        // ================================================================ duplicates
        static PrinterInfo Pr(string name, string driver, string port, bool offline) { var p = new PrinterInfo { Name = name, Driver = driver, PortName = port }; if (offline) { p.Status = 7; p.ExtStatus = 7; } return p; }
        static void DuplicateRules()
        {
            Ok(Duplicates.BaseName("HP X (Copy 1)") == "HP X" && Duplicates.BaseName("HP X (Copy 1) (Copy 2)") == "HP X" && Duplicates.BaseName("HP X (Kopie 3)") == "HP X" && Duplicates.BaseName("HP X (redirected 2)") == "HP X" && Duplicates.BaseName("HP X") == "HP X", "duplicates: \"(Copy n)\" (also German etc. and repeated) and \"(redirected n)\" come off the name");
            Ok(Duplicates.IsCopyName(Demo.HpCopy) && !Duplicates.IsCopyName(Demo.Hp) && !Duplicates.IsCopyName("Copy Center"), "duplicates: only a trailing \"(Copy n)\" counts");
            var sys = Demo.Printers(true); var list = sys.Printers();
            var g = Duplicates.Find(list);
            Ok(g.Count == 1 && g[0].Keep.Name == Demo.HpCopy && g[0].Extra.Count == 1 && g[0].Extra[0].Name == Demo.Hp, "duplicates: the \"(Copy 1)\" that works is kept, the offline original is the extra one");
            Ok(g[0].Why.Contains("offline") && g[0].Why.Contains("works"), "duplicates: the reason says which one works");
            Ok(!g[0].All.Any(p => p.Virtual) && !g.Any(x => x.All.Any(p => p.Name == Demo.Brother)), "duplicates: different printers and PDF / OneNote are never grouped");
            // when the original works and the copy is offline, the original is kept
            var l2 = new List<PrinterInfo> { Pr("Office", "D1", "WSD-1", false), Pr("Office (Copy 1)", "D1", "WSD-2", true) }; foreach (var p in l2) Printers.Classify(p, null);
            var g2 = Duplicates.Find(l2); Ok(g2.Count == 1 && g2[0].Keep.Name == "Office", "duplicates: the working original wins over an offline copy");
            // both working: the default one is kept; with neither default, the TCP/IP one over WSD
            var l3 = new List<PrinterInfo> { Pr("Office", "D1", "WSD-1", false), Pr("Office (Copy 1)", "D1", "IP_192.168.1.30", false) }; foreach (var p in l3) Printers.Classify(p, null);
            Ok(Duplicates.Find(l3)[0].Keep.Name == "Office (Copy 1)", "duplicates: both work -> the fixed-address (TCP/IP) queue over WSD");
            l3[0].IsDefault = true; Ok(Duplicates.Find(l3)[0].Keep.Name == "Office", "duplicates: ... unless the other one is the default");
            // twins on the same address with another name, and three at once
            var l4 = new List<PrinterInfo> { Pr("Laser", "D2", "IP_192.168.1.30", false), Pr("Laser upstairs", "D2", "192.168.1.30", true), Pr("Laser (Copy 2)", "D2", "WSD-9", true) }; foreach (var p in l4) Printers.Classify(p, null);
            var g4 = Duplicates.Find(l4); Ok(g4.Count == 1 && g4[0].Keep.Name == "Laser" && g4[0].Extra.Count == 2, "duplicates: same driver + same address = the same printer; three queues -> keep one, two extra");
            // same name base but different drivers (two models) -> not duplicates; a copy alone -> a lone copy
            var l5 = new List<PrinterInfo> { Pr("Printer", "Model A", "WSD-1", false), Pr("Printer (Copy 1)", "Model B", "WSD-2", false) };
            Ok(Duplicates.Find(l5).Count == 1, "duplicates: \"X (Copy 1)\" next to \"X\" is one even with another driver version");
            var l6 = new List<PrinterInfo> { Pr("Printer A", "Model A", "WSD-1", false), Pr("Printer B", "Model A", "WSD-2", false) };
            Ok(Duplicates.Find(l6).Count == 0, "duplicates: two printers of the same model with their own names aren't duplicates");
            var alone = new List<PrinterInfo> { Pr(Demo.HpCopy, Demo.HpDriver, "WSD-2", false) };
            Ok(Duplicates.Find(alone).Count == 0 && Duplicates.LoneCopies(alone, new List<DupGroup>()).Count == 1, "duplicates: a \"(Copy 1)\" whose original is gone is a lone copy (only the name can be tidied)");
            Ok(Duplicates.Find(new List<PrinterInfo> { Pr("Office", "D1", "WSD-1", false), Pr("Office (redirected 2)", "D1", "TS001", false) }).Count == 0, "duplicates: Remote Desktop's redirected printers are left alone");
        }
        static void PortClassify()
        {
            var ports = new List<PortInfo> { new PortInfo { Name = "MyPort", Host = "192.168.1.30", Number = 9100 } };
            Func<string, PrinterInfo> c = n => { var p = new PrinterInfo { Name = "x", PortName = n }; Printers.Classify(p, ports); return p; };
            Ok(c("WSD-8c41a7f0-0000.003c").Port == PortKind.Wsd && c("MyPort").Port == PortKind.Tcp && c("MyPort").PortHost == "192.168.1.30", "ports: WSD, and a Standard TCP/IP port by its name (with its address)");
            Ok(c("IP_192.168.1.41").PortHost == "192.168.1.41" && c("192.168.1.41_1").Port == PortKind.Tcp && c("http://192.168.1.9:631/ipp/print").Port == PortKind.Ipp && c("http://192.168.1.9:631/ipp/print").PortHost == "192.168.1.9", "ports: IP_x / x_1 / IPP URLs give their address");
            Ok(c("USB001").Port == PortKind.Usb && c("PORTPROMPT:").Port == PortKind.Virtual && c("nul:").Port == PortKind.Virtual && c("Something").Port == PortKind.Other, "ports: USB, file and other ports");
            Ok(new PrinterInfo { Name = "Microsoft Print to PDF", Driver = "Microsoft Print To PDF" }.Virtual && new PrinterInfo { Name = "x", WorkOffline = true }.Plain.Contains("Use printer offline") && new PrinterInfo { Name = "x", ErrorState = 4 }.Plain == "Out of paper" && new PrinterInfo { Name = "x", Status = 7 }.Offline, "printers: plain words for offline / \"Use printer offline\" / out of paper");
        }
        static void RepointRules()
        {
            var net = Discovery.Assemble(DnsWire.Parse(DnsWire.Response(0, Demo.Network(), null)));
            var sys = Demo.Printers(true); var list = sys.Printers();
            var brother = list.First(p => p.Name == Demo.Brother); var hp = list.First(p => p.Name == Demo.Hp);
            Ok(OfflineFix.Match(brother, net).Ip == Demo.BrotherIp, "fix: the Brother is matched by its model (its old address answers nothing)");
            Ok(OfflineFix.Match(hp, net).Ip == Demo.HpIp, "fix: \"hp4a2b9c (...)\" is matched to HP4A2B9C.local by its network name");
            var tcp = new PrinterInfo { Name = "Whatever", Driver = "Unknown", PortName = "IP_" + Demo.CanonIp }; Printers.Classify(tcp, null);
            Ok(OfflineFix.Match(tcp, net).Ip == Demo.CanonIp, "fix: matched by the port's address first");
            var byHost = new PrinterInfo { Name = "Whatever", Driver = "Unknown", PortName = "P" }; Printers.Classify(byHost, new List<PortInfo> { new PortInfo { Name = "P", Host = "hp4a2b9c.local" } });
            Ok(OfflineFix.Match(byHost, net).Ip == Demo.HpIp, "fix: ... or the port's host name");
            var twoSame = net.ToList(); twoSame.Add(new Found { Host = "other.local", Ip = "192.168.1.200", Model = "Brother HL-L2350DW series" });
            Ok(OfflineFix.Match(brother, twoSame) == null, "fix: two devices of the same model and nothing else to go by = no guess");
            Ok(OfflineFix.ModelKey("HP DeskJet 4100 series [4A2B9C]") == OfflineFix.ModelKey("HP DeskJet 4100 series PCL-3") && OfflineFix.ModelKey("HP DeskJet 4100 series") != OfflineFix.ModelKey("HP DeskJet 2700 series"), "fix: model names compare without \"series\", brackets and driver words");
            var a = OfflineFix.Advise(brother, net);
            Ok(a.AddressChanged && a.CanRepoint && a.Device.Ip == Demo.BrotherIp && a.RawPort == 9100 && a.Protocol == 1 && a.Detail.Contains(Demo.BrotherOld), "fix: TCP/IP port at the old address -> \"address changed\", repoint to the new one (RAW 9100)");
            var same = new PrinterInfo { Name = Demo.Brother, Driver = "Brother HL-L2350DW series", PortName = "IP_" + Demo.BrotherIp, Status = 7 }; Printers.Classify(same, null);
            var a2 = OfflineFix.Advise(same, net); Ok(!a2.AddressChanged && !a2.CanRepoint && a2.Headline.Contains("already"), "fix: the same address -> nothing to repoint");
            var a3 = OfflineFix.Advise(hp, net); Ok(!a3.AddressChanged && a3.CanRepoint && a3.Detail.Contains("WSD"), "fix: a WSD queue -> offer a steady Standard TCP/IP port at its address");
            var a4 = OfflineFix.Advise(brother, new List<Found>()); Ok(a4.Device == null && !a4.CanRepoint && a4.Headline.Contains("didn't answer"), "fix: not on the network -> say so, change nothing");
            var usb = new PrinterInfo { Name = "U", PortName = "USB001" }; Printers.Classify(usb, null);
            Ok(OfflineFix.Advise(usb, net).Headline.Contains("USB") && !OfflineFix.Advise(usb, net).CanRepoint, "fix: USB printers aren't repointed");
            var lpr = new Found { Host = "old.local", Ip = "192.168.1.77", Model = "Old Laser 9" }; lpr.Ports["_printer._tcp"] = 515;
            var oldp = new PrinterInfo { Name = "Old", Driver = "Old Laser 9", PortName = "IP_192.168.1.70" }; Printers.Classify(oldp, null);
            var a5 = OfflineFix.Advise(oldp, new List<Found> { lpr }); Ok(a5.CanRepoint && a5.Protocol == 2 && a5.RawPort == 515, "fix: a printer that only offers LPR gets an LPR port");
        }

        // ================================================================ admin steps
        static void AdminChecks()
        {
            Ok(Admin.Check(new AdminStep { Kind = "port", Printer = "P", Host = "192.168.1.57", Port = 9100, Protocol = 1 }) == null && Admin.Check(new AdminStep { Kind = "spooler" }) == null && Admin.Check(new AdminStep { Kind = "remove", Printer = Demo.Hp }) == null, "admin: good steps pass");
            Ok(Admin.Check(new AdminStep { Kind = "format-c" }) != null && Admin.Check(new AdminStep { Kind = "port", Printer = "P", Host = "8.8.8.8", Port = 9100, Protocol = 1 }) != null && Admin.Check(new AdminStep { Kind = "port", Printer = "P", Host = "192.168.1.5\" & calc", Port = 9100, Protocol = 1 }) != null
                && Admin.Check(new AdminStep { Kind = "port", Printer = "P", Host = "192.168.1.5", Port = 0, Protocol = 1 }) != null && Admin.Check(new AdminStep { Kind = "remove", Printer = "a\nb" }) != null && Admin.Check(new AdminStep { Kind = "rename", Printer = "a", NewName = "b,c" }) != null, "admin: unknown kinds, internet addresses, quotes, bad ports and names are refused");
            var plan = new List<AdminStep> { new AdminStep { Kind = "remove", Printer = Demo.Hp }, new AdminStep { Kind = "spooler", ClearStuck = true } };
            var back = Admin.Decode(Admin.Encode(plan));
            Ok(back.Count == 2 && back[0].Printer == Demo.Hp && back[1].ClearStuck && Admin.Decode("not base64!") == null, "admin: the plan travels as base64 JSON on the command line and back");
            Ok(Admin.ResultPathOk(@"C:\X\HallowPrinter\admin\result-0123456789abcdef0123456789abcdef.json") && !Admin.ResultPathOk(@"C:\Windows\System32\result-0123456789abcdef0123456789abcdef.json") && !Admin.ResultPathOk(@"C:\X\HallowPrinter\admin\evil.dll"), "admin: the elevated copy only writes its answer to Hallow Printer's own admin folder");
            var sys = Demo.Printers(true);
            var res = Admin.Apply(sys, new List<AdminStep> { new AdminStep { Kind = "port", Printer = Demo.Brother, Host = "1.2.3.4", Port = 9100, Protocol = 1 } });
            Ok(!res[0].Ok && !sys.Calls.Any(x => x.StartsWith("port")), "admin: a refused step never reaches Windows");
        }
        static Controller DemoController(bool dup, out FakePrinterSystem sys, out FakeElevator el)
        {
            var c = Demo.Make(dup); c.Apply(c.Read());
            sys = (FakePrinterSystem)c.W.Sys; el = (FakeElevator)c.W.Elevator; sys.Calls.Clear();
            return c;
        }
        static void ChangesAskFirst()
        {
            FakePrinterSystem sys; FakeElevator el; List<AskSpec> asked = new List<AskSpec>();
            // Clean up, declined: nothing happens
            var c = DemoController(true, out sys, out el);
            Ask.Answer = s => { asked.Add(s); return false; };
            c.CleanUp(Demo.HpCopy);
            Ok(asked.Count == 1 && asked[0].Tone == AskTone.Danger && asked[0].Text.Contains(Demo.Hp) && asked[0].Text.Contains("driver") && sys.Calls.Count(x => x != "list") == 0, "clean up: asks first (red), says what goes and that the driver stays; \"Keep both\" changes nothing");
            // accepted: as the user first; Windows wants admin for removing -> one admin prompt for it
            c = DemoController(true, out sys, out el); asked.Clear();
            Ask.Answer = s => { asked.Add(s); return true; };
            sys.Answer = call => call.StartsWith("remove") && el.Prompts == 0 ? Printers.AdminNeeded : null;
            c.CleanUp(Demo.HpCopy);
            var changes = sys.Calls.Where(x => x != "list").ToList();
            Ok(changes.Count(x => x == "remove " + Demo.Hp) == 2 && changes.Contains("rename " + Demo.HpCopy + " -> " + Demo.Hp) && el.Prompts == 1, "clean up: removes the offline duplicate (one admin prompt when Windows asks for it), renames the copy back");
            Ok(!changes.Any(x => x.Contains("remove " + Demo.HpCopy) || x.Contains("Brother")), "clean up: the working printer and the other printers are never removed");
            Ok(c.R.Dups.Count == 0 && c.R.Printers.Count(p => p.Name == Demo.Hp) == 1, "clean up: afterwards Windows has the HP once, under its plain name");
            // admin prompt cancelled -> said, nothing claimed
            c = DemoController(true, out sys, out el); el.Decline = true; sys.Answer = call => call.StartsWith("remove") ? Printers.AdminNeeded : null;
            c.CleanUp(Demo.HpCopy);
            Ok(c.Message != null && c.Message.Contains("cancelled") && c.R.Dups.Count == 1, "clean up: a cancelled admin prompt is said plainly; the duplicate is still there");
            // Fix: repoint the Brother
            c = DemoController(true, out sys, out el); asked.Clear(); c.StartFix(Demo.Brother);
            Ok(c.Fix.Advice != null && c.Fix.Advice.AddressChanged && c.Fix.Report != null && c.Fix.Report.PaperOut, "fix: looks on the network, finds the new address, asks the printer itself");
            c.FixDo("repoint");
            Ok(asked.Count == 1 && asked[0].Title.Contains(Demo.BrotherIp) && asked[0].Text.Contains("stays") && sys.Calls.Contains("port " + Demo.Brother + " " + Demo.BrotherIp + ":9100/1"), "fix: \"Point Windows at\" asks first, then makes a new TCP/IP port at the new address (the old one stays)");
            Ok(c.Fix.Done.Count == 1 && c.Fix.Done[0].State == "done" && c.R.Printer(Demo.Brother).PortHost == Demo.BrotherIp, "fix: the step shows as done and Windows now uses the new address");
            c.FixDo("spooler"); c.FixDo("clear");
            Ok(sys.Calls.Contains("spooler") && sys.Calls.Contains("spooler clear") && el.Prompts == 2 && asked.Last().Tone == AskTone.Danger && asked.Last().Text.Contains("for good"), "fix: restarting the spooler always goes through the admin prompt; clearing jobs says they're deleted for good");
            // queue
            c = DemoController(true, out sys, out el); asked.Clear();
            Ask.Answer = s => { asked.Add(s); return false; };
            var job = c.R.Jobs.First(); c.CancelJob(job); c.CancelAll(Demo.HpCopy);
            Ok(asked.Count == 2 && !sys.Calls.Any(x => x.StartsWith("cancel")), "queue: cancel one / cancel all ask first; \"Keep\" cancels nothing");
            Ask.Answer = s => true;
            c.CancelJob(job); c.JobPause(c.R.Jobs.First(), true); c.PausePrinter(Demo.HpCopy, true); c.CancelAll(Demo.Brother);
            Ok(sys.Calls.Contains("cancel " + job.Printer + " #" + job.Id) && sys.Calls.Any(x => x.StartsWith("pausejob")) && sys.Calls.Contains("pause " + Demo.HpCopy) && sys.Calls.Contains("cancelall " + Demo.Brother) && el.Prompts == 0, "queue: cancel, pause job, pause printer, cancel all - as the user, no admin prompt when Windows allows it");
            c.SetDefault(Demo.Brother); c.TestPage(Demo.Brother);
            Ok(sys.Calls.Contains("default " + Demo.Brother) && sys.Calls.Contains("testpage " + Demo.Brother) && c.R.Printer(Demo.Brother).IsDefault, "printers: make default and the test page");
            Ask.Answer = null;
        }

        // ================================================================ PDF, imaging, scanning
        static void PdfWriter()
        {
            var j1 = Imaging.EncodeJpeg(Demo.PagePix(850, 1100, 0), 100, 80); var j2 = Imaging.EncodeJpeg(new Pix(300, 200), 150, 80);
            int w, h, comps; Ok(Jpeg.Info(j1, out w, out h, out comps) && w == 850 && h == 1100 && comps == 3, "JPEG: size and colour channels from the frame header");
            Ok(!Jpeg.Info(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, out w, out h, out comps) && !Jpeg.Info(Encoding.ASCII.GetBytes("not a jpeg"), out w, out h, out comps), "JPEG: broken ones are refused");
            var pdf = Pdf.FromJpegs(new List<byte[]> { j1, j2 }, new List<int> { 100, 150 }, Demo.Today);
            var text = Encoding.GetEncoding(28591).GetString(pdf);
            Ok(text.StartsWith("%PDF-1.4\n") && text.TrimEnd().EndsWith("%%EOF") && text.Contains("/Count 2") && Regex.Matches(text, "/DCTDecode").Count == 2, "PDF: header, two pages, JPEGs stored as DCTDecode, %%EOF");
            Ok(text.Contains("/MediaBox [0 0 612 792]") && text.Contains("/MediaBox [0 0 144 96]"), "PDF: each page is the scan's size (850 x 1100 px at 100 dpi = US Letter)");
            var sx = text.LastIndexOf("startxref\n"); var xref = int.Parse(text.Substring(sx + 10).Split('\n')[0]);
            var lines = text.Substring(xref).Split('\n'); var count = int.Parse(lines[1].Split(' ')[1]);
            bool offsetsOk = text.Substring(xref).StartsWith("xref") && count == 3 + 3 * 2 + 1;
            for (int i = 1; i < count && offsetsOk; i++) { var off = int.Parse(lines[2 + i].Substring(0, 10)); offsetsOk = text.Substring(off).StartsWith(i + " 0 obj"); }
            Ok(offsetsOk, "PDF: the xref table points at every object exactly");
            Ok(pdf.Length > j1.Length + j2.Length && pdf.Length < j1.Length + j2.Length + 4000, "PDF: the JPEGs go in as they are (no re-compression)");
            bool threw = false; try { Pdf.FromJpegs(new List<byte[]> { new byte[] { 1, 2, 3 } }, null, Demo.Today); } catch (ArgumentException) { threw = true; }
            Ok(threw, "PDF: a page that isn't a JPEG is refused");
        }
        static void ImagingRules()
        {
            var turned = Demo.PagePix(850, 1100, 3);
            var d = Imaging.Skew(turned);
            Ok(Math.Abs(d - 3) <= 0.5, "straighten: a page turned 3° is found to be turned " + d + "°");
            var back = Imaging.Rotate(turned, d);
            Ok(Math.Abs(Imaging.Skew(back)) <= 0.3, "straighten: turned back, it's level");
            Ok(Imaging.Skew(Demo.PagePix(850, 1100, 0)) == 0 && Imaging.Skew(Demo.PagePix(850, 1100, -2)) < -1.5, "straighten: a level page stays; the other direction is found too");
            var blank = new Pix(400, 500); for (int i = 0; i < blank.P.Length; i++) blank.P[i] = 0xFFFFFF;
            Ok(Imaging.Skew(blank) == 0 && Imaging.ContentBox(blank) == null, "a blank page is never turned or cropped");
            var page = Demo.PagePix(850, 1100, 0); var box = Imaging.ContentBox(page);
            Ok(box.HasValue && box.Value.X > 30 && box.Value.Y > 30 && box.Value.Width < 800 && box.Value.Height < 1000 && box.Value.X < 850 / 8, "crop: the box goes around the content with a margin");
            var cropped = Imaging.Crop(page, box.Value);
            Ok(cropped.W == box.Value.Width && cropped.H == box.Value.Height && cropped.P[0] == page.P[box.Value.Y * page.W + box.Value.X], "crop: the right pixels are kept");
            var j = Demo.PageJpeg(2); var tp = new ScanPage { Jpeg = j, Dpi = 100 }; ScanEdit.Auto(tp, false, false);   // 1.6: kept with the page, applied when it's saved
            Ok(ReferenceEquals(ScanEdit.Final(tp), j) && ScanEdit.Words(tp) == null, "tidy: both off = the page exactly as scanned");
            ScanEdit.Auto(tp, true, true); var note = ScanEdit.Words(tp); var t = ScanEdit.Final(tp); int w, h, comps; Jpeg.Info(t, out w, out h, out comps);
            Ok(note != null && note.Contains("straightened") && note.Contains("cropped") && w < 850 && h < 1100, "tidy: straightened and cropped (" + note + ")");
        }
        static void EsclRules()
        {
            var caps = Escl.ParseCaps(Demo.CapsXml);
            Ok(caps.Error == null && caps.MakeAndModel == "HP DeskJet 4100 series" && caps.Resolutions.SequenceEqual(new[] { 75, 100, 200, 300, 600 }) && caps.Color && caps.ColorModes.Contains("Grayscale8") && caps.MaxWidth == 2550 && caps.MaxHeight == 3508 && !caps.Feeder, "eSCL: capabilities (model, resolutions, colour modes, glass size)");
            var evil = Escl.ParseCaps("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><x>&e;</x>");
            Ok(evil.Error != null, "eSCL: XML with a DOCTYPE / entity is refused (no file is read)");
            var xml = Escl.ScanSettingsXml(new ScanRequest { Dpi = 300, Color = false, Width = 2550, Height = 3300 });
            Ok(xml.Contains("<scan:XResolution>300</scan:XResolution>") && xml.Contains("<scan:ColorMode>Grayscale8</scan:ColorMode>") && xml.Contains("<pwg:InputSource>Platen</pwg:InputSource>") && xml.Contains("<pwg:Width>2550</pwg:Width>") && xml.Contains("escl:ThreeHundredthsOfInches"), "eSCL: ScanSettings XML (resolution, greyscale, glass, region)");
            Ok(Escl.JobUrl("http://127.0.0.1:8080/eSCL", "/eSCL/ScanJobs/7") == "http://127.0.0.1:8080/eSCL/ScanJobs/7" && Escl.JobUrl("http://127.0.0.1:8080/eSCL", "http://127.0.0.1:8080/eSCL/ScanJobs/8/") == "http://127.0.0.1:8080/eSCL/ScanJobs/8" && Escl.JobUrl("http://127.0.0.1:8080/eSCL", "http://evil.example/x") == null, "eSCL: the job's address from Location (relative or absolute; never another host)");
            var page = Demo.PageJpeg(0); int nextCalls = 0; string posted = null;
            using (var sc = new StandIn(q =>
            {
                if (q.Path == "/eSCL/ScannerCapabilities") return new Resp { Body = Encoding.UTF8.GetBytes(Demo.CapsXml), ContentType = "text/xml" };
                if (q.Path == "/eSCL/ScanJobs" && q.Method == "POST") { posted = Encoding.UTF8.GetString(q.Body); return new Resp { Status = 201, Location = "/eSCL/ScanJobs/1" }; }
                if (q.Path == "/eSCL/ScanJobs/1/NextDocument") { nextCalls++; return nextCalls == 1 ? new Resp { Status = 503 } : nextCalls == 2 ? new Resp { Body = page, ContentType = "image/jpeg" } : new Resp { Status = 404 }; }
                return new Resp { Status = 404 };
            }))
            {
                var net = new RealNet(); var b = sc.Url + "/eSCL";
                var cp = Escl.Caps(net, b);
                Ok(cp.Error == null && cp.Resolutions.Contains(600), "eSCL over HTTP: capabilities from the fake scanner");
                string err; var pages = Escl.Scan(net, b, new ScanRequest { Dpi = 200, Color = true }, null, out err);
                Ok(err == null && pages.Count == 1 && pages[0].SequenceEqual(page) && posted != null && posted.Contains("<scan:XResolution>200</scan:XResolution>") && nextCalls == 2, "eSCL over HTTP: POST ScanJobs -> 201 Location -> NextDocument (503 = wait, then the JPEG); one page from the glass");
            }
            using (var busy = new StandIn(q => new Resp { Status = 503 }))
            {
                string err; var pages = Escl.Scan(new RealNet(), busy.Url + "/eSCL", new ScanRequest(), null, out err);
                Ok(pages.Count == 0 && err != null && err.Contains("busy"), "eSCL over HTTP: a busy scanner is said plainly");
            }
            // the controller end to end with the made-up world: two scans, then one PDF
            var c = Demo.Make(true); c.Apply(c.Read()); c.LoadScanners();
            Ok(c.Scan.Scanners.Count == 2 && c.Scan.Current.EsclBase == "http://" + Demo.HpIp + ":8080/eSCL" && c.Scan.Current.Caps != null, "scan: the network scanners (eSCL) are listed with their capabilities");
            c.StartScan(); c.StartScan();
            Ok(c.Scan.Pages.Count == 2 && !c.Busy && c.Scan.Pages.All(p => p.Thumb != null && Jpeg.IsJpeg(p.Jpeg)), "scan: two scans = two pages in the preview");
        }
        static void ScanSaving()
        {
            var folder = Path.Combine(Dir, "Scans");
            var pages = new List<ScanPage> { new ScanPage { Jpeg = Demo.PageJpeg(0), Dpi = 100 }, new ScanPage { Jpeg = Demo.PageJpeg(1), Dpi = 100 } };
            string err; var f1 = Scanning.Save(pages, folder, "pdf", Demo.Today, out err);
            var f2 = Scanning.Save(pages, folder, "pdf", Demo.Today, out err);
            Ok(err == null && f1.Count == 1 && Path.GetFileName(f1[0]) == "Scan 2026-12-02 14.05.pdf" && Path.GetFileName(f2[0]) == "Scan 2026-12-02 14.05 (2).pdf" && File.ReadAllBytes(f1[0]).Take(5).SequenceEqual(Encoding.ASCII.GetBytes("%PDF-")), "save: one PDF with both pages; a second save never overwrites (\" (2)\")");
            var jp = Scanning.Save(pages, folder, "jpg", Demo.Today, out err);
            var pn = Scanning.Save(pages.Take(1).ToList(), folder, "png", Demo.Today, out err);
            Ok(jp.Count == 2 && jp[0].EndsWith("page 1.jpg") && pn.Count == 1 && File.ReadAllBytes(pn[0]).Take(4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }), "save: JPG one file per page; PNG");
            Ok(!Directory.GetFiles(folder).Any(x => x.EndsWith(".partial")), "save: no half-written files left");
            var none = Scanning.Save(new List<ScanPage>(), folder, "pdf", Demo.Today, out err);
            Ok(none.Count == 0 && err != null, "save: nothing scanned = nothing written");
        }

        // ================================================================ alerts, settings, status
        static void AlertRules()
        {
            var s = PrinterSettings.Fix(new PrinterSettings());
            var c = Demo.Make(true); c.Apply(c.Read());
            var a = Alerts.From(s, c.R.Printers, c.R.Reports, c.R.Dups);
            Ok(a.Any(x => x.Kind == "ink" && x.Text.Contains("Tri-color") && x.Text.Contains("12%") && !x.Red) && !a.Any(x => x.Text.Contains("Black Cartridge")), "alerts: the tri-colour at 12% is low; black at 62% isn't");
            Ok(a.Count(x => x.Kind == "ink") == 1, "alerts: a printer in Windows twice is announced once");
            Ok(a.Any(x => x.Kind == "paper" && x.Red && x.Text.Contains("Brother") && x.Text.Contains("out of paper")), "alerts: out of paper");
            Ok(a.Any(x => x.Kind == "dup" && !x.Notify) && !a.Any(x => x.Kind == "offline" && x.Printer == Demo.Hp), "alerts: the duplicate is listed (never a tray notice); its offline twin isn't an alert of its own");
            s.LastAlertKeys = null;
            Ok(Alerts.Notice(s, a, true) == null && s.LastAlertKeys == null, "alerts: nothing is said during a game (and nothing marked as said)");
            var n1 = Alerts.Notice(s, a, false); var n2 = Alerts.Notice(s, a, false);
            Ok(n1 != null && n1.StartsWith("2 things") && n2 == null, "alerts: after the game, one notice for what's new - then quiet");
            s.AlertOffline = false;
            Ok(!a.Where(x => x.Kind == "offline").Any(x => Alerts.KindOn(s, x.Kind)), "alerts: offline is quiet by default (a switched-off printer is offline too)");
            s.AlertInk = false; s.LastAlertKeys = null;
            Ok(Alerts.Notice(s, a.Where(x => x.Kind == "ink").ToList(), false) == null, "alerts: switched off in Settings = no notice");
            Ok(Alerts.Short(Demo.HpCopy) == "HP DeskJet 4100 series" && Alerts.Short("Brother X") == "Brother X", "alerts: printers by their friendly name");
        }
        static void SettingsDefaults()
        {
            var s = PrinterSettings.Fix(new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<PrinterSettings>("{\"Look\":\"purple\",\"CheckMinutes\":1,\"LowInkPercent\":0,\"ScanFormat\":\"tiff\",\"ScanDpi\":1234,\"SnmpCommunity\":\"\"}"));
            Ok(s.Look == "follow" && s.CheckMinutes == 30 && s.LowInkPercent == 15 && s.ScanFormat == "pdf" && s.ScanDpi == 300 && s.SnmpCommunity == "public" && s.CloseToTray && s.AlertInk && !s.AlertOffline, "settings: odd or missing values get safe defaults");
            Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "settings.json"), "{\"ScanFolder\":\"C:\\\\Scans here\"}");
            var l = PrinterSettings.Load();
            Ok(l.ScanFolder == @"C:\Scans here" && l.ScansDir == @"C:\Scans here" && l.UseSnmp && l.ExtraAddresses == "", "settings: an older file loads (new settings take their defaults)");
            File.WriteAllText(Path.Combine(Dir, "settings.json"), "{ not json");
            Ok(PrinterSettings.Load().ScanFormat == "pdf", "settings: a broken file = the defaults");
            File.Delete(Path.Combine(Dir, "settings.json"));
            var x = new PrinterSettings { ExtraAddresses = "192.168.1.30, printer.local;8.8.8.8 example.com 192.168.1.30" };
            Ok(x.Extra().SequenceEqual(new[] { "192.168.1.30", "printer.local" }), "settings: extra addresses - home network only, no repeats");
        }
        static void StatusPrivacy()
        {
            var c = Demo.Make(true); c.Apply(c.Read());
            var j = c.StatusJson();
            var leaks = new[] { "hp4a2b9c", "DeskJet", "Brother", "Canon", "192.168", "Boarding", "Invoice", "demo\"", "HP4A2B9C", "Microsoft Print", Environment.UserName, Dir.Replace("\\", "\\\\") }.Where(x => j.Contains(x)).ToList();
            Ok(leaks.Count == 0 && !Regex.IsMatch(j, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b"), "status.json: no printer name, model, address, document or account" + (leaks.Count > 0 ? " - found: " + string.Join(", ", leaks) : ""));
            Ok(j.Contains("\"app\":\"Printer\"") && j.Contains("\"printers\":3") && j.Contains("\"offline\":2") && j.Contains("\"duplicates\":1") && j.Contains("\"suppliesLow\":1") && j.Contains("\"paperOut\":1") && j.Contains("\"jobs\":3") && j.Contains("\"stuckJobs\":1") && j.Contains("\"networkDevices\":4"), "status.json: counts and states (1.1: the Epson found by WS-Discovery makes 4)");
            var ping = c.Command("ping"); var st = c.Command("status"); var menu = c.Command("menu");
            Ok(ping.StartsWith("ok ") && ping.Contains("\"app\":\"Printer\"") && st.StartsWith("ok {") && !st.Contains("192.168") && menu.Contains("\"scan\"") && menu.Contains("\"check\""), "pipe: ping / status / menu");
            Ok(c.Command("open nowhere") == "error unknown page" && c.Command("frobnicate") == "error unknown command" && c.Command("") == "error no command" && c.Command("invoke nothing") == "error unknown item", "pipe: unknown things are refused");
        }
        static void PipeRoundTrip()
        {
            var c = Demo.Make(false);
            Family.Serve("Printer", line => line == "ping" ? c.Command("ping") : "error test");
            string reply = null; for (int i = 0; i < 20 && reply == null; i++) { reply = Family.Send("Printer", "ping", 3000); if (reply == null) Thread.Sleep(100); }
            Ok(reply != null && reply.StartsWith("ok ") && Family.PipeName("Printer").Contains(".test"), "the family pipe answers (a test-only pipe name, so Hub never sees it)");
        }
        static void UpdateCheck()
        {
            string tag = "v1.0";
            using (var gh = new StandIn(q => q.Path == "/repos/" + Updater.Repo + "/releases/latest" ? new Resp { Body = Encoding.UTF8.GetBytes("{\"tag_name\":\"" + tag + "\",\"assets\":[{\"name\":\"HallowPrinter-" + tag + ".zip\",\"browser_download_url\":\"https://github.com/x.zip\",\"digest\":\"sha256:00\",\"size\":1}]}"), ContentType = "application/json" } : null))
            {
                Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_GITHUB", gh.Url);
                var r = Updater.Latest(new RealNet());
                Ok(r != null && !Updater.IsNewer(r), "update check: the same version isn't an update");
                tag = "v9.0"; r = Updater.Latest(new RealNet());
                Ok(r != null && Updater.IsNewer(r) && r.Zip != null, "update check: v9.0 with a zip is");
                Environment.SetEnvironmentVariable("HALLOW_PRINTER_TEST_GITHUB", null);
            }
        }
        static void UiSmoke()
        {
            Ask.Answer = a => false;
            bool okAll = true; string where = null;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                foreach (var dup in new[] { true, false })
                    foreach (var page in new[] { "printers", "ink", "queue", "scan", "print", "fix", "settings" })
                    {
                        try
                        {
                            var c = Demo.Make(dup); c.Apply(c.Read());
                            var w = new MainWindow(c); c.Win = w;
                            if (page == "fix") c.StartFix(dup ? Demo.Hp : Demo.Brother);
                            w.Go(page);
                            w.Content.ToString(); w.ClosingForQuit = true; w.Close();
                        }
                        catch (Exception e) { okAll = false; where = page + "/" + dup + ": " + e.Message; }
                    }
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current);
            Ok(okAll, "every page builds in light and dark, with and without the duplicate" + (where != null ? " - " + where : ""));
            var empty = new Controller(new World { Sys = new FakePrinterSystem(), Net = new DemoNet(), Udp = new NoUdp(), Mdns = new FakeMdns(), Wia = new FakeWia(), Elevator = new FakeElevator(new FakePrinterSystem()), Games = new FakeGames() }, new PrinterSettings(), true);
            empty.Apply(empty.Read());
            var ew = new MainWindow(empty); empty.Win = ew; bool emptyOk = true;
            foreach (var page in new[] { "printers", "ink", "queue", "scan", "print", "settings" }) try { ew.Go(page); } catch { emptyOk = false; }
            ew.ClosingForQuit = true; ew.Close();
            Ok(emptyOk && empty.Counts().Printers == 0, "no printers at all: every page still builds");
            var srcDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(Run).Assembly.Location), @"..\src"));
            var code = Directory.Exists(srcDir) ? string.Join("\n", Directory.GetFiles(srcDir, "*.cs").Select(File.ReadAllText)) : "";
            Ok(code.Length > 0 && !code.Contains("MessageBox.Show"), "the app's dialogs are its own - never MessageBox");
            Ask.Answer = null;
        }
    }
}
