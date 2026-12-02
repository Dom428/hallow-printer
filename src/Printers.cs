// Hallow Printer - the printers Windows knows (Win32_Printer, Win32_TCPIPPrinterPort, Win32_PrintJob through WMI), their status in
// plain words, and the few things it can do to them. Everything goes through IPrinterSystem: the real one below, a made-up one for
// --snap (Demo.cs) and one for the tests. The real one does NOTHING in test mode - it lists no printers and refuses every change -
// so a test can never touch the real spooler or a real printer.
// Never: removing a driver, a port, or a printer you didn't confirm; changing anything without a click and a dialog first.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Text.RegularExpressions;

namespace HallowPrinter
{
    public enum PortKind { Tcp, Wsd, Ipp, Usb, Virtual, Other }

    public class PrinterInfo
    {
        public string Name, Driver, PortName, Location, Comment;
        public bool IsDefault, WorkOffline, Shared;
        public int Status = 3;          // Win32_Printer.PrinterStatus: 1 other, 2 unknown, 3 idle, 4 printing, 5 warming up, 6 stopped, 7 offline
        public int ErrorState = 2;      // DetectedErrorState: 2 no error, 3 low paper, 4 no paper, 5 low toner, 6 no toner, 7 door open, 8 jammed, 9 offline, 10 service, 11 bin full
        public int ExtStatus = 3;       // ExtendedPrinterStatus: 7 offline, 8 paused, 9 error, 15 power save ...
        public int Jobs;
        public PortKind Port = PortKind.Other; public string PortHost; public int PortNumber;
        public bool Virtual { get { return Port == PortKind.Virtual || Printers.IsVirtualDriver(Driver) || Printers.IsVirtualName(Name); } }
        public bool NetworkPort { get { return Port == PortKind.Tcp || Port == PortKind.Wsd || Port == PortKind.Ipp; } }
        public bool Paused { get { return ExtStatus == 8; } }
        public bool Offline { get { return WorkOffline || Status == 7 || ErrorState == 9 || ExtStatus == 7; } }
        public bool Problem { get { return Offline || ErrorState >= 3 && ErrorState != 5 || ExtStatus == 9 || Status == 6; } }
        public string PortWords
        {
            get
            {
                switch (Port)
                {
                    case PortKind.Tcp: return "Network (Standard TCP/IP" + (PortHost != null ? ", " + PortHost : "") + ")";
                    case PortKind.Wsd: return "Network (WSD - found automatically)";
                    case PortKind.Ipp: return "Network (IPP" + (PortHost != null ? ", " + PortHost : "") + ")";
                    case PortKind.Usb: return "USB cable";
                    case PortKind.Virtual: return "Not a real printer (saves a file)";
                }
                return PortName ?? "?";
            }
        }
        // the status in plain words
        public string Plain
        {
            get
            {
                if (Virtual) return "Ready (saves to a file)";
                if (WorkOffline) return "Set to \"Use printer offline\" in Windows";
                if (Offline) return "Offline - Windows can't reach it";
                switch (ErrorState)
                {
                    case 3: return "Paper is low"; case 4: return "Out of paper"; case 6: return "Out of ink or toner";
                    case 7: return "A door is open"; case 8: return "Paper jam"; case 10: return "Needs attention (see its screen)"; case 11: return "Output tray full";
                }
                if (Paused) return "Paused";
                if (ExtStatus == 9 || Status == 6) return "Error - see the queue";
                if (Status == 4 || ExtStatus == 4 || ExtStatus == 13) return Jobs > 0 ? "Printing (" + Fmt.Count(Jobs, "job") + ")" : "Printing";
                if (ExtStatus == 15) return "Ready (asleep)";
                if (Status == 5 || ExtStatus == 5) return "Warming up";
                if (Jobs > 0) return "Ready - " + Fmt.Count(Jobs, "job") + " waiting";
                return "Ready";
            }
        }
    }

    public class PortInfo { public string Name, Host; public int Number = 9100, Protocol = 1; public bool Snmp; }   // Protocol 1 = RAW, 2 = LPR

    public class JobInfo
    {
        public string Printer, Document, Owner; public int Id; public int Pages, PagesPrinted; public long Size; public DateTime? Submitted;
        public int StatusMask;   // 1 paused, 2 error, 4 deleting, 8 spooling, 16 printing, 32 offline, 64 paper out, 128 printed, 1024 needs you
        public bool Paused { get { return (StatusMask & 1) != 0; } }
        public bool Stuck { get { return (StatusMask & (2 | 32 | 64 | 1024)) != 0 || (StatusMask & 4) != 0; } }
        public string Plain
        {
            get
            {
                if ((StatusMask & 4) != 0) return "Being cancelled";
                if ((StatusMask & 2) != 0) return "Error";
                if ((StatusMask & 64) != 0) return "Out of paper";
                if ((StatusMask & 32) != 0) return "Printer offline";
                if ((StatusMask & 1024) != 0) return "Needs you at the printer";
                if (Paused) return "Paused";
                if ((StatusMask & 16) != 0) return Pages > 0 ? "Printing page " + Math.Min(Pages, PagesPrinted + 1) + " of " + Pages : "Printing";
                if ((StatusMask & 8) != 0) return "Spooling";
                if ((StatusMask & 128) != 0) return "Printed";
                return "Waiting";
            }
        }
    }

    public interface IPrinterSystem
    {
        List<PrinterInfo> Printers();
        List<PortInfo> Ports();
        List<JobInfo> Jobs();
        // every change returns null when done, Printers.AdminNeeded when Windows wants admin for it, or a sentence why not
        string SetDefault(string printer);
        string CancelJob(string printer, int id);
        string PauseJob(string printer, int id);
        string ResumeJob(string printer, int id);
        string CancelAll(string printer);
        string Pause(string printer);
        string Resume(string printer);
        string TestPage(string printer);
        // the admin ones (run in the elevated helper - Admin.cs)
        string Remove(string printer);
        string SetPort(string printer, string host, int port, int protocol);
        string SetOnline(string printer);
        string Rename(string printer, string newName);
        string RestartSpooler(bool clearStuck);
    }

    public static class Printers
    {
        public const string AdminNeeded = "admin";
        static readonly string[] VirtualDrivers = { "Microsoft Print To PDF", "Microsoft XPS Document Writer", "Send to Microsoft OneNote", "Microsoft Shared Fax Driver", "Microsoft Software Printer Driver", "Adobe PDF Converter" };
        public static bool IsVirtualDriver(string d) { return d != null && VirtualDrivers.Any(v => d.StartsWith(v, StringComparison.OrdinalIgnoreCase)); }
        public static bool IsVirtualName(string n) { var s = (n ?? "").ToLowerInvariant(); return s == "fax" || s.StartsWith("onenote") || s.StartsWith("microsoft print to pdf") || s.StartsWith("microsoft xps document writer"); }

        // the port's kind and, for network ports, the address it points at
        public static void Classify(PrinterInfo p, IList<PortInfo> ports)
        {
            var n = (p.PortName ?? "").Trim(); var low = n.ToLowerInvariant();
            var tcp = ports == null ? null : ports.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            if (tcp != null) { p.Port = PortKind.Tcp; p.PortHost = tcp.Host; p.PortNumber = tcp.Number; return; }
            if (low.StartsWith("wsd-") || low.StartsWith("wsd:")) { p.Port = PortKind.Wsd; return; }
            if (low.StartsWith("http://") || low.StartsWith("https://") || low.StartsWith("ipp://") || low.StartsWith("ipps://"))
            {
                p.Port = PortKind.Ipp; Uri u; if (Uri.TryCreate(n.Replace("ipps://", "https://").Replace("ipp://", "http://"), UriKind.Absolute, out u)) { p.PortHost = u.Host; p.PortNumber = u.Port; }
                return;
            }
            if (low.StartsWith("usb") || low.StartsWith("dot4") || low.StartsWith("lpt") || low.StartsWith("com")) { p.Port = PortKind.Usb; return; }
            if (low == "portprompt:" || low == "file:" || low == "nul:" || low.StartsWith("xpsport") || low.StartsWith("shrfax") || low.StartsWith("microsoft.office.onenote") || low.StartsWith("onenote") || low.EndsWith(".pdf")) { p.Port = PortKind.Virtual; return; }
            // "IP_192.0.2.5", "192.0.2.5", "192.0.2.5_1" without a matching port entry
            var m = Regex.Match(n, @"^(?:IP_)?(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})(?:_\d+)?$", RegexOptions.IgnoreCase);
            if (m.Success) { p.Port = PortKind.Tcp; p.PortHost = m.Groups[1].Value; p.PortNumber = 9100; return; }
            p.Port = PortKind.Other;
        }

        // a Standard TCP/IP port name for an address ("IP_192.0.2.5", like Windows' own Add printer)
        public static string PortNameFor(string host) { return "IP_" + (host ?? "").Trim(); }
        public static bool ValidName(string n) { return !string.IsNullOrWhiteSpace(n) && n.Length <= 220 && !n.Any(c => c < ' '); }
        // a new name may not hold the characters Windows refuses in printer names
        public static bool ValidNewName(string n) { return ValidName(n) && n.IndexOfAny(new[] { ',', '!', '\\' }) < 0 && n.Trim() == n; }
    }

    // ================================================================ the real one (WMI)
    public class RealPrinterSystem : IPrinterSystem
    {
        static string Q(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("'", "\\'"); }
        static ManagementScope Scope() { var s = new ManagementScope(@"\\.\root\cimv2"); s.Options.EnablePrivileges = true; s.Options.Impersonation = ImpersonationLevel.Impersonate; s.Connect(); return s; }
        static string Refuse { get { return "Test mode: Hallow Printer never changes a real printer here."; } }
        static int I(object o) { try { return o == null ? 0 : Convert.ToInt32(o, CultureInfo.InvariantCulture); } catch { return 0; } }
        static string S(object o) { return o == null ? null : Convert.ToString(o, CultureInfo.InvariantCulture); }

        public List<PrinterInfo> Printers()
        {
            var l = new List<PrinterInfo>();
            if (Paths.TestMode) return l;
            var ports = Ports(); var jobs = Jobs();
            using (var q = new ManagementObjectSearcher(Scope(), new ObjectQuery("SELECT Name, DriverName, PortName, Default, WorkOffline, PrinterStatus, DetectedErrorState, ExtendedPrinterStatus, Location, Comment, Shared FROM Win32_Printer")))
                foreach (ManagementObject o in q.Get())
                    using (o)
                    {
                        var p = new PrinterInfo
                        {
                            Name = S(o["Name"]), Driver = S(o["DriverName"]), PortName = S(o["PortName"]), Location = S(o["Location"]), Comment = S(o["Comment"]),
                            IsDefault = o["Default"] is bool && (bool)o["Default"], WorkOffline = o["WorkOffline"] is bool && (bool)o["WorkOffline"], Shared = o["Shared"] is bool && (bool)o["Shared"],
                            Status = I(o["PrinterStatus"]), ErrorState = I(o["DetectedErrorState"]), ExtStatus = I(o["ExtendedPrinterStatus"]),
                        };
                        p.Jobs = jobs.Count(j => j.Printer == p.Name);
                        HallowPrinter.Printers.Classify(p, ports);
                        l.Add(p);
                    }
            return l;
        }
        public List<PortInfo> Ports()
        {
            var l = new List<PortInfo>();
            if (Paths.TestMode) return l;
            try
            {
                using (var q = new ManagementObjectSearcher(Scope(), new ObjectQuery("SELECT Name, HostAddress, PortNumber, Protocol, SNMPEnabled FROM Win32_TCPIPPrinterPort")))
                    foreach (ManagementObject o in q.Get()) using (o) l.Add(new PortInfo { Name = S(o["Name"]), Host = S(o["HostAddress"]), Number = I(o["PortNumber"]), Protocol = I(o["Protocol"]), Snmp = o["SNMPEnabled"] is bool && (bool)o["SNMPEnabled"] });
            }
            catch { }
            return l;
        }
        public List<JobInfo> Jobs()
        {
            var l = new List<JobInfo>();
            if (Paths.TestMode) return l;
            try
            {
                using (var q = new ManagementObjectSearcher(Scope(), new ObjectQuery("SELECT Name, JobId, Document, Owner, StatusMask, TotalPages, PagesPrinted, Size, TimeSubmitted FROM Win32_PrintJob")))
                    foreach (ManagementObject o in q.Get())
                        using (o)
                        {
                            var name = S(o["Name"]) ?? ""; var cut = name.LastIndexOf(',');
                            var j = new JobInfo { Printer = cut > 0 ? name.Substring(0, cut) : name, Id = I(o["JobId"]), Document = S(o["Document"]), Owner = S(o["Owner"]), StatusMask = I(o["StatusMask"]), Pages = I(o["TotalPages"]), PagesPrinted = I(o["PagesPrinted"]) };
                            try { j.Size = Convert.ToInt64(o["Size"]); } catch { }
                            var ts = S(o["TimeSubmitted"]); if (ts != null) try { j.Submitted = ManagementDateTimeConverter.ToDateTime(ts); } catch { }
                            l.Add(j);
                        }
            }
            catch { }
            return l;
        }

        static ManagementObject Printer(ManagementScope s, string name) { var o = new ManagementObject(s, new ManagementPath("Win32_Printer.DeviceID='" + Q(name) + "'"), null); o.Get(); return o; }
        static ManagementObject Job(ManagementScope s, string printer, int id) { var o = new ManagementObject(s, new ManagementPath("Win32_PrintJob.Name='" + Q(printer + ", " + id) + "'"), null); o.Get(); return o; }
        // WMI's answer as a sentence (5 = access denied -> admin)
        static string Result(object r, string what)
        {
            var mo = r as ManagementBaseObject; var code = mo != null ? I(mo["ReturnValue"]) : I(r);
            if (code == 0) return null;
            if (code == 5) return HallowPrinter.Printers.AdminNeeded;
            if (code == 1801) return "Windows doesn't know that printer any more.";
            return "Windows said no to " + what + " (code " + code + ").";
        }
        static string Do(Func<ManagementScope, string> a, string what)
        {
            if (Paths.TestMode) return Refuse;
            try { return a(Scope()); }
            catch (ManagementException e) { return e.ErrorCode == ManagementStatus.AccessDenied ? HallowPrinter.Printers.AdminNeeded : e.ErrorCode == ManagementStatus.NotFound ? "Windows doesn't know that printer or job any more." : "Windows couldn't " + what + ": " + Crash.NoPaths(e.Message); }
            catch (UnauthorizedAccessException) { return HallowPrinter.Printers.AdminNeeded; }
            catch (Exception e) { return "Windows couldn't " + what + ": " + Crash.NoPaths(e.Message); }
        }
        public string SetDefault(string printer) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("SetDefaultPrinter", null, null), "make it the default"); }, "make it the default"); }
        public string CancelJob(string printer, int id) { return Do(s => { using (var o = Job(s, printer, id)) { o.Delete(); return null; } }, "cancel the job"); }
        public string PauseJob(string printer, int id) { return Do(s => { using (var o = Job(s, printer, id)) return Result(o.InvokeMethod("Pause", null, null), "pause the job"); }, "pause the job"); }
        public string ResumeJob(string printer, int id) { return Do(s => { using (var o = Job(s, printer, id)) return Result(o.InvokeMethod("Resume", null, null), "resume the job"); }, "resume the job"); }
        public string CancelAll(string printer) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("CancelAllJobs", null, null), "cancel the jobs"); }, "cancel the jobs"); }
        public string Pause(string printer) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("Pause", null, null), "pause the printer"); }, "pause the printer"); }
        public string Resume(string printer) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("Resume", null, null), "resume the printer"); }, "resume the printer"); }
        public string TestPage(string printer) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("PrintTestPage", null, null), "print a test page"); }, "print a test page"); }
        // the queue only - its driver and port stay installed
        public string Remove(string printer) { return Do(s => { using (var o = Printer(s, printer)) { o.Delete(); return null; } }, "remove the duplicate"); }
        public string SetOnline(string printer) { return Do(s => { using (var o = Printer(s, printer)) { o["WorkOffline"] = false; o.Put(new PutOptions { Type = PutType.UpdateOnly }); return null; } }, "turn off \"Use printer offline\""); }
        public string Rename(string printer, string newName) { return Do(s => { using (var o = Printer(s, printer)) return Result(o.InvokeMethod("RenamePrinter", new object[] { newName }), "rename it"); }, "rename it"); }
        // a new Standard TCP/IP port for the address (the old port stays, so it can be switched back), then the printer uses it
        public string SetPort(string printer, string host, int port, int protocol)
        {
            return Do(s =>
            {
                var name = HallowPrinter.Printers.PortNameFor(host);
                bool exists;
                using (var q = new ManagementObjectSearcher(s, new ObjectQuery("SELECT Name FROM Win32_TCPIPPrinterPort WHERE Name='" + Q(name) + "'"))) exists = q.Get().Count > 0;
                if (!exists)
                    using (var mc = new ManagementClass(s, new ManagementPath("Win32_TCPIPPrinterPort"), null))
                    using (var np = mc.CreateInstance())
                    {
                        np["Name"] = name; np["Protocol"] = protocol == 2 ? 2 : 1; np["HostAddress"] = host; np["PortNumber"] = port > 0 ? port : 9100; np["SNMPEnabled"] = false;
                        if (protocol == 2) np["Queue"] = "lp";
                        np.Put();
                    }
                using (var o = Printer(s, printer)) { o["PortName"] = name; o.Put(new PutOptions { Type = PutType.UpdateOnly }); }
                return null;
            }, "point it at the new address");
        }
        public string RestartSpooler(bool clearStuck)
        {
            if (Paths.TestMode) return Refuse;
            try
            {
                using (var sc = new System.ServiceProcess.ServiceController("Spooler"))
                {
                    if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped) { sc.Stop(); sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); }
                    if (clearStuck)
                    {
                        // the spooled files of the stuck jobs (*.SPL / *.SHD) - only those, only in Windows' own spool folder, never a folder
                        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\PRINTERS");
                        if (Directory.Exists(dir))
                            foreach (var f in Directory.GetFiles(dir))
                            {
                                var ext = Path.GetExtension(f).ToUpperInvariant();
                                if (ext == ".SPL" || ext == ".SHD") try { File.Delete(f); } catch { }
                            }
                    }
                    sc.Start(); sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                }
                return null;
            }
            catch (InvalidOperationException e) { return e.InnerException is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)e.InnerException).NativeErrorCode == 5 ? HallowPrinter.Printers.AdminNeeded : "The Print Spooler didn't restart: " + Crash.NoPaths(e.Message); }
            catch (System.ServiceProcess.TimeoutException) { return "The Print Spooler took too long to stop or start - try again, or restart the PC."; }
            catch (Exception e) { return "The Print Spooler didn't restart: " + Crash.NoPaths(e.Message); }
        }
    }
}
