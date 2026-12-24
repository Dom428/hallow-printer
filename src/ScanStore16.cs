// Hallow Printer 1.6 - where scanned pages wait until they're saved: %APPDATA%\HallowPrinter\scan-pages, one JPEG per page exactly as
// the scanner sent it, and pages.json (their order, and how each is turned, straightened and cropped). So a long 600 dpi document
// isn't held in memory, and a crash, a restart or an update doesn't lose it: the pages are back at the next start. The files go as
// soon as the pages are saved or dropped. If the disk refuses, a page simply stays in memory.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;

namespace HallowPrinter
{
    public class PageEntry { public string File; public int Dpi, Turn; public double Skew; public double[] Crop; }
    public class PageIndex { public List<PageEntry> Pages = new List<PageEntry>(); }

    public class PageStore
    {
        public readonly string Dir; int n; readonly string start = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        public PageStore(string dir) { Dir = dir; }
        string Index { get { return Path.Combine(Dir, "pages.json"); } }
        string At(string name) { return Path.Combine(Dir, name); }
        static bool Ours(string name) { return !string.IsNullOrEmpty(name) && name == Path.GetFileName(name) && name.StartsWith("page-", StringComparison.Ordinal) && name.EndsWith(".jpg", StringComparison.Ordinal); }

        // writes the page; its file name, or null when the disk said no. The name carries the dpi, in case pages.json is lost.
        public string Put(byte[] jpeg, int dpi)
        {
            var name = "page-" + start + "-" + System.Threading.Interlocked.Increment(ref n).ToString("00000", CultureInfo.InvariantCulture) + "-" + dpi.ToString(CultureInfo.InvariantCulture) + "dpi.jpg";
            var tmp = At(name + ".tmp");
            try { Directory.CreateDirectory(Dir); File.WriteAllBytes(tmp, jpeg); File.Move(tmp, At(name)); return name; }
            catch { try { File.Delete(tmp); } catch { } return null; }
        }
        public byte[] Read(string name) { return File.ReadAllBytes(At(name)); }
        public void Delete(string name) { if (Ours(name)) try { File.Delete(At(name)); } catch { } }

        // remembers the order and the edits (no pages: the list goes too)
        public void Remember(IList<ScanPage> pages)
        {
            try
            {
                var ix = new PageIndex();
                foreach (var p in pages.Where(x => x.File != null)) ix.Pages.Add(new PageEntry { File = p.File, Dpi = p.Dpi, Turn = p.Turn, Skew = p.Skew, Crop = p.Crop.HasValue ? new[] { p.Crop.Value.X, p.Crop.Value.Y, p.Crop.Value.Width, p.Crop.Value.Height } : null });
                if (ix.Pages.Count == 0) { File.Delete(Index); return; }
                Directory.CreateDirectory(Dir);
                var tmp = Index + ".tmp"; File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(ix), new UTF8Encoding(false));
                if (File.Exists(Index)) File.Replace(tmp, Index, null); else File.Move(tmp, Index);
            }
            catch { }
        }
        // the pages left from last time, in order. A page written just before a crash (newer than the list) comes last; one the list
        // no longer has was removed and goes. No list, or a broken one: every page there is.
        public List<ScanPage> Restore()
        {
            var l = new List<ScanPage>();
            try
            {
                if (!Directory.Exists(Dir)) return l;
                foreach (var t in Directory.GetFiles(Dir, "*.tmp")) try { File.Delete(t); } catch { }
                PageIndex ix = null; var written = DateTime.MinValue;
                try { if (File.Exists(Index)) { ix = new JavaScriptSerializer().Deserialize<PageIndex>(File.ReadAllText(Index)); written = File.GetLastWriteTimeUtc(Index); } } catch { ix = null; }
                if (ix == null || ix.Pages == null) { ix = new PageIndex(); written = DateTime.MinValue; }
                foreach (var e in ix.Pages) if (e != null && Ours(e.File) && !l.Any(p => p.File == e.File)) Add(l, e);
                foreach (var f in Directory.GetFiles(Dir, "page-*.jpg").OrderBy(f => f, StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(f); if (l.Any(p => p.File == name)) continue;
                    if (File.GetLastWriteTimeUtc(f) >= written) Add(l, new PageEntry { File = name }); else Delete(name);
                }
            }
            catch { }
            return l;
        }
        void Add(List<ScanPage> l, PageEntry e)
        {
            try
            {
                int w, h, c; if (!Jpeg.Info(Read(e.File), out w, out h, out c)) return;
                int dpi = e.Dpi; if (dpi <= 0) { var m = System.Text.RegularExpressions.Regex.Match(e.File, "-(\\d{2,4})dpi\\.jpg$"); if (!m.Success || !int.TryParse(m.Groups[1].Value, out dpi)) dpi = 300; }
                var p = new ScanPage { Dpi = dpi < 50 || dpi > 4800 ? 300 : dpi, Turn = ScanEdit.Norm(e.Turn), Skew = Math.Abs(e.Skew) <= 10 ? e.Skew : 0 };
                if (e.Crop != null && e.Crop.Length == 4) p.Crop = ScanEdit.Clamp(new Rect(e.Crop[0], e.Crop[1], Math.Max(0, e.Crop[2]), Math.Max(0, e.Crop[3])));
                p.From(this, e.File); l.Add(p);
            }
            catch { }
        }
    }
}