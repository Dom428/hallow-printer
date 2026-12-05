// Hallow Printer 1.1 - print anything: drop a PDF or pictures on the window (or Print... and pick them) and see each sheet before
// it prints. Copies, which pages ("1-3, 5"), colour or greyscale, fit (fit the page / fill it / actual size), photo layouts (1, 2 or
// 4 per sheet) and Letter or A4. Printers without two-sided printing get a helper: the fronts first, then "turn the stack over"
// and the backs (last first by default, with a blank where the last sheet has no back, so they line up).
//   * PDFs are drawn by Windows itself (Windows.Data.Pdf, part of Windows 10 and 11 - no library, nothing downloaded).
//   * Pictures: JPG, PNG, BMP, GIF, TIFF, turned the way the camera says (EXIF orientation).
//   * Printing goes through Windows' own print path for the chosen printer (XPS, the printer's own driver) - through IPrintOut,
//     so test mode and --snap never print: the real one refuses there and the tests use a stand-in that only records the job.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter
{
    // a document to print: its pages, their size and a picture of each
    public interface IPrintDoc
    {
        string Name { get; }        // the file name ("Boarding pass.pdf"), or "3 pictures"
        int Count { get; }
        bool Photos { get; }
        Size PageInches(int i);
        BitmapSource Render(int i, int maxPx);   // frozen; any thread
    }

    public static class PrintDocs
    {
        public static readonly string[] PictureTypes = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
        public const long MaxBytes = 300L * 1024 * 1024;
        public static bool IsPdf(string f) { return string.Equals(Path.GetExtension(f ?? ""), ".pdf", StringComparison.OrdinalIgnoreCase); }
        public static bool IsPicture(string f) { return PictureTypes.Contains((Path.GetExtension(f ?? "") ?? "").ToLowerInvariant()); }
        public static bool Printable(string f) { return IsPdf(f) || IsPicture(f); }
        // one PDF, or one or more pictures (each picture is a page)
        public static IPrintDoc Open(IList<string> files, out string error)
        {
            error = null;
            var l = (files ?? new List<string>()).Where(f => !string.IsNullOrEmpty(f)).ToList();
            if (l.Count == 0) { error = "Nothing to print."; return null; }
            var odd = l.FirstOrDefault(f => !Printable(f));
            if (odd != null) { error = "\"" + Path.GetFileName(odd) + "\" isn't a PDF or a picture - open it in its own app to print it."; return null; }
            var pdfs = l.Where(IsPdf).ToList();
            if (pdfs.Count > 0 && l.Count > 1) { error = "One PDF at a time, please (or any number of pictures)."; return null; }
            try
            {
                foreach (var f in l) { var fi = new FileInfo(f); if (!fi.Exists) { error = "\"" + Path.GetFileName(f) + "\" isn't there any more."; return null; } if (fi.Length > MaxBytes) { error = "\"" + Path.GetFileName(f) + "\" is too big to print from here (over 300 MB)."; return null; } }
                if (pdfs.Count == 1) return PdfDoc.FromBytes(Path.GetFileName(pdfs[0]), File.ReadAllBytes(pdfs[0]), out error);
                return ImageDoc.FromBytes(l.Select(f => Tuple.Create(Path.GetFileName(f), File.ReadAllBytes(f))).ToList(), out error);
            }
            catch (Exception e) { error = "Couldn't open it: " + Crash.NoPaths(e.Message); return null; }
        }
    }

    // pictures: each one a page, at its own size (pixels / its dpi), turned the way the camera says
    public class ImageDoc : IPrintDoc
    {
        readonly List<byte[]> data = new List<byte[]>(); readonly List<Size> sizes = new List<Size>(); readonly List<int> turns = new List<int>();
        public string Name { get; private set; }
        public int Count { get { return data.Count; } }
        public bool Photos { get { return true; } }
        public static ImageDoc FromBytes(IList<Tuple<string, byte[]>> files, out string error)
        {
            error = null; var d = new ImageDoc { Name = files.Count == 1 ? files[0].Item1 : Fmt.Count(files.Count, "picture") };
            foreach (var f in files)
            {
                try
                {
                    using (var ms = new MemoryStream(f.Item2))
                    {
                        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                        var fr = dec.Frames[0];
                        int turn = Orientation(fr.Metadata as BitmapMetadata);
                        double dpiX = fr.DpiX > 1 ? fr.DpiX : 96, dpiY = fr.DpiY > 1 ? fr.DpiY : 96;
                        var sz = new Size(fr.PixelWidth / dpiX, fr.PixelHeight / dpiY);
                        if (turn == 90 || turn == 270) sz = new Size(sz.Height, sz.Width);
                        d.data.Add(f.Item2); d.sizes.Add(sz); d.turns.Add(turn);
                    }
                }
                catch { error = "\"" + f.Item1 + "\" couldn't be read as a picture."; return null; }
            }
            return d;
        }
        // EXIF orientation (1 = as is, 6 = turn 90° right, 3 = 180°, 8 = 90° left); mirrored ones are treated as their turn
        static int Orientation(BitmapMetadata m)
        {
            try
            {
                if (m == null) return 0;
                object o = null;
                foreach (var q in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" }) { try { if (m.ContainsQuery(q)) { o = m.GetQuery(q); break; } } catch { } }
                int v = o == null ? 1 : Convert.ToInt32(o, CultureInfo.InvariantCulture);
                return v == 6 || v == 5 ? 90 : v == 3 || v == 4 ? 180 : v == 8 || v == 7 ? 270 : 0;
            }
            catch { return 0; }
        }
        public Size PageInches(int i) { return sizes[i]; }
        public BitmapSource Render(int i, int maxPx)
        {
            using (var ms = new MemoryStream(data[i]))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bi.StreamSource = ms;
                var sz = sizes[i]; bool side = turns[i] == 90 || turns[i] == 270;
                // decode no bigger than needed (the longer side <= maxPx)
                if (maxPx > 0) { if ((side ? sz.Height : sz.Width) >= (side ? sz.Width : sz.Height)) bi.DecodePixelWidth = maxPx; else bi.DecodePixelHeight = maxPx; }
                bi.EndInit(); bi.Freeze();
                BitmapSource b = bi;
                if (maxPx > 0 && Math.Max(bi.PixelWidth, bi.PixelHeight) > maxPx * 1.05) { var k = maxPx / (double)Math.Max(bi.PixelWidth, bi.PixelHeight); b = new TransformedBitmap(bi, new ScaleTransform(k, k)); b.Freeze(); }
                if (turns[i] != 0) { var tb = new TransformedBitmap(b, new RotateTransform(turns[i])); tb.Freeze(); b = tb; }
                return b;
            }
        }
    }

    // a PDF, drawn by Windows' own PDF renderer (Windows.Data.Pdf). Its calls run on a worker (MTA) thread, one at a time.
    public class PdfDoc : IPrintDoc
    {
        Windows.Data.Pdf.PdfDocument doc; readonly List<Size> sizes = new List<Size>(); readonly object gate = new object();
        public string Name { get; private set; }
        public int Count { get { return sizes.Count; } }
        public bool Photos { get { return false; } }
        public static PdfDoc FromBytes(string name, byte[] bytes, out string error)
        {
            error = null;
            if (bytes == null || bytes.Length < 8 || bytes[0] != '%' || bytes[1] != 'P' || bytes[2] != 'D' || bytes[3] != 'F') { error = "\"" + name + "\" isn't a PDF inside."; return null; }
            var d = new PdfDoc { Name = name }; string err = null;
            Mta(() =>
            {
                try
                {
                    var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    var dw = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)); dw.WriteBytes(bytes); Wait(dw.StoreAsync());
                    d.doc = Wait(Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(ras));
                    if (d.doc.IsPasswordProtected) { err = "\"" + name + "\" is locked with a password - print it from the app that opens it."; return; }
                    for (uint i = 0; i < d.doc.PageCount; i++) using (var p = d.doc.GetPage(i)) d.sizes.Add(new Size(p.Size.Width / 96.0, p.Size.Height / 96.0));
                }
                catch (Exception e) { err = e is IOException && e.Message.Contains("password") ? "\"" + name + "\" is locked with a password - print it from the app that opens it." : "\"" + name + "\" couldn't be opened as a PDF (Windows' PDF reader said no)."; }
            });
            if (err == null && d.sizes.Count == 0) err = "\"" + name + "\" has no pages.";
            if (err != null) { error = err; return null; }
            return d;
        }
        public Size PageInches(int i) { return sizes[i]; }
        public BitmapSource Render(int i, int maxPx)
        {
            byte[] png = null; string err = null;
            lock (gate)
                Mta(() =>
                {
                    try
                    {
                        using (var page = doc.GetPage((uint)i))
                        {
                            var o = new Windows.Data.Pdf.PdfPageRenderOptions();
                            var sz = sizes[i]; double k = maxPx / Math.Max(sz.Width, sz.Height);
                            o.DestinationWidth = (uint)Math.Max(8, Math.Round(sz.Width * k)); o.DestinationHeight = (uint)Math.Max(8, Math.Round(sz.Height * k));
                            var outS = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                            Wait(page.RenderToStreamAsync(outS, o));
                            var dr = new Windows.Storage.Streams.DataReader(outS.GetInputStreamAt(0));
                            var n = Wait(dr.LoadAsync((uint)outS.Size)); png = new byte[n]; dr.ReadBytes(png);
                        }
                    }
                    catch (Exception e) { err = e.Message; }
                });
            if (png == null) throw new IOException("page " + (i + 1) + " couldn't be drawn" + (err != null ? ": " + err : ""));
            using (var ms = new MemoryStream(png))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit(); bi.Freeze(); return bi;
            }
        }
        static void Mta(Action a)
        {
            Exception ex = null;
            var t = new Thread(() => { try { a(); } catch (Exception e) { ex = e; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA); t.Start();
            if (!t.Join(120000)) throw new TimeoutException("Windows' PDF reader took too long.");
            if (ex != null) throw ex;
        }
        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var until = DateTime.UtcNow.AddSeconds(90);
            while (op.Status == Windows.Foundation.AsyncStatus.Started) { if (DateTime.UtcNow > until) { op.Cancel(); throw new TimeoutException("too slow"); } Thread.Sleep(3); }
            if (op.Status != Windows.Foundation.AsyncStatus.Completed) throw new IOException(op.ErrorCode != null ? op.ErrorCode.Message : "failed");
            return op.GetResults();
        }
        static void Wait(Windows.Foundation.IAsyncAction op)
        {
            var until = DateTime.UtcNow.AddSeconds(90);
            while (op.Status == Windows.Foundation.AsyncStatus.Started) { if (DateTime.UtcNow > until) { op.Cancel(); throw new TimeoutException("too slow"); } Thread.Sleep(3); }
            if (op.Status != Windows.Foundation.AsyncStatus.Completed) throw new IOException(op.ErrorCode != null ? op.ErrorCode.Message : "failed");
            op.GetResults();
        }
    }

    public class PrintOptions
    {
        public int Copies = 1;
        public string Pages = "";           // "" = all, else "1-3, 5, 8-"
        public bool Grey;
        public string Fit = "fit";          // fit | fill | actual
        public int PerSheet = 1;            // 1, 2 or 4
        public bool TwoSided;               // by hand: fronts first, then the backs
        public bool BackReversed = true;    // the backs last-first (most printers stack face down)
        public string Paper = "letter";     // letter | a4
    }
    public class Placement { public int Page; public Rect Cell; }   // a page of the document in a cell of the sheet (inches)
    public class Sheet { public readonly List<Placement> Items = new List<Placement>(); }

    public static class PrintPlan
    {
        public const double Margin = 0.25, Gap = 0.2;   // inches: most printers can't print the outer quarter inch
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static Size Paper(string p) { return p == "a4" ? new Size(8.27, 11.69) : new Size(8.5, 11); }
        public static string PaperWord(string p) { return p == "a4" ? "A4" : "Letter"; }
        public static string DefaultPaper() { try { return RegionInfo.CurrentRegion.IsMetric ? "a4" : "letter"; } catch { return "letter"; } }

        // "1-3, 5, 8-" -> 0-based page numbers in that order (repeats allowed); "" / "all" = every page
        public static List<int> ParsePages(string text, int count, out string error)
        {
            error = null; var l = new List<int>();
            var t = (text ?? "").Trim();
            if (t.Length == 0 || t.Equals("all", StringComparison.OrdinalIgnoreCase)) return Enumerable.Range(0, count).ToList();
            foreach (var raw in t.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = Regex.Replace(raw.Trim(), @"\s+", "").Replace('–', '-');
                if (part.Length == 0) continue;
                var m = Regex.Match(part, @"^(\d*)-(\d*)$"); int a, b;
                if (m.Success && (m.Groups[1].Length > 0 || m.Groups[2].Length > 0))
                {
                    a = m.Groups[1].Length > 0 ? Num(m.Groups[1].Value) : 1; b = m.Groups[2].Length > 0 ? Num(m.Groups[2].Value) : count;
                    if (a < 1 || b < 1) { error = "Pages start at 1."; return null; }
                    if (a > count || b > count) { error = "Page " + Math.Max(a, b) + " isn't in this document (it has " + Fmt.Count(count, "page") + ")."; return null; }
                    if (a <= b) for (int i = a; i <= b; i++) l.Add(i - 1); else for (int i = a; i >= b; i--) l.Add(i - 1);
                }
                else if (Regex.IsMatch(part, @"^\d+$"))
                {
                    a = Num(part);
                    if (a < 1) { error = "Pages start at 1."; return null; }
                    if (a > count) { error = "Page " + a + " isn't in this document (it has " + Fmt.Count(count, "page") + ")."; return null; }
                    l.Add(a - 1);
                }
                else { error = "\"" + raw.Trim() + "\" isn't a page number - use numbers like 1-3, 5."; return null; }
                if (l.Count > 5000) { error = "That's a lot of pages - print fewer at a time."; return null; }
            }
            if (l.Count == 0) { error = "No pages chosen."; return null; }
            return l;
        }
        static int Num(string s) { int n; return int.TryParse(s, NumberStyles.None, Inv, out n) ? n : int.MaxValue; }

        // the cells of a sheet: 1 = the whole printable area, 2 = top and bottom halves, 4 = a 2 x 2 grid
        public static List<Rect> Cells(int per, Size paper)
        {
            double x = Margin, y = Margin, w = paper.Width - 2 * Margin, h = paper.Height - 2 * Margin;
            var l = new List<Rect>();
            if (per == 2) { var ch = (h - Gap) / 2; l.Add(new Rect(x, y, w, ch)); l.Add(new Rect(x, y + ch + Gap, w, ch)); }
            else if (per == 4) { var cw = (w - Gap) / 2; var ch = (h - Gap) / 2; l.Add(new Rect(x, y, cw, ch)); l.Add(new Rect(x + cw + Gap, y, cw, ch)); l.Add(new Rect(x, y + ch + Gap, cw, ch)); l.Add(new Rect(x + cw + Gap, y + ch + Gap, cw, ch)); }
            else l.Add(new Rect(x, y, w, h));
            return l;
        }
        public static List<Sheet> Sheets(IList<int> pages, PrintOptions o)
        {
            int per = o.PerSheet == 2 || o.PerSheet == 4 ? o.PerSheet : 1;
            var cells = Cells(per, Paper(o.Paper)); var l = new List<Sheet>();
            for (int i = 0; i < pages.Count; i += per)
            {
                var s = new Sheet();
                for (int k = 0; k < per && i + k < pages.Count; k++) s.Items.Add(new Placement { Page = pages[i + k], Cell = cells[k] });
                l.Add(s);
            }
            return l;
        }
        // where a page goes in its cell (inches) and whether it's turned a quarter to suit the cell (fit / fill only)
        public static Rect Place(Size content, Rect cell, string fit, out bool turn)
        {
            turn = false;
            double cw = Math.Max(0.01, content.Width), ch = Math.Max(0.01, content.Height);
            if (fit != "actual")
            {
                bool cellWide = cell.Width > cell.Height * 1.02, cellTall = cell.Height > cell.Width * 1.02;
                bool wide = cw > ch * 1.02, tall = ch > cw * 1.02;
                turn = cellWide && tall || cellTall && wide;
            }
            double ew = turn ? ch : cw, eh = turn ? cw : ch;
            double k = fit == "actual" ? 1 : fit == "fill" ? Math.Max(cell.Width / ew, cell.Height / eh) : Math.Min(cell.Width / ew, cell.Height / eh);
            double w = ew * k, h = eh * k;
            return new Rect(cell.X + (cell.Width - w) / 2, cell.Y + (cell.Height - h) / 2, w, h);
        }
        // the sheets in the order they print: every copy whole (collated)
        public static List<int> Order(int sheets, int copies)
        {
            var l = new List<int>();
            for (int c = 0; c < Math.Max(1, copies); c++) for (int i = 0; i < sheets; i++) l.Add(i);
            return l;
        }
        // two-sided by hand: sheet sides in pairs (each copy starts on a fresh piece of paper; -1 = a blank side). Fronts print first in
        // order; the backs go after the stack is turned over - last first when reversed, with a blank for a last sheet without a back.
        public static void Duplex(int sheets, int copies, bool reversed, out List<int> fronts, out List<int> backs)
        {
            var seq = new List<int>();
            for (int c = 0; c < Math.Max(1, copies); c++) { for (int i = 0; i < sheets; i++) seq.Add(i); if (sheets % 2 == 1) seq.Add(-1); }
            fronts = new List<int>(); backs = new List<int>();
            for (int i = 0; i < seq.Count; i += 2) { fronts.Add(seq[i]); backs.Add(i + 1 < seq.Count ? seq[i + 1] : -1); }
            if (reversed) backs.Reverse();
            else while (backs.Count > 0 && backs[backs.Count - 1] == -1) backs.RemoveAt(backs.Count - 1);   // the last sheet just stays in the tray
        }

        // one sheet as a picture, in WPF units (1/96 inch): white paper, each page in its place (clipped to its cell)
        public static DrawingVisual Compose(Sheet sheet, Size paperIn, string fit, bool grey, Func<int, Size> pageIn, Func<int, BitmapSource> picture)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, paperIn.Width * 96, paperIn.Height * 96));
                if (sheet != null)
                    foreach (var it in sheet.Items)
                    {
                        bool turn; var r = Place(pageIn(it.Page), it.Cell, fit, out turn);
                        BitmapSource b; try { b = picture(it.Page); } catch { b = null; }
                        var cell = new Rect(it.Cell.X * 96, it.Cell.Y * 96, it.Cell.Width * 96, it.Cell.Height * 96);
                        var rr = new Rect(r.X * 96, r.Y * 96, r.Width * 96, r.Height * 96);
                        dc.PushClip(new RectangleGeometry(cell));
                        if (b == null) dc.DrawRectangle(null, new Pen(Brushes.LightGray, 1), rr);
                        else
                        {
                            if (grey) { var g = new FormatConvertedBitmap(b, PixelFormats.Gray8, null, 0); g.Freeze(); b = g; }
                            if (turn)
                            {
                                double cx = rr.X + rr.Width / 2, cy = rr.Y + rr.Height / 2;
                                dc.PushTransform(new RotateTransform(90, cx, cy));
                                dc.DrawImage(b, new Rect(cx - rr.Height / 2, cy - rr.Width / 2, rr.Height, rr.Width));
                                dc.Pop();
                            }
                            else dc.DrawImage(b, rr);
                        }
                        dc.Pop();
                    }
            }
            return dv;
        }
        // a small picture of a sheet for the preview (width in pixels)
        public static BitmapSource Thumb(DrawingVisual v, Size paperIn, int widthPx)
        {
            double k = widthPx / (paperIn.Width * 96);
            var host = new DrawingVisual();
            using (var dc = host.RenderOpen()) { dc.PushTransform(new ScaleTransform(k, k)); dc.DrawDrawing(v.Drawing); dc.Pop(); }
            var bmp = new RenderTargetBitmap(widthPx, (int)Math.Ceiling(paperIn.Height * 96 * k), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host); bmp.Freeze(); return bmp;
        }
    }

    // what goes to the printer: the sheets in the order they print (-1 = a blank side), each drawn when the printer asks for it
    public class PrintJobSpec
    {
        public string Printer, Name, Paper = "letter"; public bool Grey; public Size PaperIn;
        public List<int> Sequence = new List<int>();
        public Func<int, DrawingVisual> Sheet;   // sheet number -> the sheet, drawn on the printing thread
        public int Sides { get { return Sequence.Count; } }
    }
    public interface IPrintOut { string Print(PrintJobSpec job); }   // null = sent to Windows' queue, else why not

    // Windows' own print path (System.Printing / XPS) for one printer queue. Refuses in test mode and --snap.
    public class RealPrintOut : IPrintOut
    {
        public string Print(PrintJobSpec job)
        {
            if (Paths.TestMode || Snap.On) return "Test mode never prints.";
            string err = null;
            var t = new Thread(() =>
            {
                try
                {
                    using (var server = new System.Printing.LocalPrintServer())
                    {
                        var q = server.GetPrintQueues(new[] { System.Printing.EnumeratedPrintQueueTypes.Local, System.Printing.EnumeratedPrintQueueTypes.Connections }).FirstOrDefault(x => string.Equals(x.FullName, job.Printer, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name, job.Printer, StringComparison.OrdinalIgnoreCase));
                        if (q == null) { err = "Windows doesn't know the printer \"" + job.Printer + "\" any more."; return; }
                        using (q)
                        {
                            var tk = new System.Printing.PrintTicket
                            {
                                CopyCount = 1, PageOrientation = System.Printing.PageOrientation.Portrait, Duplexing = System.Printing.Duplexing.OneSided,
                                OutputColor = job.Grey ? System.Printing.OutputColor.Grayscale : System.Printing.OutputColor.Color,
                                PageMediaSize = new System.Printing.PageMediaSize(job.Paper == "a4" ? System.Printing.PageMediaSizeName.ISOA4 : System.Printing.PageMediaSizeName.NorthAmericaLetter, job.PaperIn.Width * 96, job.PaperIn.Height * 96),
                            };
                            var merged = q.MergeAndValidatePrintTicket(q.UserPrintTicket ?? q.DefaultPrintTicket, tk).ValidatedPrintTicket;
                            q.CurrentJobSettings.Description = job.Name;
                            var w = System.Printing.PrintQueue.CreateXpsDocumentWriter(q);
                            w.Write(new SheetPaginator(job), merged);
                        }
                    }
                }
                catch (Exception e) { err = "Windows didn't take the print job: " + Crash.NoPaths(e.Message); }
            }) { IsBackground = true, Name = "print" };
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            return err;
        }
    }
    public class SheetPaginator : DocumentPaginator
    {
        readonly PrintJobSpec job; Size size;
        public SheetPaginator(PrintJobSpec j) { job = j; size = new Size(j.PaperIn.Width * 96, j.PaperIn.Height * 96); }
        public override DocumentPage GetPage(int n)
        {
            var s = job.Sequence[n];
            var v = s < 0 ? PrintPlan.Compose(null, job.PaperIn, "fit", false, i => new Size(1, 1), i => null) : job.Sheet(s);
            return new DocumentPage(v, size, new Rect(size), new Rect(size));
        }
        public override bool IsPageCountValid { get { return true; } }
        public override int PageCount { get { return job.Sequence.Count; } }
        public override Size PageSize { get { return size; } set { size = value; } }
        public override IDocumentPaginatorSource Source { get { return null; } }
    }
    // tests and --snap: the job is recorded (and every sheet drawn once, to check it can be), nothing reaches Windows
    public class FakePrintOut : IPrintOut
    {
        public readonly List<PrintJobSpec> Jobs = new List<PrintJobSpec>(); public string Answer; public int Drawn;
        public string Print(PrintJobSpec job)
        {
            lock (Jobs) Jobs.Add(job);
            if (Answer != null) return Answer;
            foreach (var s in job.Sequence.Distinct()) if (s >= 0 && job.Sheet != null) { var v = job.Sheet(s); if (v != null) Drawn++; }
            return null;
        }
    }

    // the Print page
    public class PrintState
    {
        public IPrintDoc Doc; public bool Loading; public string Error, Message;
        public PrintOptions O = new PrintOptions();
        public string Printer;
        public List<BitmapSource> Previews = new List<BitmapSource>(); public int SheetCount;
        public List<int> Backs; public string BackPrinter;   // two-sided by hand: the backs still to print after the stack is turned over
        public readonly Dictionary<int, BitmapSource> Small = new Dictionary<int, BitmapSource>();   // page -> its preview picture
    }

    public partial class Controller
    {
        public PrintState Print = new PrintState();
        public const int PreviewMax = 12;
        // drop / Print...: opens the files (a PDF, or pictures) on the Print page
        public void OpenForPrint(IList<string> files)
        {
            Print.Loading = true; Print.Error = null; Print.Message = null; Print.Backs = null; Fire();
            if (Win != null) Win.Go("print");
            Background(() =>
            {
                string err; var d = PrintDocs.Open(files, out err);
                OnUi(() => { Print.Loading = false; if (d == null) Print.Error = err; else UseDoc(d); Fire(); });
            }, "open to print");
        }
        public void UseDoc(IPrintDoc d)
        {
            Print.Doc = d; Print.Error = null; Print.Small.Clear(); Print.Backs = null; Print.Message = null; Print.O.Pages = "";
            if (Print.Printer == null || R.Printer(Print.Printer) == null) Print.Printer = PrintTargets().FirstOrDefault();
            BuildPreview();
        }
        // the printers to choose from: the chosen one last time, then the default, then the rest (duplicate queues left out)
        public List<string> PrintTargets()
        {
            var extra = new HashSet<string>(R.Dups.SelectMany(g => g.Extra).Select(p => p.Name));
            var l = R.Printers.Where(p => !extra.Contains(p.Name)).OrderByDescending(p => p.Name == S.PrintTo).ThenByDescending(p => p.IsDefault).ThenBy(p => p.Virtual).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => p.Name).ToList();
            return l;
        }
        public List<int> PrintPages(out string error)
        {
            error = null; if (Print.Doc == null) { error = "Nothing to print."; return null; }
            return PrintPlan.ParsePages(Print.O.Pages, Print.Doc.Count, out error);
        }
        BitmapSource SmallPage(int i)
        {
            BitmapSource b; if (Print.Small.TryGetValue(i, out b)) return b;
            b = Print.Doc.Render(i, 360); Print.Small[i] = b; return b;
        }
        public void BuildPreview()
        {
            var p = Print; p.Previews.Clear(); p.SheetCount = 0; p.Error = null;
            if (p.Doc == null) return;
            string err; var pages = PrintPages(out err);
            if (pages == null) { p.Error = err; return; }
            var sheets = PrintPlan.Sheets(pages, p.O); p.SheetCount = sheets.Count;
            var paper = PrintPlan.Paper(p.O.Paper); var doc = p.Doc;
            foreach (var sh in sheets.Take(PreviewMax))
            {
                try { p.Previews.Add(PrintPlan.Thumb(PrintPlan.Compose(sh, paper, p.O.Fit, p.O.Grey, doc.PageInches, SmallPage), paper, 220)); }
                catch (Exception e) { p.Error = "The preview couldn't be drawn: " + Crash.NoPaths(e.Message); break; }
            }
        }
        public void PrintOption(Action<PrintOptions> change) { change(Print.O); Print.Backs = null; Print.Message = null; BuildPreview(); Fire(); }
        public void PrintTo(string printer) { Print.Printer = printer; S.PrintTo = printer ?? ""; S.Save(); Fire(); }
        public int PrintSides { get { int n = Print.SheetCount * Math.Max(1, Print.O.Copies); return n; } }

        // Print: one side - every sheet of every copy; two-sided by hand - the fronts now, the backs after the stack is turned over
        public string PrintNow()
        {
            if (Busy) return "busy";
            var p = Print; if (p.Doc == null) return "nothing";
            if (string.IsNullOrEmpty(p.Printer) || R.Printer(p.Printer) == null) { p.Error = "Choose a printer first."; Fire(); return p.Error; }
            string err; var pages = PrintPages(out err); if (pages == null) { p.Error = err; Fire(); return err; }
            var sheets = PrintPlan.Sheets(pages, p.O);
            List<int> seq; List<int> backs = null;
            if (p.O.TwoSided && sheets.Count * Math.Max(1, p.O.Copies) > 1) PrintPlan.Duplex(sheets.Count, p.O.Copies, p.O.BackReversed, out seq, out backs);
            else seq = PrintPlan.Order(sheets.Count, p.O.Copies);
            if (seq.Count > 40 && !Ask.Confirm(Win, "Print " + seq.Count + " sheets?", "\"" + p.Doc.Name + "\" makes " + Fmt.Count(seq.Count, "sheet") + (p.O.Copies > 1 ? " (" + p.O.Copies + " copies)" : "") + " on \"" + Alerts.Short(p.Printer) + "\". Check the paper tray has enough.", "Print them", "Not now", AskTone.Careful)) return "declined";
            Send(sheets, seq, backs != null ? "fronts" : null, () => { if (backs != null) { p.Backs = backs; p.BackPrinter = p.Printer; } });
            return null;
        }
        // the second half of two-sided by hand
        public string PrintBacks()
        {
            if (Busy) return "busy";
            var p = Print; if (p.Backs == null || p.Doc == null) return "nothing";
            string err; var pages = PrintPages(out err); if (pages == null) { p.Error = err; Fire(); return err; }
            var sheets = PrintPlan.Sheets(pages, p.O); var backs = p.Backs; var printer = p.BackPrinter ?? p.Printer;
            p.Printer = printer;
            Send(sheets, backs, "backs", () => p.Backs = null);
            return null;
        }
        public void ForgetBacks() { Print.Backs = null; Print.Message = null; Fire(); }
        void Send(List<Sheet> sheets, List<int> seq, string half, Action done)
        {
            var p = Print; var doc = p.Doc; var o = p.O; var paper = PrintPlan.Paper(o.Paper); var printer = p.Printer;
            var cache = new Dictionary<int, BitmapSource>();
            Func<int, BitmapSource> big = i => { BitmapSource b; lock (cache) if (cache.TryGetValue(i, out b)) return b; var sz = doc.PageInches(i); b = doc.Render(i, doc.Photos ? 4000 : (int)Math.Min(4200, Math.Max(sz.Width, sz.Height) * 200)); lock (cache) { if (cache.Count > 6) cache.Clear(); cache[i] = b; } return b; };
            var job = new PrintJobSpec { Printer = printer, Name = doc.Name, Paper = o.Paper, PaperIn = paper, Grey = o.Grey, Sequence = seq, Sheet = n => PrintPlan.Compose(sheets[n], paper, o.Fit, o.Grey, doc.PageInches, big) };
            BusyWhat = "printing"; p.Error = null; p.Message = null; Fire();
            Background(() =>
            {
                var e = W.Printer.Print(job);
                OnUi(() =>
                {
                    BusyWhat = null;
                    if (e != null) p.Error = e;
                    else
                    {
                        done();
                        var sides = seq.Count(x => x >= 0);
                        RecordPrint(new PrintRecord { When = InkHistory.Iso(Now()), Printer = printer, Document = doc.Name, Pages = sides, Copies = Math.Max(1, o.Copies), Source = "Hallow Printer", Outcome = half == "fronts" ? "Fronts printed" : "Sent" });
                        p.Message = half == "fronts"
                            ? "The fronts are on their way (" + Fmt.Count(seq.Count, "sheet") + ")."
                            : half == "backs" ? "The backs are on their way - that's the lot." : Fmt.Count(sides, "sheet") + " sent to \"" + Alerts.Short(printer) + "\". It shows in the queue while it prints.";
                    }
                    Fire(); Refresh(true);
                });
            }, "print");
        }
    }
}
