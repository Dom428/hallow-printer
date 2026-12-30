// Hallow Printer 1.6: scan documents (pages on disk, scan again, put back, nothing lost), searchable PDFs and per-page tidying.
// The PDFs are read back by a small reader written here - structure, xref, the text through its ToUnicode map and where each word
// lies - and compared with where the ink really is in the picture. Made-up pages, DemoNet, files only in the test folder. The one
// real part is Windows' own OCR on a page drawn here (skipped when Windows has no English OCR).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter.Tests
{
    // a PDF read back, only what Hallow Printer writes; anything unexpected throws
    public class PdfRead
    {
        public class Word { public string Text; public Point Start, End; public double Size, Dx, Dy; }
        public class PageRead { public double W, H; public byte[] Jpeg; public string Content; public List<Word> Words = new List<Word>(); public string Text = ""; }
        public List<PageRead> Pages = new List<PageRead>(); public Dictionary<int, string> Objects = new Dictionary<int, string>();
        static readonly Encoding L1 = Encoding.GetEncoding(28591);
        static double D(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }
        static void Need(bool ok, string what) { if (!ok) throw new InvalidDataException("PDF: " + what); }
        public PdfRead(byte[] pdf)
        {
            var t = L1.GetString(pdf); Need(t.StartsWith("%PDF-1.4\n", StringComparison.Ordinal) && t.EndsWith("%%EOF\n", StringComparison.Ordinal), "header / end");
            int xref = int.Parse(Regex.Match(t.Substring(t.Length - 40), @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value); Need(t.Substring(xref, 7) == "xref\n0 ", "startxref");
            var lines = t.Substring(xref).Split('\n'); int size = int.Parse(lines[1].Split(' ')[1]);
            Need(lines[2] == "0000000000 65535 f " && t.Substring(xref).Contains("/Size " + size + " "), "xref head");
            for (int i = 1; i < size; i++)
            {
                Need(Regex.IsMatch(lines[2 + i], @"^\d{10} 00000 n $"), "xref line " + i);
                int off = int.Parse(lines[2 + i].Substring(0, 10)); var head = i + " 0 obj\n"; Need(string.CompareOrdinal(t, off, head, 0, head.Length) == 0, "xref offset " + i);
                int body = off + head.Length, end;
                var sm = Regex.Match(t.Substring(body, Math.Min(600, t.Length - body)), @"^<<.*?/Length (\d+).*?>>\nstream\n");
                if (sm.Success) { end = body + sm.Length + int.Parse(sm.Groups[1].Value); Need(Regex.IsMatch(t.Substring(end, 20), @"^\n?endstream\nendobj\n"), "stream length of " + i); }
                else end = t.IndexOf("\nendobj\n", body, StringComparison.Ordinal);
                Objects[i] = t.Substring(body, end - body);
            }
            var root = Ref(t.Substring(xref), "Root"); var pages = Ref(Objects[root], "Pages");
            var kids = Regex.Match(Objects[pages], @"/Kids \[(.*?)\]").Groups[1].Value; var nums = Regex.Matches(kids, @"(\d+) 0 R").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
            Need(nums.Count == int.Parse(Regex.Match(Objects[pages], @"/Count (\d+)").Groups[1].Value), "page count");
            foreach (var n in nums)
            {
                var o = Objects[n]; var mb = Regex.Match(o, @"/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]"); Need(Ref(o, "Parent") == pages, "parent");
                var p = new PageRead { W = D(mb.Groups[1].Value), H = D(mb.Groups[2].Value), Jpeg = L1.GetBytes(Stream(Ref(o, "Im0"))), Content = Stream(Ref(o, "Contents")) };
                Need(p.Content.Contains(" cm /Im0 Do Q\n"), "the picture"); Pages.Add(p);
                if (o.Contains("/F1 ")) ReadText(p, Ref(o, "F1")); else Need(!p.Content.Contains("Tj"), "text without a font");
            }
        }
        static int Ref(string o, string key) { var m = Regex.Match(o, "/" + key + @" (\d+) 0 R"); Need(m.Success, "/" + key); return int.Parse(m.Groups[1].Value); }
        public string Stream(int n) { var o = Objects[n]; var i = o.IndexOf("\nstream\n", StringComparison.Ordinal); Need(i > 0, "stream " + n); return o.Substring(i + 8); }
        void ReadText(PageRead p, int font)
        {
            var f0 = Objects[font]; Need(f0.Contains("/Type0") && f0.Contains("/Identity-H"), "font");
            var cid = Objects[int.Parse(Regex.Match(f0, @"/DescendantFonts \[(\d+) 0 R\]").Groups[1].Value)]; double dw = D(Regex.Match(cid, @"/DW (\d+)").Groups[1].Value) / 1000;
            Need(Stream(Ref(Objects[Ref(cid, "FontDescriptor")], "FontFile2")).StartsWith("\0\u0001\0\0", StringComparison.Ordinal), "font file");
            var map = new Dictionary<string, string>();
            foreach (Match b in Regex.Matches(Stream(Ref(f0, "ToUnicode")), @"(\d+) beginbfchar\n(.*?)endbfchar", RegexOptions.Singleline))
            {
                var ms = Regex.Matches(b.Groups[2].Value, "<([0-9A-F]{4})> <((?:[0-9A-F]{4})+)>\n"); Need(ms.Count == int.Parse(b.Groups[1].Value) && ms.Count <= 100, "bfchar block");
                foreach (Match m in ms) map.Add(m.Groups[1].Value, string.Concat(Regex.Matches(m.Groups[2].Value, "....").Cast<Match>().Select(x => (char)Convert.ToInt32(x.Value, 16))));
            }
            Need(Stream(Ref(cid, "CIDToGIDMap")).Length == 2 * (map.Count + 1), "CIDToGIDMap");
            Need(p.Content.StartsWith("BT 3 Tr\n", StringComparison.Ordinal) && p.Content.Contains("ET\nq "), "invisible text, before the picture");
            double size = 0, tz = 100; var tm = Matrix.Identity; var all = new StringBuilder(); string lineOf = null;
            foreach (Match m in Regex.Matches(p.Content, @"/F1 (\S+) Tf |(\S+) Tz |(\S+) (\S+) (\S+) (\S+) (\S+) (\S+) Tm |<([0-9A-F]*)> Tj\n"))
            {
                if (m.Groups[1].Success) size = D(m.Groups[1].Value);
                else if (m.Groups[2].Success) { tz = D(m.Groups[2].Value); Need(tz > 0, "Tz"); }
                else if (m.Groups[3].Success) tm = new Matrix(D(m.Groups[3].Value), D(m.Groups[4].Value), D(m.Groups[5].Value), D(m.Groups[6].Value), D(m.Groups[7].Value), D(m.Groups[8].Value));
                else
                {
                    var hex = m.Groups[9].Value; Need(hex.Length > 0 && hex.Length % 4 == 0, "codes");
                    var s = string.Concat(Regex.Matches(hex, "....").Cast<Match>().Select(x => map[x.Value])); double w = hex.Length / 4 * dw * size * tz / 100;
                    var a = tm.Transform(new Point(0, 0)); var e = tm.Transform(new Point(w, 0));
                    if (s != " ")
                    {
                        var key = Math.Round(Math.Abs(a.Y * tm.M11 - a.X * tm.M12)).ToString(CultureInfo.InvariantCulture);   // how far this line of text is from the corner
                        if (lineOf != null && key != lineOf) all.Append('\n'); lineOf = key;
                        p.Words.Add(new Word { Text = s, Start = a, End = e, Size = size, Dx = tm.M11, Dy = tm.M12 });
                    }
                    all.Append(s); tm = new Matrix(tm.M11, tm.M12, tm.M21, tm.M22, e.X, e.Y);
                }
            }
            p.Text = all.ToString();
        }
    }

    public static partial class Run
    {
        static void Tests16() { SearchablePdf16(); LineUp16(); OcrTrouble16(); RealOcr16(); Tidy16(); Store16(); Document16(); Quit16(); Ui16(); }

        static OcrPage OcrOf(int w, int h, double angle, params object[][] lines)
        {
            var p = new OcrPage { W = w, H = h, Angle = angle };
            foreach (var l in lines) { var o = new OcrLine(); for (int i = 0; i < l.Length; i += 2) o.Words.Add(new OcrWord { Text = (string)l[i], Box = (Rect)l[i + 1] }); p.Lines.Add(o); }
            return p;
        }
        static byte[] PdfOf(params OcrPage[] texts)
        {
            var j = Demo.PageJpeg(0);   // 850 x 1100 at 100 dpi = 612 x 792 pt
            using (var o = new MemoryStream()) { Pdf.Write(o, texts.Length, i => new PdfPage { Jpeg = j, Dpi = 100, Text = texts[i] }, Demo.Today); return o.ToArray(); }
        }
        static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol; }

        static void SearchablePdf16()
        {
            var one = OcrOf(850, 1100, 0, new object[] { "Dear", new Rect(100, 200, 50, 20), "Maria", new Rect(160, 200, 60, 20) }, new object[] { "Total:", new Rect(100, 240, 70, 24) });
            var r = new PdfRead(PdfOf(one, null, one));
            Ok(r.Pages.Count == 3 && r.Pages[0].Text == "Dear Maria\nTotal:" && r.Pages[1].Text == "" && r.Pages[2].Text == r.Pages[0].Text, "1.6 PDF: the text comes back out, page by page (a page without text has none); xref, lengths and page count are right");
            var d = r.Pages[0].Words[0]; var m = r.Pages[0].Words[1];
            Ok(Near(d.Start.X, 72, 0.02) && Near(d.End.X, 108, 0.05) && Near(d.Size, 14.4, 0.01) && Near(d.Start.Y, 792 - (220 - 4) * 0.72, 0.02) && Near(m.Start.X, 160 * 0.72, 0.02), "1.6 PDF: each word starts and ends with its box, the letters as high as the line");
            Ok(r.Pages[0].Jpeg.SequenceEqual(Demo.PageJpeg(0)), "1.6 PDF: the picture goes in as it is");
            Ok(PdfOf((OcrPage)null).SequenceEqual(Pdf.FromJpegs(new List<byte[]> { Demo.PageJpeg(0) }, new List<int> { 100 }, Demo.Today)) && !Encoding.ASCII.GetString(PdfOf(OcrOf(850, 1100, 0))).Contains("/Font"), "1.6 PDF: no text = exactly the plain PDF, no font");
            // a crooked page: the words lie on the slant, turned clockwise around the middle of the page
            var sl = new PdfRead(PdfOf(OcrOf(850, 1100, 10, new object[] { "slanted", new Rect(100, 200, 200, 20) }))).Pages[0].Words[0];
            var turn = new RotateTransform(10, 425, 550); var a = turn.Transform(new Point(100, 216)); var b = turn.Transform(new Point(300, 216));
            Ok(Near(sl.Start.X, a.X * 0.72, 0.05) && Near(sl.Start.Y, 792 - a.Y * 0.72, 0.05) && Near(sl.End.X, b.X * 0.72, 0.1) && Near(sl.End.Y, 792 - b.Y * 0.72, 0.1), "1.6 PDF: on a crooked page the text runs along the crooked line");
            // every script copies out right
            var greek = "Ωμέγα"; var cyr = "Привет"; var emoji = "ok\U0001F600"; var arab = "\u0645\u0631\u062D\u0628\u0627"; var arab2 = "\u0639\u0627\u0644\u0645";
            var uni = new PdfRead(PdfOf(OcrOf(850, 1100, 0, new object[] { greek, new Rect(100, 100, 80, 20), cyr, new Rect(200, 100, 90, 20), emoji, new Rect(300, 100, 60, 20), "naïve—€", new Rect(400, 100, 60, 20) },
                new object[] { "日", new Rect(100, 150, 20, 20), "本", new Rect(122, 150, 20, 20), "語", new Rect(144, 150, 20, 20), "PDF", new Rect(170, 150, 40, 20) },
                new object[] { arab, new Rect(300, 200, 100, 20), arab2, new Rect(200, 200, 80, 20) }))).Pages[0];
            Ok(uni.Text == greek + " " + cyr + " " + emoji + " naïve—€\n日本語 PDF\n" + arab + " " + arab2, "1.6 PDF: Greek, Cyrillic, an emoji, Japanese (no spaces between signs) and Arabic copy out as they were read");
            var ar = uni.Words.First(w => w.Text == arab);
            Ok(Near(ar.Start.X, 400 * 0.72, 0.05) && Near(ar.End.X, 300 * 0.72, 0.1), "1.6 PDF: Arabic runs from the right edge of its box to the left");
            var many = string.Concat(Enumerable.Range(0x4E00, 250).Select(c => (char)c));
            Ok(new PdfRead(PdfOf(OcrOf(850, 1100, 0, new object[] { many, new Rect(10, 10, 800, 20) }))).Pages[0].Text == many, "1.6 PDF: 250 different signs (the map comes in blocks of 100)");
            // odd input: half an emoji, control characters, empty boxes, words that overlap
            var odd = new PdfRead(PdfOf(OcrOf(850, 1100, 0, new object[] { "a\uD83Db\u0007", new Rect(10, 10, 30, 10), "", new Rect(50, 10, 10, 10), "gone", new Rect(70, 10, 0, 10), "\uDC00", new Rect(90, 10, 5, 10), "z", new Rect(35, 10, 10, 10) }))).Pages[0];
            Ok(odd.Text == "ab z", "1.6 PDF: broken characters and empty boxes are left out, overlapping words still get their space");
            var ttf = PdfTextFont.EmptyFont(); uint sum = 0; for (int i = 0; i + 3 < ttf.Length; i += 4) sum = unchecked(sum + (uint)(ttf[i] << 24 | ttf[i + 1] << 16 | ttf[i + 2] << 8 | ttf[i + 3]));
            Ok(ttf.Length % 4 == 0 && ttf.Length < 1000 && sum == 0xB1B0AFBA, "1.6 PDF: the empty font is a well-formed TrueType file (" + ttf.Length + " bytes)");
            // Windows' own PDF reader opens it and shows only the picture
            string e1, e2; var with = PdfDoc.FromBytes("a.pdf", PdfOf(one), out e1); var without = PdfDoc.FromBytes("b.pdf", PdfOf((OcrPage)null), out e2);
            Ok(e1 == null && e2 == null && with.Count == 1 && Pixels(with.Render(0, 600)).SequenceEqual(Pixels(without.Render(0, 600))), "1.6 PDF: Windows' PDF reader opens it, and the text can't be seen");
        }
        static int[] Pixels(BitmapSource b) { var f = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); var p = new int[f.PixelWidth * f.PixelHeight]; f.CopyPixels(p, f.PixelWidth * 4, 0); return p; }

        // a "reader" that finds the one dark block in the picture it's given, and says it's a word
        static OcrPage DarkBlock(byte[] g, int w, int h)
        {
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (g[y * w + x] < 110) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            return x1 < 0 ? new OcrPage { W = w, H = h } : OcrOf(w, h, 0, new object[] { "block", new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1) });
        }
        static Pix Block(int w, int h, int x, int y, int bw, int bh)
        {
            var p = new Pix(w, h); for (int i = 0; i < p.P.Length; i++) p.P[i] = 0xFFFFFF;
            for (int j = y; j < y + bh; j++) for (int i = x; i < x + bw; i++) p.P[j * w + i] = 0x202020;
            return p;
        }
        static void LineUp16()
        {
            var folder = Path.Combine(Dir, "Scans16"); bool ok = true; string where = null; int n = 0;
            foreach (var dpi in new[] { 100, 300, 600 })
                foreach (var turn in new[] { 0, 90, 180, 270 })
                    foreach (var crop in new[] { false, true })
                    {
                        var j = Imaging.EncodeJpeg(Block(900, 1200, 300, 420, 260, 60), dpi, 92);
                        var pg = new ScanPage { Jpeg = j, Dpi = dpi, Turn = turn, Crop = crop ? new Rect(0.1, 0.15, 0.75, 0.7) : (Rect?)null };
                        string err; var fake = new FakeOcr { Answer = (k, g, w, h) => DarkBlock(g, w, h) };
                        var f = Scanning.Save(new List<ScanPage> { pg }, folder, "pdf", Demo.Today, new PageReader(fake), null, out err);
                        var p = new PdfRead(File.ReadAllBytes(f[0])).Pages[0]; var px = Imaging.Decode(p.Jpeg); n++;
                        // where the ink is in the picture of the PDF, in points
                        var ink = DarkBlock(px.P.Select(c => (byte)Pix.Lum(c)).ToArray(), px.W, px.H).Lines[0].Words[0].Box; double k1 = p.W / px.W;
                        var w1 = p.Words.Single(); double top = w1.Start.Y + 0.8 * w1.Size, bottom = w1.Start.Y - 0.2 * w1.Size, tol = 2.5 * k1;
                        if (!(Near(w1.Start.X, ink.X * k1, tol) && Near(w1.End.X, ink.Right * k1, tol) && Near(p.H - top, ink.Y * k1, tol) && Near(p.H - bottom, ink.Bottom * k1, tol) && ink.Width > 50)) { ok = false; where = dpi + " dpi, turned " + turn + ", crop " + crop; }
                    }
            Ok(ok && n == 24, "1.6 lines up: the invisible word covers the ink in the picture - 100 / 300 / 600 dpi, turned every way, cropped or not" + (where != null ? " - NOT at " + where : ""));
        }

        static void OcrTrouble16()
        {
            var folder = Path.Combine(Dir, "Scans16b"); string err;
            Func<List<ScanPage>> three = () => Enumerable.Range(0, 3).Select(i => new ScanPage { Jpeg = Demo.PageJpeg(0), Dpi = 100 }).ToList();
            Func<int, byte[], int, int, OcrPage> hello = (k, g, w, h) => OcrOf(w, h, 0, new object[] { "hello" + k, new Rect(10, 10, 80, 20) });
            foreach (var none in new[] { new PageReader(new FakeOcr { Lang = null, Answer = hello }), new PageReader(null) })
            {
                var f = Scanning.Save(three(), folder, "pdf", Demo.Today, none, null, out err);
                Ok(err == null && new PdfRead(File.ReadAllBytes(f[0])).Pages.All(p => p.Text == "") && none.Note.Contains("no OCR language") && none.Note.Contains("without searchable text"), "1.6 OCR: no language installed (or no OCR at all) - the PDF is saved without text and says so");
            }
            var bad = new PageReader(new FakeOcr { Answer = (k, g, w, h) => { if (k == 2) throw new InvalidOperationException("x"); return hello(k, g, w, h); } });
            var fb = Scanning.Save(three(), folder, "pdf", Demo.Today, bad, null, out err); var rb = new PdfRead(File.ReadAllBytes(fb[0]));
            Ok(err == null && rb.Pages[0].Text == "hello1" && rb.Pages[1].Text == "" && rb.Pages[2].Text == "hello3" && bad.Note.Contains("page 2") && bad.Note.Contains("that page is"), "1.6 OCR: one page that can't be read is saved without text, the others have theirs (" + bad.Note + ")");
            var slow = new FakeOcr { Answer = (k, g, w, h) => { throw new TimeoutException(); } }; var sr = new PageReader(slow);
            var fs = Scanning.Save(three(), folder, "pdf", Demo.Today, sr, null, out err);
            Ok(err == null && fs.Count == 1 && slow.Reads == 1 && sr.Note.Contains("couldn't read the text"), "1.6 OCR: when it hangs once it isn't tried on every other page");
            var blank = new PageReader(new FakeOcr()); Scanning.Save(three(), folder, "pdf", Demo.Today, blank, null, out err);
            Ok(blank.Note == "No text was found on the pages.", "1.6 OCR: pages without text say so");
            int w2, h2; PageReader.Gray(Demo.PageJpeg(0), 100, 10000, out w2, out h2); Ok(w2 == 2550 && h2 == 3300, "1.6 OCR: a quick 100 dpi scan is read at 300 dpi size");
            PageReader.Gray(Demo.PageJpeg(0), 600, 10000, out w2, out h2); Ok(w2 == 425 && h2 == 550, "1.6 OCR: 600 dpi is read at half size");
            PageReader.Gray(Demo.PageJpeg(0), 100, 1000, out w2, out h2); Ok(h2 <= 1000 && w2 <= 773, "1.6 OCR: never larger than Windows takes");
        }

        // a page of real letters, and where each word was drawn
        static Pix Letters(List<Tuple<string, Rect>> where)
        {
            const int W = 1240, H = 1754; var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H)); double y = 200;
                foreach (var line in new[] { "Invoice number 4711", "Garden furniture and lemon trees", "Delivered on Monday morning", "Thank you for your order" })
                {
                    double x = 150;
                    foreach (var word in line.Split(' '))
                    {
                        var ft = new FormattedText(word, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Arial"), 34, Brushes.Black, 1.0);
                        dc.DrawText(ft, new Point(x, y)); where.Add(Tuple.Create(word, new Rect(x, y, ft.Width, ft.Height))); x += ft.Width + 14;
                    }
                    y += 110;
                }
            }
            var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32); rt.Render(dv);
            var p = new Pix(W, H); rt.CopyPixels(p.P, W * 4, 0); for (int i = 0; i < p.P.Length; i++) p.P[i] &= 0xFFFFFF; return p;
        }
        static void RealOcr16()
        {
            var real = new RealOcr(); var lang = real.Language;
            if (lang == null || !lang.StartsWith("English")) { Console.WriteLine("     (skipped: Windows' OCR doesn't read English here - " + (lang ?? "none installed") + ")"); return; }
            var where = new List<Tuple<string, Rect>>(); var page = Letters(where); var folder = Path.Combine(Dir, "Scans16c");
            foreach (var kind in new[] { "straight", "scanned sideways and turned", "upside down and turned", "crooked by 3 degrees", "crooked by 3 degrees and straightened" })
            {
                // the scan as it came, and what was done to it
                var sp = new ScanPage { Dpi = 150 }; double slant = 0;
                if (kind.StartsWith("scanned")) { sp.Jpeg = Imaging.EncodeJpeg(ScanEdit.Turn(page, 90), 150, 92); sp.Turn = 270; }
                else if (kind.StartsWith("upside")) { sp.Jpeg = Imaging.EncodeJpeg(ScanEdit.Turn(page, 180), 150, 92); sp.Turn = 180; }
                else if (kind.StartsWith("crooked")) { sp.Jpeg = Imaging.EncodeJpeg(Imaging.Rotate(page, -3), 150, 92); if (kind.EndsWith("straightened")) ScanEdit.Auto(sp, true, false); else slant = 3; }
                else sp.Jpeg = Imaging.EncodeJpeg(page, 150, 92);
                string err; var rd = new PageReader(real); var f = Scanning.Save(new List<ScanPage> { sp }, folder, "pdf", Demo.Today, rd, null, out err);
                var p = new PdfRead(File.ReadAllBytes(f[0])).Pages[0]; int found = 0; double worst = 0; var tr = new RotateTransform(slant, page.W / 2.0, page.H / 2.0);
                foreach (var t in where)
                {
                    var w = p.Words.FirstOrDefault(x => x.Text == t.Item1); if (w == null) continue; found++;
                    // the middle of the word as drawn (turned with the page), against the middle of the invisible one
                    var c = tr.Transform(new Point(t.Item2.X + t.Item2.Width / 2, t.Item2.Y + t.Item2.Height / 2)); double k = p.W / page.W;
                    var up = new Vector(-w.Dy, w.Dx) * 0.3 * w.Size; var mid = new Point((w.Start.X + w.End.X) / 2 + up.X, (w.Start.Y + w.End.Y) / 2 + up.Y);
                    worst = Math.Max(worst, Math.Max(Math.Abs(mid.X - c.X * k), Math.Abs(p.H - mid.Y - c.Y * k)) / k);
                }
                Ok(err == null && found >= where.Count - 1 && worst < 12, "1.6 Windows' OCR, page " + kind + ": " + found + " of " + where.Count + " words, at most " + worst.ToString("0.0", CultureInfo.InvariantCulture) + " px from where they were drawn");
            }
        }

        static void Tidy16()
        {
            // the single pass = turning, straightening and cropping one after the other
            var px = Demo.PagePix(301, 403, 2); bool same = true;
            foreach (var t in new[] { 0, 90, 180, 270 })
            {
                var step = ScanEdit.Turn(px, t); same &= Pixels(ScanEdit.Render(px, t, 0, null, 100)).Select(c => c & 0xFFFFFF).SequenceEqual(step.P);
                var crop = new Rect(0.2, 0.1, 0.5, 0.6); var slow = Imaging.Crop(Imaging.Rotate(step, 2), ScanEdit.ToPixels(crop, step.W, step.H)); var fast = Pixels(ScanEdit.Render(px, t, 2, crop, 100));
                same &= fast.Length == slow.P.Length && !fast.Where((c, i) => Math.Abs((c & 0xFF) - (slow.P[i] & 0xFF)) > 3).Any();
            }
            Ok(same, "1.6 tidy: turning, straightening and cropping in one pass gives the same picture as one after the other");
            var g = new FormatConvertedBitmap(Imaging.Source(px, 100), PixelFormats.Gray8, null, 0); var gj = Imaging.EncodeJpeg(g, 90); int w, h, comps;
            Jpeg.Info(ScanEdit.Final(new ScanPage { Jpeg = gj, Dpi = 100, Turn = 90, Skew = 1 }), out w, out h, out comps); Ok(comps == 1 && w == 403 && h == 301, "1.6 tidy: a greyscale scan stays greyscale");
            // the paper on a dark or grey lid; a dark photo at one edge isn't a lid
            foreach (var lid in new[] { 0x202020, 0xB8B8B8 })
            {
                var p = new Pix(800, 1100); for (int i = 0; i < p.P.Length; i++) p.P[i] = lid;
                for (int y = 0; y < 700; y++) for (int x = 0; x < 500; x++) p.P[y * 800 + x] = y > 200 && y < 240 && x > 60 && x < 400 ? 0x101010 : 0xFAFAFA;
                var b = Imaging.PaperBox(p); Ok(b.HasValue && b.Value.X == 0 && b.Value.Y == 0 && Near(b.Value.Width, 500, 3) && Near(b.Value.Height, 700, 3), "1.6 crop to the paper: a small page in the corner of a " + (lid == 0x202020 ? "dark" : "grey") + " lid");
            }
            var photo = Block(800, 1100, 0, 700, 800, 400); Ok(Imaging.PaperBox(photo) == null, "1.6 crop to the paper: a page with a dark picture along the bottom isn't cut there");
            Ok(Imaging.PaperBox(Demo.PagePix(850, 1100, 0)) == null, "1.6 crop to the paper: white lid, white paper - it goes by what's on the page");
            // found on the turned page, kept with it, the scan itself untouched
            var j = Imaging.EncodeJpeg(ScanEdit.Turn(Demo.PagePix(850, 1100, 2.5), 90), 100, 90); var pg = new ScanPage { Jpeg = j, Dpi = 100, Turn = 270 };
            ScanEdit.Auto(pg, true, true); Ok(Near(pg.Skew, 2.5, 0.4) && pg.Crop.HasValue && ReferenceEquals(pg.Jpeg, j), "1.6 straighten: works on a page that was scanned sideways, and never changes the scan");
            Ok(Math.Abs(Imaging.Skew(Imaging.Decode(ScanEdit.Final(pg)))) <= 0.3, "1.6 straighten: the saved page is level");
            bool sideOk = true; foreach (var deg in new[] { -2.0, 0, 1.5 }) foreach (var t in new[] { 0, 90, 180, 270 }) { var sp = new ScanPage { Jpeg = Imaging.EncodeJpeg(ScanEdit.Turn(Demo.PagePix(850, 1100, deg), t), 100, 90) }; ScanEdit.Auto(sp, true, false); if (!Near(sp.Skew, deg, 0.4)) sideOk = false; }
            Ok(sideOk, "1.6 straighten: a page still lying on its side or upside down gets the same angle - and a straight one none");
        }

        static PageStore NewStore(string name) { return new PageStore(Path.Combine(Dir, name)); }
        static int Files(PageStore s, string what) { return Directory.Exists(s.Dir) ? Directory.GetFiles(s.Dir, what).Length : 0; }
        static void Store16()
        {
            var s = NewStore("pages-a"); var j = Demo.PageJpeg(0); var j2 = Demo.PageJpeg(1); var list = Path.Combine(s.Dir, "pages.json");
            var a = new ScanPage { Jpeg = j, Dpi = 600, Turn = 90, Skew = -1.25, Crop = new Rect(0.1, 0.2, 0.5, 0.6) }; var b = new ScanPage { Jpeg = j2, Dpi = 150 };
            a.Keep(s); b.Keep(s); s.Remember(new List<ScanPage> { b, a });
            Ok(a.File != null && Files(s, "page-*.jpg") == 2 && a.Jpeg.SequenceEqual(j) && !ReferenceEquals(a.Jpeg, a.Jpeg), "1.6 pages: kept as files, exactly as scanned, not in memory");
            var r = NewStore("pages-a").Restore();
            Ok(r.Count == 2 && r[0].Jpeg.SequenceEqual(j2) && r[0].Dpi == 150 && r[1].Dpi == 600 && r[1].Turn == 90 && r[1].Skew == -1.25 && r[1].Crop.Value == a.Crop.Value, "1.6 pages: back after a restart - order, dpi, turned, straightened, cropped");
            // a page written just before a crash, one removed whose file stayed, a broken list, a list with nonsense in it
            var late = new ScanPage { Jpeg = j, Dpi = 300 }; late.Keep(s); File.SetLastWriteTimeUtc(Path.Combine(s.Dir, late.File), DateTime.UtcNow.AddSeconds(5));
            var gone = new ScanPage { Jpeg = j, Dpi = 300 }; gone.Keep(s); File.SetLastWriteTimeUtc(Path.Combine(s.Dir, gone.File), DateTime.UtcNow.AddHours(-1));
            r = s.Restore(); Ok(r.Count == 3 && r[2].File == late.File && !File.Exists(Path.Combine(s.Dir, gone.File)), "1.6 pages: one that came just before a crash is kept, one that was removed doesn't come back");
            File.WriteAllText(list, "{ not json"); r = s.Restore();
            Ok(r.Count == 3 && r[0].Dpi == 600, "1.6 pages: a broken list = every page there is, in the order scanned, with its dpi");
            var outside = Path.Combine(Dir, "page-outside.jpg"); File.WriteAllBytes(outside, j); File.WriteAllText(Path.Combine(s.Dir, "page-broken.jpg"), "not a picture");
            var up = ".." + Path.DirectorySeparatorChar + "page-outside.jpg";
            File.WriteAllText(list, "{\"Pages\":[{\"File\":\"" + up.Replace("\\", "\\\\") + "\",\"Dpi\":300},null,{\"File\":\"page-broken.jpg\"},{\"File\":\"page-missing.jpg\"},{\"File\":\"" + a.File + "\",\"Dpi\":-4,\"Turn\":77,\"Skew\":500,\"Crop\":[5,5]}]}");
            File.SetLastWriteTimeUtc(list, DateTime.UtcNow.AddHours(1));
            r = s.Restore(); Ok(r.Count == 1 && r[0].Dpi == 600 && r[0].Turn == 0 && r[0].Skew == 0 && !r[0].Crop.HasValue && File.Exists(outside), "1.6 pages: a list with nonsense in it - only real pages of this folder, with sane values");
            s.Delete(up); Ok(File.Exists(outside), "1.6 pages: never deletes outside its folder");
            // the disk says no: the page stays in memory
            File.WriteAllText(Path.Combine(Dir, "a-file"), "x"); var no = NewStore("a-file"); var m = new ScanPage { Jpeg = j }; m.Keep(no); no.Remember(new List<ScanPage> { m });
            Ok(m.File == null && m.Jpeg == j && no.Restore().Count == 0, "1.6 pages: when the disk refuses, the page stays in memory");
        }

        // DemoNet with one answer changed
        class OddNet : INet
        {
            public DemoNet Demo = new DemoNet { FeederCaps = true }; public Func<string, string, HttpResult> Odd;
            public HttpResult Send(string method, string url, string contentType, byte[] body, int timeoutMs) { var o = Odd == null ? null : Odd(method, url); return o ?? Demo.Send(method, url, contentType, body, timeoutMs); }
            public string Download(string url, string file) { return "no"; }
        }
        static Controller Scans16(string store, out OddNet net)
        {
            var c = Demo.Make(true); net = new OddNet(); c.W.Net = net; c.Store = NewStore(store); c.S.ScanFolder = Path.Combine(Dir, "Saved-" + store);
            c.Apply(c.Read()); c.LoadScanners(); return c;
        }
        static void Document16()
        {
            Ask.Answer = a => { throw new InvalidOperationException("asked: " + a.Title); };   // nothing here asks unless said
            OddNet net; var c = Scans16("doc", out net); var s = c.Store;
            c.StartScan(); net.Demo.PageJpeg = Demo.PageJpeg(-1); c.StartScan(); c.StartScan();
            Ok(c.Scan.Pages.Count == 3 && Files(s, "page-*.jpg") == 3 && c.Scan.Pages.All(p => p.File != null && p.Thumb != null) && Files(s, "pages.json") == 1, "1.6 document: three pages, each in the page folder");
            // scan one page again
            var first = c.Scan.Pages[0]; c.TurnPage(0, 1); net.Demo.PageJpeg = Demo.PageJpeg(3); c.S.ScanSource = "feeder"; c.StartScan(0);
            Ok(c.Scan.Pages.Count == 3 && c.Scan.Pages[0] != first && c.Scan.Pages[0].Turn == 90 && c.Scan.Pages[0].Jpeg.SequenceEqual(Demo.PageJpeg(3)) && c.Scan.Message.StartsWith("Page 1 was scanned again"), "1.6 scan again: the new scan takes the page's place and is turned the same way (from the glass, even with the feeder chosen)");
            c.PutBack(); Ok(c.Scan.Pages[0] == first && c.Scan.Pages.Count == 3 && c.Scan.Undo == null && Files(s, "page-*.jpg") == 3, "1.6 scan again: Put it back brings the old scan back");
            net.Odd = (m, u) => m == "POST" && u.EndsWith("/ScanJobs") ? new HttpResult { Status = 503 } : null; c.StartScan(1);
            Ok(c.Scan.Pages.Count == 3 && c.Scan.Message.Contains("busy") && c.Scan.Message.Contains("Page 2 is still the scan you had") && !c.Busy && c.Scan.Undo == null, "1.6 scan again: when it fails the old scan stays, and it says so");
            Ok(c.StartScan(7) != null && !c.Busy, "1.6 scan again: a page that isn't there");
            // the feeder jams on the third page: the first two are kept
            int docs = 0; net.Odd = (m, u) => u.EndsWith("/NextDocument") && ++docs == 3 ? new HttpResult { Status = 500 } : null; net.Demo.FeederPages = 5; c.StartScan();
            Ok(c.Scan.Pages.Count == 5 && c.Scan.Message.Contains("2 pages came from the feeder, then it stopped") && c.Scan.Message.Contains("500"), "1.6 feeder: it stops at page 3 - the first two are kept, and it says pages are missing");
            net.Demo = new DemoNet { FeederCaps = true };
            net.Odd = (m, u) => { if (u.EndsWith("/NextDocument")) throw new IOException("cable"); return null; }; c.S.ScanSource = "glass"; c.StartScan();
            Ok(c.Scan.Pages.Count == 5 && !c.Busy && !c.Scan.Scanning && c.Scan.Message.Contains("cable"), "1.6 scan: something unexpected ends the scan with a message, the pages before it stay");
            net.Odd = (m, u) => u.EndsWith("/NextDocument") ? new HttpResult { Status = 200, Body = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9, 0, 0 } } : null; c.S.ScanStraighten = c.S.ScanCrop = true; c.StartScan();
            Ok(c.Scan.Pages.Count == 6 && !c.Busy, "1.6 scan: a broken picture doesn't stop anything");
            // saving with a broken page: nothing is written, nothing is lost; without it, it works
            foreach (var fmt in new[] { "pdf", "png", "jpg" })
            {
                c.S.ScanFormat = fmt; if (fmt == "jpg") c.Scan.Pages[5].Turn = 90;   // a JPG goes out as it came unless it has to be turned
                var e = c.SaveScan();
                Ok(e != null && e.Contains("page 6") && e.Contains("still here") && c.Scan.Message == e && !c.Busy && c.Scan.Pages.Count == 6 && Files(s, "page-*.jpg") == 6 && Directory.GetFiles(c.S.ScanFolder).Length == 0, "1.6 save " + fmt + ": page 6 can't be used - it says which, writes nothing, keeps every page");
            }
            c.RemovePage(5); Ok(c.Scan.Pages.Count == 5 && c.Scan.Undo != null && c.Scan.Undo.At == 5 && Files(s, "page-*.jpg") == 6, "1.6 remove: the page can still be put back");
            c.RemovePage(4); Ok(Files(s, "page-*.jpg") == 5, "1.6 remove: only the last one removed is kept for that");
            c.PutBack(); Ok(c.Scan.Pages.Count == 5 && c.Scan.Message == "Page 5 is back.", "1.6 remove: Put it back");
            // coming back after a crash
            var c2 = Demo.Make(true); c2.Store = new PageStore(s.Dir); c2.RestorePages();
            Ok(c2.Scan.Pages.Count == 5 && c2.Scan.Pages[0].Turn == 90 && c2.Scan.Pages.All(p => p.Thumb != null) && c2.Message.Contains("5 pages from last time weren't saved yet"), "1.6 restart: the unsaved pages are back, with a word about it");
            var quiet = Demo.Make(true); quiet.Store = NewStore("nothing"); quiet.RestorePages(); Ok(quiet.Scan.Pages.Count == 0 && quiet.Message == null && !Directory.Exists(quiet.Store.Dir), "1.6 restart: nothing left = nothing said, no folder made");
            // save as a searchable PDF: the page files go
            c.S.ScanFormat = "pdf"; c.S.ScanSearchable = true; ((FakeOcr)c.W.Ocr).Answer = (k, g, w, h) => OcrOf(w, h, 0, new object[] { "page" + k, new Rect(50, 50, 200, 40) });
            var err = c.SaveScan(); var saved = c.Scan.Saved; var pdf = new PdfRead(File.ReadAllBytes(saved[0]));
            Ok(err == null && saved.Count == 1 && pdf.Pages.Count == 5 && pdf.Pages.Select(p => p.Text).SequenceEqual(new[] { "page1", "page2", "page3", "page4", "page5" }) && c.Scan.Message.Contains("search it") && pdf.Pages[0].W > pdf.Pages[0].H, "1.6 save: one searchable PDF with every page in order");
            Ok(c.Scan.Pages.Count == 0 && c.Scan.Undo == null && Directory.GetFiles(s.Dir).Length == 0 && Directory.GetFiles(c.S.ScanFolder).Length == 1, "1.6 save: the page files are deleted, no half-written file is left");
            // separate pictures, and start over
            net.Odd = null; c.S.ScanStraighten = c.S.ScanCrop = false; c.StartScan(); c.StartScan(); c.S.ScanFormat = "jpg"; int reads = ((FakeOcr)c.W.Ocr).Reads;
            Ok(c.SaveScan() == null && c.Scan.Saved.Count == 2 && c.Scan.Saved.All(f => f.EndsWith(".jpg")) && ((FakeOcr)c.W.Ocr).Reads == reads && c.Scan.Pages.Count == 0, "1.6 save: separate pictures (no text is read for those)");
            c.StartScan(); int asked = 0; Ask.Answer = a => { asked++; return asked > 1; };
            c.ClearPages(); bool kept = c.Scan.Pages.Count == 1 && Files(s, "page-*.jpg") == 1; c.ClearPages();
            Ok(asked == 2 && kept && c.Scan.Pages.Count == 0 && Directory.GetFiles(s.Dir).Length == 0, "1.6 start over: asks first; then the files go too");
            c.StartScan(); c.Scan.Saving = true; c.RemovePage(0); c.TurnPage(0, 1); c.ClearPages(); c.SetStraighten(0, true); c.OpenEditor(0);
            Ok(c.Scan.Pages.Count == 1 && c.Scan.Pages[0].Turn == 0 && c.EditPage == -1 && asked == 2, "1.6 save: pages can't be changed while they're being saved"); c.Scan.Saving = false;
            // straighten per page
            net.Demo.PageJpeg = Demo.PageJpeg(2.5); c.StartScan(); c.SetStraighten(1, true); double sk = c.Scan.Pages[1].Skew; c.SetStraighten(1, false);
            Ok(Near(sk, 2.5, 0.4) && c.Scan.Pages[1].Skew == 0, "1.6 straighten: a choice for each page, on and off again");
            net.Demo.PageJpeg = Demo.PageJpeg(0); c.StartScan(); c.SetStraighten(2, true); Ok(c.Scan.Pages[2].Skew == 0 && c.Scan.Message.Contains("already straight"), "1.6 straighten: a straight page says so");
            Ask.Answer = null;
        }

        static void Quit16()
        {
            foreach (var how in new[] { "go back", "drop", "sign out", "update" })
            {
                OddNet net; var c = Scans16("quit-" + how.Replace(' ', '-'), out net); c.StartScan(); int shut = 0, asked = 0; c.ShutdownApp = () => shut++; AskSpec spec = null; var h = how;
                Ask.Answer = a => { asked++; spec = a; return h == "drop"; };
                if (how == "sign out") c.SessionEnding = true;
                if (how == "update") c.Quit(); else c.QuitAsking();
                int left = Files(c.Store, "page-*.jpg");
                if (how == "go back") Ok(asked == 1 && spec.Tone == AskTone.Danger && spec.Text.Contains("1 page") && shut == 0 && left == 1 && c.Scan.Pages.Count == 1, "1.6 quit: unsaved pages are asked about; Go back keeps them");
                if (how == "drop") Ok(asked == 1 && shut == 1 && left == 0, "1.6 quit: Drop them and quit deletes their files");
                if (how == "sign out" || how == "update") Ok(asked == 0 && shut == 1 && left == 1, "1.6 quit for " + how + ": no question, the pages stay for the next start");
            }
            Ask.Answer = null; Family.Stopping = false;
        }

        static void Ui16()
        {
            var old = PrinterSettings.Fix(new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<PrinterSettings>("{\"ScanFormat\":\"pdf\",\"ScanCrop\":true}"));
            Ok(!old.ScanSearchable && old.ScanCrop && !new PrinterSettings().ScanStraighten && !new PrinterSettings().ScanCrop, "1.6 settings: an older file loads; searchable PDF, straighten and crop are off unless chosen");
            Ask.Answer = a => false;
            foreach (var light in new[] { false, true })
            {
                Look.IsLight = light; Program.LoadTheme(Application.Current);
                OddNet net; var c = Scans16("ui-" + light, out net); var w = new MainWindow(c); c.Win = w; w.Go("scan"); c.StartScan(); c.StartScan(); w.Go("scan");
                var names = new List<string>(); Walk(w.Content as DependencyObject, names);
                Ok(names.Any(n => n.StartsWith("Scan again (page 2)")), "1.6 scan page: Scan again on every page, named for screen readers");
                Press16(Toggles(w).OfType<SwitchBox>().First(b => ((TextBlock)b.Content).Text == "Searchable PDF"));
                Ok(c.S.ScanSearchable && Texts(w).Any(t => t != null && t.Contains("Windows reads the text on this PC (English")), "1.6 scan page: the Searchable PDF switch, with the language Windows reads");
                c.Scan.OcrLanguage = null; w.Rebuild(); Ok(Texts(w).Any(t => t != null && t.Contains("no OCR language installed")), "1.6 scan page: says beforehand when Windows can't read text");
                c.S.ScanFormat = "jpg"; w.Rebuild(); Ok(!Texts(w).Contains("Searchable PDF"), "1.6 scan page: only for PDFs"); c.S.ScanFormat = "pdf";
                c.RemovePage(0); w.Rebuild(); Ok(Buttons16(w).Any(b => (b.Content as string) == "Put it back"), "1.6 scan page: Put it back after removing a page");
                c.OpenEditor(0); w.Rebuild();
                Press16(Toggles(w).OfType<SwitchBox>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Straighten this page"));
                w.Rebuild(); Ok(c.Scan.Pages[0].Skew != 0 && Texts(w).Any(t => t != null && t.StartsWith("Straighten (2")), "1.6 editor: the Straighten switch, with how much");
                w.ClosingForQuit = true; w.Close();
            }
            Look.IsLight = false; Program.LoadTheme(Application.Current); Ask.Answer = null;
            // 1.7: every page has an icon in the bar on the left (Fix too), and they all show at the smallest window; the counts
            {
                OddNet net; var c = Scans16("ui-rail", out net); var w = new MainWindow(c); c.Win = w; c.StartFix(Demo.Brother); w.Go("scan"); c.StartScan(); c.StartScan(); w.Go("scan");
                var bar = w.RailButtons().ToList(); double last = 0, room = 0;
                Ok(bar.Select(b => (string)b.Content).SequenceEqual(new[] { "Printers", "Ink and paper", "Queue", "Scan", "Print", "Fix", "Settings" }) && bar.All(b => b.Icon != null && (b.ToolTip as string ?? "").StartsWith((string)b.Content) && System.Windows.Automation.AutomationProperties.GetName(b) == (string)b.Content), "1.7 rail: an icon, a tooltip and a name for every page");
                Ok(bar.Single(b => b.IsChecked == true).Content.Equals("Scan") && bar[3].Badge == "2" && bar[6].Badge == "", "1.7 rail: the open page is selected; Scan shows the 2 unsaved pages");
                Snap.Save(w, Path.Combine(Dir, "rail17.png"), w.MinWidth, w.MinHeight - 40, v =>
                {
                    var rail = (Rail)((DockPanel)((Border)v).Child).Children[0]; rail.Fit(); rail.UpdateLayout();
                    var p = rail.Pages.Children.OfType<RailButton>().Last(); last = p.TranslatePoint(new Point(0, p.ActualHeight), rail).Y; room = rail.End.TranslatePoint(new Point(0, 0), rail).Y;
                });
                Ok(last > 200 && last <= room, "1.7 rail: all pages fit at the smallest window (" + Math.Round(last) + " of " + Math.Round(room) + ")");
                w.ClosingForQuit = true; w.Close();
            }
            foreach (var l in new[] { "Scan again", "Put it back", "Go back", "Drop them and quit", "Saving..." }) if (!Icons.Has(Icons.ForLabel(l))) Ok(false, "icon for \"" + l + "\"");
        }
        static void Press16(SwitchBox b) { ((System.Windows.Automation.Provider.IToggleProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(b)).Toggle(); }
        static List<Button> Buttons16(DependencyObject d) { var l = new List<Button>(); foreach (var o in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) { if (o is Button) l.Add((Button)o); l.AddRange(Buttons16(o)); } return l; }
    }
}
