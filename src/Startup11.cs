// Hallow Printer 1.1 - "Start Hallow Printer in the tray with Windows" (Settings > Window and look, off by default), like Hallow
// Updates 1.3. It is one value in the user's own Run key - the same one Hallow Setup's switch writes and the uninstaller removes:
//   HKCU\Software\Microsoft\Windows\CurrentVersion\Run   HallowPrinter = "<exe>" --tray
// At sign-in it starts with no window: the tray icon, a look at the printers every 30 minutes and one quiet notice for low ink,
// no paper or (when switched on) a printer going offline - never during a game. Nothing else is stored: the switch shows whether
// that value is there. Everything goes through IRunKey - the real key refuses in test mode, and tests, test mode and --snap use a
// stand-in (a small file in the test folder, or memory only).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HallowPrinter
{
    public interface IRunKey { string Get(string name); void Set(string name, string value); void Delete(string name); }

    public static class StartWithWindows
    {
        public const string ValueName = "HallowPrinter";
        public const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static string Command(string exe) { return "\"" + exe + "\" --tray"; }
        // the exe a Run value starts ("\"C:\x\HallowPrinter.exe\" --tray" or an unquoted path), or null
        public static string ExeOf(string value)
        {
            var v = (value ?? "").Trim(); if (v.Length == 0) return null;
            if (v.StartsWith("\"")) { int end = v.IndexOf('"', 1); return end > 1 ? v.Substring(1, end - 1) : null; }
            int i = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return i > 0 ? v.Substring(0, i + 4) : v;
        }
        public static bool IsOn(IRunKey k) { try { return k != null && !string.IsNullOrWhiteSpace(k.Get(ValueName)); } catch { return false; } }
        // on, but Windows would start a copy in another folder (e.g. the installed one while this one runs from elsewhere)
        public static bool OtherCopy(IRunKey k, string exe)
        {
            string v; try { v = k == null ? null : k.Get(ValueName); } catch { return false; }
            var e = ExeOf(v); if (e == null || string.IsNullOrEmpty(exe)) return false;
            try { return !string.Equals(Path.GetFullPath(e), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase); } catch { return true; }
        }
        // turns it on (this exe, in the tray) or off; returns a sentence for the window when it didn't work
        public static string Set(IRunKey k, bool on, string exe)
        {
            if (k == null) return "Start with Windows isn't available here.";
            try
            {
                if (on) { if (string.IsNullOrEmpty(exe)) return "Hallow Printer couldn't tell where it is installed."; k.Set(ValueName, Command(exe)); }
                else k.Delete(ValueName);
                return null;
            }
            catch (Exception e) { return "Windows didn't take the change. Details: " + Crash.NoPaths(e.Message); }
        }
    }

    // the user's own Run key (no admin). Refuses in test mode and --snap, so tests can never change what starts with this PC.
    public class RealRunKey : IRunKey
    {
        static void Guard() { if (Paths.TestMode || Snap.On) throw new InvalidOperationException("the real Run key is never used in test mode"); }
        public string Get(string name) { Guard(); using (var k = Registry.CurrentUser.OpenSubKey(StartWithWindows.KeyPath, false)) return k == null ? null : k.GetValue(name) as string; }
        public void Set(string name, string value) { Guard(); using (var k = Registry.CurrentUser.CreateSubKey(StartWithWindows.KeyPath)) k.SetValue(name, value, RegistryValueKind.String); }
        public void Delete(string name) { Guard(); using (var k = Registry.CurrentUser.OpenSubKey(StartWithWindows.KeyPath, true)) if (k != null) k.DeleteValue(name, false); }
    }

    // the stand-in: values in a small JSON file (test mode: <test folder>\run-key.json), or in memory only when File is null (--snap)
    public class FileRunKey : IRunKey
    {
        public readonly string File; readonly Dictionary<string, string> mem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public FileRunKey(string file) { File = file; }
        Dictionary<string, string> Read()
        {
            if (File == null) return mem;
            try { if (System.IO.File.Exists(File)) return new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(System.IO.File.ReadAllText(File)) ?? new Dictionary<string, string>(); } catch { }
            return new Dictionary<string, string>();
        }
        void Write(Dictionary<string, string> d)
        {
            if (File == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(File));
            System.IO.File.WriteAllText(File, new JavaScriptSerializer().Serialize(d), new UTF8Encoding(false));
        }
        public string Get(string name) { string v; return Read().TryGetValue(name, out v) ? v : null; }
        public void Set(string name, string value) { var d = Read(); d[name] = value; Write(d); }
        public void Delete(string name) { var d = Read(); if (d.Remove(name)) Write(d); }
    }

    public partial class Controller
    {
        public string StartupExe = ExePath();
        static string ExePath() { try { return System.Reflection.Assembly.GetEntryAssembly() != null ? System.Reflection.Assembly.GetEntryAssembly().Location : null; } catch { return null; } }
        public bool StartsWithWindows { get { return StartWithWindows.IsOn(W.RunKey); } }
        // the switch in Settings: writes / removes "HallowPrinter" = "<exe>" --tray (null = done, else a sentence)
        public string SetStartWithWindows(bool on)
        {
            var err = StartWithWindows.Set(W.RunKey, on, StartupExe);
            Message = err ?? (on ? "Hallow Printer now starts in the tray when you sign in to Windows - no window, just the quiet notices." : null);
            Fire();
            return err;
        }
    }
}
