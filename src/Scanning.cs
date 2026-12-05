// Hallow Printer - scanning: network scanners over eSCL (Escl.cs), USB scanners through Windows' own WIA (the scanning part of
// Windows - no vendor software), the pages of one session (several scans become one PDF), and saving them.
// Saving never overwrites: a name that's taken gets " (2)", " (3)" ...
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace HallowPrinter
{
    public class Scanner
    {
        public string Name, EsclBase, WiaId;
        public ScannerCaps Caps;
        public bool Wia { get { return WiaId != null; } }
        public string Kind { get { return Wia ? "USB (Windows scanning)" : "Network (eSCL)"; } }
    }
    public class ScanPage
    {
        public byte[] Jpeg; public int Dpi = 300; public string Note; public System.Windows.Media.ImageSource Thumb;
        // 1.1: turned (0 / 90 / 180 / 270, clockwise) and the crop box (0..1 of the turned page; null = all of it). Both are applied
        // when the pages are saved (ScanEdit.Final), so the scan itself is kept as it came until then.
        public int Turn; public System.Windows.Rect? Crop;
    }

    public interface IWia
    {
        List<Scanner> List();
        byte[] Scan(string id, int dpi, bool color, out string error);   // a JPEG
    }

    // Windows' WIA automation (wiaaut.dll, part of Windows). Test mode / --snap: nothing - never a real device.
    public class RealWia : IWia
    {
        const string JpegFormat = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
        static T OnSta<T>(Func<T> f)
        {
            T r = default(T); Exception err = null;
            var t = new Thread(() => { try { r = f(); } catch (Exception e) { err = e; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
            if (!t.Join(180000)) throw new TimeoutException("The scanner took too long.");
            if (err != null) throw err;
            return r;
        }
        public List<Scanner> List()
        {
            var l = new List<Scanner>();
            if (Paths.TestMode || Snap.On) return l;
            try
            {
                return OnSta(() =>
                {
                    var found = new List<Scanner>();
                    var t = Type.GetTypeFromProgID("WIA.DeviceManager"); if (t == null) return found;
                    dynamic dm = Activator.CreateInstance(t);
                    foreach (dynamic info in dm.DeviceInfos)
                    {
                        try
                        {
                            if ((int)info.Type != 1) continue;   // 1 = scanner
                            string name = null; try { name = (string)info.Properties["Name"].Value; } catch { }
                            found.Add(new Scanner { Name = name ?? "USB scanner", WiaId = (string)info.DeviceID });
                        }
                        catch { }
                    }
                    return found;
                });
            }
            catch { return l; }
        }
        public byte[] Scan(string id, int dpi, bool color, out string error)
        {
            error = null;
            if (Paths.TestMode || Snap.On) { error = "Test mode never uses a real scanner."; return null; }
            try
            {
                return OnSta(() =>
                {
                    var t = Type.GetTypeFromProgID("WIA.DeviceManager");
                    dynamic dm = Activator.CreateInstance(t);
                    foreach (dynamic info in dm.DeviceInfos)
                    {
                        if ((string)info.DeviceID != id) continue;
                        dynamic dev = info.Connect();
                        dynamic item = dev.Items[1];
                        try { item.Properties["6146"].Value = color ? 1 : 2; } catch { }      // current intent: colour / greyscale
                        try { item.Properties["6147"].Value = dpi; item.Properties["6148"].Value = dpi; } catch { }   // resolution
                        dynamic img = item.Transfer(JpegFormat);
                        object data = img.FileData.BinaryData;
                        return (byte[])data;
                    }
                    throw new InvalidOperationException("The scanner isn't connected any more.");
                });
            }
            catch (Exception e) { error = "The scanner didn't scan: " + Crash.NoPaths(e.Message); return null; }
        }
    }

    public static class Scanning
    {
        // a name that isn't taken yet: "Scan 2026-12-01 14.05.pdf", then "Scan 2026-12-01 14.05 (2).pdf"
        public static string FreeName(string folder, string stem, string ext)
        {
            var p = Path.Combine(folder, stem + ext);
            for (int i = 2; File.Exists(p) && i < 1000; i++) p = Path.Combine(folder, stem + " (" + i + ")" + ext);
            return p;
        }
        public static string Stem(DateTime now) { return "Scan " + now.ToString("yyyy-MM-dd HH.mm", System.Globalization.CultureInfo.InvariantCulture); }

        // saves the session: one PDF with every page, or one JPG / PNG per page. Returns the files written (error = why not).
        public static List<string> Save(IList<ScanPage> pages, string folder, string format, DateTime now, out string error)
        {
            error = null; var files = new List<string>();
            if (pages == null || pages.Count == 0) { error = "Nothing scanned yet."; return files; }
            try
            {
                Directory.CreateDirectory(folder);
                var stem = Stem(now);
                if (format == "pdf")
                {
                    var pdf = Pdf.FromJpegs(pages.Select(ScanEdit.Final).ToList(), pages.Select(p => p.Dpi).ToList(), now);
                    var f = FreeName(folder, stem, ".pdf"); Write(f, pdf); files.Add(f);
                }
                else
                {
                    for (int i = 0; i < pages.Count; i++)
                    {
                        var s = pages.Count == 1 ? stem : stem + " - page " + (i + 1);
                        var fin = ScanEdit.Final(pages[i]);
                        byte[] bytes = format == "png" ? Imaging.EncodePng(Imaging.Decode(fin), pages[i].Dpi) : fin;
                        var f = FreeName(folder, s, format == "png" ? ".png" : ".jpg"); Write(f, bytes); files.Add(f);
                    }
                }
            }
            catch (Exception e) { error = "Couldn't save the scan: " + Crash.NoPaths(e.Message); }
            return files;
        }
        // written next to the final name first, then moved in (a half-written file never has the real name)
        static void Write(string path, byte[] bytes)
        {
            var tmp = path + ".partial";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) throw new IOException("A file with that name appeared meanwhile.");
            File.Move(tmp, path);
        }
    }
}
