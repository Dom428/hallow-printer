// Hallow Printer - where things live and the settings.
//   %APPDATA%\HallowPrinter      settings.json, status.json (counts and states only), crashes\, admin\ (the admin copy's answer, removed
//                                right after it's read), scan-pages\ (scanned pages until they're saved or dropped)
//   Scans                        Pictures\Scans unless you pick another folder (Settings > Scanning)
// Test mode: HALLOW_PRINTER_TESTDIR = a folder; everything goes there, the network is only 127.0.0.1, Windows' printers are never
// listed or changed, nothing asks for admin.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace HallowPrinter
{
    public static class Paths
    {
        static string Env(string n) { var v = Environment.GetEnvironmentVariable(n); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        public static string TestDir { get { return Env("HALLOW_PRINTER_TESTDIR"); } }
        public static bool TestMode { get { return TestDir != null; } }
        public static string Dir { get { return TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HallowPrinter"); } }
        public static string Work { get { return TestMode ? Path.Combine(TestDir, "work") : Path.Combine(Path.GetTempPath(), "HallowPrinter"); } }
        public static string DefaultScans
        {
            get
            {
                if (TestMode) return Path.Combine(TestDir, "Scans");
                var pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (string.IsNullOrEmpty(pics)) pics = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(pics, "Scans");
            }
        }
    }

    public class PrinterSettings
    {
        public string Look = "follow";
        public bool UseHallowAccent = true;
        public bool CloseToTray = true;         // the window's X keeps Hallow Printer in the tray (Quit is in the tray menu)
        public int CheckMinutes = 30;           // a quiet look at the printers' ink, paper and state (read only)
        public int LowInkPercent = 15;
        public bool AlertInk = true, AlertPaper = true, AlertOffline;   // offline is off by default: a printer that is switched off is "offline" too
        public bool UseSnmp = true;             // ask SNMP when a printer doesn't answer IPP
        public string SnmpCommunity = "public";
        public string ExtraAddresses = "";      // printers to ask by address too ("192.168.1.30, printer.local") when they don't show up by themselves
        public string ScanFolder = "";          // "" = Pictures\Scans
        public string ScanFormat = "pdf";       // pdf | jpg | png
        public int ScanDpi = 300;
        public bool ScanColor = true, ScanStraighten, ScanCrop;
        public string LastAlertKeys, LastUpdateCheck, LastCrashShown;
        // 1.1
        public bool KeepInkHistory = true, AlertBuy = true;   // ink history on this PC; "Buy soon" reminders
        public int BuyDays = 14;                              // remind when a cartridge runs out within this many days
        public string ScanSource = "glass";                   // glass | feeder (when the scanner has one)
        public bool KeepPrintHistory = true;                  // what printed, when and how many pages - on this PC only
        public string PrintPaper = "";                        // letter | a4 ("" = by the region: A4 where it's metric)
        public string PrintTo = "";                           // the printer chosen last on the Print page
        public bool BackReversed = true;                      // two-sided by hand: the backs last-first
        public bool UseWsd = true;                            // WS-Discovery as a second way to find printers
        public bool ScanSearchable;                           // 1.6: put the text on the pages into the PDF (Windows' own OCR, on this PC)
        public List<CleanMark> Cleanings = new List<CleanMark>();   // 1.3: when each printer was cleaned (this PC only)
        public List<InkMark> InkMarks = new List<InkMark>();        // 1.4: cartridges you saw print faint (until a new one is noticed)

        public string ScansDir { get { return string.IsNullOrWhiteSpace(ScanFolder) ? Paths.DefaultScans : ScanFolder; } }
        public List<string> Extra()
        {
            return (ExtraAddresses ?? "").Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(Net.HomeHost).Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToList();
        }

        public static bool Frozen;   // --snap: nothing is written
        static string FilePath { get { return Path.Combine(Paths.Dir, "settings.json"); } }
        public static PrinterSettings Load()
        {
            PrinterSettings s = null;
            try { if (File.Exists(FilePath)) s = new JavaScriptSerializer().Deserialize<PrinterSettings>(File.ReadAllText(FilePath)); } catch { s = null; }
            return Fix(s);
        }
        // fills what an older or hand-edited file left out (safe defaults)
        public static PrinterSettings Fix(PrinterSettings s)
        {
            if (s == null) s = new PrinterSettings();
            if (s.CheckMinutes < 5 || s.CheckMinutes > 24 * 60) s.CheckMinutes = 30;
            if (s.LowInkPercent < 1 || s.LowInkPercent > 50) s.LowInkPercent = 15;
            if (string.IsNullOrWhiteSpace(s.SnmpCommunity) || s.SnmpCommunity.Length > 64) s.SnmpCommunity = "public";
            if (s.ExtraAddresses == null) s.ExtraAddresses = "";
            if (s.ScanFolder == null) s.ScanFolder = "";
            var f = (s.ScanFormat ?? "").ToLowerInvariant(); s.ScanFormat = f == "jpg" || f == "png" ? f : "pdf";
            if (s.ScanDpi != 75 && s.ScanDpi != 100 && s.ScanDpi != 150 && s.ScanDpi != 200 && s.ScanDpi != 300 && s.ScanDpi != 600) s.ScanDpi = 300;
            s.Look = HallowPrinter.Look.Normalize(s.Look);
            // 1.1
            if (s.BuyDays < 3 || s.BuyDays > 60) s.BuyDays = 14;
            s.ScanSource = s.ScanSource == "feeder" ? "feeder" : "glass";
            var pp = (s.PrintPaper ?? "").ToLowerInvariant(); s.PrintPaper = pp == "a4" || pp == "letter" ? pp : PrintPlan.DefaultPaper();
            if (s.PrintTo == null) s.PrintTo = "";
            if (s.Cleanings == null) s.Cleanings = new List<CleanMark>(); s.Cleanings.RemoveAll(m => m == null || string.IsNullOrEmpty(m.Printer));   // 1.3
            if (s.InkMarks == null) s.InkMarks = new List<InkMark>(); s.InkMarks.RemoveAll(m => m == null || string.IsNullOrEmpty(m.Key) || string.IsNullOrEmpty(m.Supply));   // 1.4
            return s;
        }
        public void Save()
        {
            if (Frozen) return;
            try { Directory.CreateDirectory(Paths.Dir); File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false)); } catch { }
        }
    }
}
