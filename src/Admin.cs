// Hallow Printer - the changes Windows only allows an administrator (removing a duplicate queue, a new port address, "Use printer
// offline" off, renaming, restarting the Print Spooler). After you confirm, Hallow Printer starts ONE copy of itself with Windows'
// admin prompt for all of them together:
//   HallowPrinter.exe --admin <plan> <result file>
// <plan> is the list of steps (JSON, base64) on the command line itself, so nothing can change it on the way. The elevated copy
// checks every step against this short list (known kinds only, sane names, home-network addresses only), does them through the same
// RealPrinterSystem, writes what happened to <result file> (in Hallow Printer's own folder) and exits - it shows no window.
// Test mode and --snap never elevate: the tests use a stand-in elevator.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace HallowPrinter
{
    public class AdminStep
    {
        public string Kind;                 // "remove" | "port" | "online" | "rename" | "spooler" | "cancelall" | "pause" | "resume"
        public string Printer, Host, NewName;
        public int Port, Protocol;
        public bool ClearStuck;
        public string Words
        {
            get
            {
                switch (Kind)
                {
                    case "remove": return "Remove the duplicate \"" + Printer + "\" (its driver stays installed)";
                    case "port": return "Point \"" + Printer + "\" at " + Host + " (a new Standard TCP/IP port, " + (Protocol == 2 ? "LPR" : "RAW " + Port) + "; the old port stays)";
                    case "online": return "Turn off \"Use printer offline\" for \"" + Printer + "\"";
                    case "rename": return "Rename \"" + Printer + "\" to \"" + NewName + "\"";
                    case "spooler": return ClearStuck ? "Restart the Print Spooler and clear the stuck print jobs" : "Restart the Print Spooler";
                    case "cancelall": return "Cancel every print job on \"" + Printer + "\"";
                    case "pause": return "Pause \"" + Printer + "\"";
                    case "resume": return "Resume \"" + Printer + "\"";
                }
                return Kind;
            }
        }
    }
    public class AdminOutcome { public AdminStep Step; public string Error; public bool Ok { get { return Error == null; } } }

    public interface IElevator { List<AdminOutcome> Run(List<AdminStep> steps, out string error); }

    public static class Admin
    {
        public static readonly string[] Kinds = { "remove", "port", "online", "rename", "spooler", "cancelall", "pause", "resume" };

        // null = the step may run; else why not
        public static string Check(AdminStep s)
        {
            if (s == null || !Kinds.Contains(s.Kind)) return "an unknown kind of change";
            if (s.Kind == "spooler") return null;
            if (!Printers.ValidName(s.Printer)) return "a printer name that isn't valid";
            if (s.Kind == "port")
            {
                if (!Net.HomeHost(s.Host) || s.Host.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '\'')) return "an address that isn't on the home network";
                if (s.Port < 1 || s.Port > 65535 || s.Protocol != 1 && s.Protocol != 2) return "a port that isn't valid";
            }
            if (s.Kind == "rename" && !Printers.ValidNewName(s.NewName)) return "a new name Windows wouldn't take";
            return null;
        }
        public static string Encode(List<AdminStep> steps) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(steps))); }
        public static List<AdminStep> Decode(string b64)
        {
            try { return new JavaScriptSerializer().Deserialize<List<AdminStep>>(Encoding.UTF8.GetString(Convert.FromBase64String(b64 ?? ""))) ?? new List<AdminStep>(); }
            catch { return null; }
        }
        // does the steps in order (a step that fails doesn't stop the others - each says how it went)
        public static List<AdminOutcome> Apply(IPrinterSystem sys, List<AdminStep> steps)
        {
            var l = new List<AdminOutcome>();
            foreach (var s in steps)
            {
                var why = Check(s); string err;
                if (why != null) err = "Not done: " + why + ".";
                else
                {
                    switch (s.Kind)
                    {
                        case "remove": err = sys.Remove(s.Printer); break;
                        case "port": err = sys.SetPort(s.Printer, s.Host, s.Port, s.Protocol); break;
                        case "online": err = sys.SetOnline(s.Printer); break;
                        case "rename": err = sys.Rename(s.Printer, s.NewName); break;
                        case "cancelall": err = sys.CancelAll(s.Printer); break;
                        case "pause": err = sys.Pause(s.Printer); break;
                        case "resume": err = sys.Resume(s.Printer); break;
                        default: err = sys.RestartSpooler(s.ClearStuck); break;
                    }
                    if (err == Printers.AdminNeeded) err = "Windows still said it needs an administrator.";
                }
                l.Add(new AdminOutcome { Step = s, Error = err });
            }
            return l;
        }
        // the result file may only be Hallow Printer's own: ...\HallowPrinter\admin\result-<32 hex>.json
        public static bool ResultPathOk(string path)
        {
            try
            {
                var full = Path.GetFullPath(path ?? ""); var dir = Path.GetDirectoryName(full);
                return System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(full), "^result-[0-9a-f]{32}\\.json$")
                    && string.Equals(Path.GetFileName(dir), "admin", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetFileName(Path.GetDirectoryName(dir)), "HallowPrinter", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        // "HallowPrinter.exe --admin <plan> <result>" - runs elevated, no window
        public static int Main(string plan, string resultFile)
        {
            if (Paths.TestMode) return 3;                       // test mode never does this
            if (!ResultPathOk(resultFile)) return 2;
            var steps = Decode(plan); if (steps == null || steps.Count == 0 || steps.Count > 20) return 2;
            var outcomes = Apply(new RealPrinterSystem(), steps);
            try { File.WriteAllText(resultFile, new JavaScriptSerializer().Serialize(outcomes.Select(o => o.Error ?? "").ToList()), new UTF8Encoding(false)); } catch { return 4; }
            return 0;
        }
        public static bool IsAdmin() { try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
    }

    // the real one: Windows' admin prompt (once for all the steps), or straight away when Hallow Printer already runs as admin
    public class RealElevator : IElevator
    {
        public List<AdminOutcome> Run(List<AdminStep> steps, out string error)
        {
            error = null;
            if (Paths.TestMode || Snap.On) { error = "Test mode never asks for admin."; return null; }
            if (Admin.IsAdmin()) return Admin.Apply(new RealPrinterSystem(), steps);
            var dir = Path.Combine(Paths.Dir, "admin"); Directory.CreateDirectory(dir);
            var result = Path.Combine(dir, "result-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                var psi = new ProcessStartInfo(exe, "--admin " + Admin.Encode(steps) + " \"" + result + "\"") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(180000)) { error = "Windows took too long - nothing more was done."; return null; }
                    if (!File.Exists(result)) { error = "The admin copy didn't report back (exit " + p.ExitCode + ")."; return null; }
                }
                var said = new JavaScriptSerializer().Deserialize<List<string>>(File.ReadAllText(result)) ?? new List<string>();
                var l = new List<AdminOutcome>();
                for (int i = 0; i < steps.Count; i++) l.Add(new AdminOutcome { Step = steps[i], Error = i < said.Count ? (said[i].Length == 0 ? null : said[i]) : "No answer for this step." });
                return l;
            }
            catch (Win32Exception e) { error = e.NativeErrorCode == 1223 ? "Not changed - the admin prompt was cancelled." : "Couldn't ask for admin: " + Crash.NoPaths(e.Message); return null; }
            catch (Exception e) { error = "Couldn't ask for admin: " + Crash.NoPaths(e.Message); return null; }
            finally { try { if (File.Exists(result)) File.Delete(result); } catch { } }
        }
    }
}
