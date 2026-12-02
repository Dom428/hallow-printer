// Hallow Printer - small image work for scans, on plain pixel arrays (no libraries): straighten (find the skew of the text lines,
// -6..6 degrees, and turn the page back), crop to the page's content (the scanner lid is white, so everything that isn't paper-
// white near the edges goes), and JPEG / PNG out. Both are optional (Scan > Straighten / Crop to the page) and keep the original
// when they aren't sure.
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter
{
    public class Pix
    {
        public int W, H; public int[] P;   // 0x00RRGGBB per pixel
        public Pix(int w, int h) { W = w; H = h; P = new int[w * h]; }
        public static int Lum(int c) { return (((c >> 16) & 0xFF) * 299 + ((c >> 8) & 0xFF) * 587 + (c & 0xFF) * 114) / 1000; }
    }

    public static class Imaging
    {
        public static Pix Decode(byte[] img)
        {
            using (var ms = new MemoryStream(img))
            {
                var d = BitmapDecoder.Create(ms, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource f = d.Frames[0];
                if (f.Format != PixelFormats.Bgr32) f = new FormatConvertedBitmap(f, PixelFormats.Bgr32, null, 0);
                var p = new Pix(f.PixelWidth, f.PixelHeight);
                f.CopyPixels(p.P, p.W * 4, 0);
                for (int i = 0; i < p.P.Length; i++) p.P[i] &= 0xFFFFFF;
                return p;
            }
        }
        public static BitmapSource Source(Pix p, int dpi)
        {
            var b = BitmapSource.Create(p.W, p.H, dpi, dpi, PixelFormats.Bgr32, null, p.P, p.W * 4); b.Freeze(); return b;
        }
        public static byte[] EncodeJpeg(Pix p, int dpi, int quality)
        {
            var e = new JpegBitmapEncoder { QualityLevel = Math.Max(30, Math.Min(100, quality)) }; e.Frames.Add(BitmapFrame.Create(Source(p, dpi)));
            using (var ms = new MemoryStream()) { e.Save(ms); return ms.ToArray(); }
        }
        public static byte[] EncodePng(Pix p, int dpi)
        {
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(Source(p, dpi)));
            using (var ms = new MemoryStream()) { e.Save(ms); return ms.ToArray(); }
        }
        // a small copy for the preview (longest side <= max)
        public static BitmapSource Thumb(byte[] jpeg, int max)
        {
            using (var ms = new MemoryStream(jpeg))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.DecodePixelWidth = max; bi.EndInit(); bi.Freeze(); return bi;
            }
        }

        // ---------------------------------------------------------------- crop to the content
        // the box around everything that isn't paper-white, plus a small margin; null = nothing to crop (blank, or content to the edges)
        public static Int32Rect? ContentBox(Pix p)
        {
            int step = Math.Max(1, Math.Min(p.W, p.H) / 600);
            int x0 = p.W, y0 = p.H, x1 = -1, y1 = -1;
            int minRun = Math.Max(2, p.W / step / 200);   // a row / column needs a few dark pixels, not one speck of dust
            for (int y = 0; y < p.H; y += step)
            {
                int n = 0, first = -1, last = -1;
                for (int x = 0; x < p.W; x += step) if (Pix.Lum(p.P[y * p.W + x]) < 200) { n++; if (first < 0) first = x; last = x; }
                if (n < minRun) continue;
                if (y < y0) y0 = y; if (y > y1) y1 = y; if (first < x0) x0 = first; if (last > x1) x1 = last;
            }
            if (x1 < 0) return null;
            int m = Math.Max(4, Math.Min(p.W, p.H) / 20);   // a page's own margin, roughly
            x0 = Math.Max(0, x0 - m); y0 = Math.Max(0, y0 - m); x1 = Math.Min(p.W - 1, x1 + m + step); y1 = Math.Min(p.H - 1, y1 + m + step);
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            if (w * (long)h > 0.95 * p.W * p.H) return null;   // already the page
            if (w < p.W / 20 || h < p.H / 20) return null;      // a speck - better keep everything
            return new Int32Rect(x0, y0, w, h);
        }
        public static Pix Crop(Pix p, Int32Rect r)
        {
            var o = new Pix(r.Width, r.Height);
            for (int y = 0; y < r.Height; y++) Array.Copy(p.P, (r.Y + y) * p.W + r.X, o.P, y * r.Width, r.Width);
            return o;
        }

        // ---------------------------------------------------------------- straighten
        // the angle (degrees, counter-clockwise positive) that makes the text lines level: the one whose row profile is sharpest
        public static double Skew(Pix p)
        {
            int step = Math.Max(1, p.W / 500);
            var xs = new System.Collections.Generic.List<int>(); var ys = new System.Collections.Generic.List<int>();
            for (int y = 0; y < p.H; y += step) for (int x = 0; x < p.W; x += step) if (Pix.Lum(p.P[y * p.W + x]) < 140) { xs.Add(x / step); ys.Add(y / step); }
            if (xs.Count < 200 || xs.Count > p.W / step * (p.H / step) / 2) return 0;   // nearly blank, or a photo
            int hgt = p.H / step + p.W / step + 4;
            Func<double, double> score = deg =>
            {
                var a = deg * Math.PI / 180; double s = Math.Sin(a), c = Math.Cos(a);
                var bins = new int[hgt * 2]; double sum = 0;
                for (int i = 0; i < xs.Count; i++) { int r = (int)Math.Round(ys[i] * c - xs[i] * s) + hgt; if (r >= 0 && r < bins.Length) bins[r]++; }
                foreach (var b in bins) sum += (double)b * b;
                return sum;
            };
            double best = 0, bestScore = score(0);
            for (double d = -6; d <= 6.0001; d += 0.25) { var sc = score(d); if (sc > bestScore * 1.0005) { bestScore = sc; best = d; } }
            for (double d = best - 0.2; d <= best + 0.2001; d += 0.05) { var sc = score(d); if (sc > bestScore) { bestScore = sc; best = d; } }
            return Math.Abs(best) < 0.3 ? 0 : Math.Round(best, 2);
        }
        // turns the picture by -deg around its centre (same size; the corners that come in are white)
        public static Pix Rotate(Pix p, double deg)
        {
            var o = new Pix(p.W, p.H);
            var a = deg * Math.PI / 180; double s = Math.Sin(a), c = Math.Cos(a), cx = p.W / 2.0, cy = p.H / 2.0;
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    // where this output pixel comes from in the original
                    double dx = x - cx, dy = y - cy;
                    double sx = dx * c - dy * s + cx, sy = dx * s + dy * c + cy;
                    int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
                    if (ix < 0 || iy < 0 || ix + 1 >= p.W || iy + 1 >= p.H) { o.P[y * p.W + x] = 0xFFFFFF; continue; }
                    double fx = sx - ix, fy = sy - iy;
                    int c00 = p.P[iy * p.W + ix], c10 = p.P[iy * p.W + ix + 1], c01 = p.P[(iy + 1) * p.W + ix], c11 = p.P[(iy + 1) * p.W + ix + 1];
                    int px = 0;
                    for (int sh = 0; sh <= 16; sh += 8)
                    {
                        double v = ((c00 >> sh) & 0xFF) * (1 - fx) * (1 - fy) + ((c10 >> sh) & 0xFF) * fx * (1 - fy) + ((c01 >> sh) & 0xFF) * (1 - fx) * fy + ((c11 >> sh) & 0xFF) * fx * fy;
                        px |= ((int)Math.Round(v) & 0xFF) << sh;
                    }
                    o.P[y * p.W + x] = px;
                }
            return o;
        }

        // straighten and / or crop one scanned page; returns the JPEG to keep (the original when nothing changed)
        public static byte[] Tidy(byte[] jpeg, int dpi, bool straighten, bool crop, out string note)
        {
            note = null;
            if (!straighten && !crop) return jpeg;
            Pix p; try { p = Decode(jpeg); } catch { note = "the page couldn't be read for tidying - kept as scanned"; return jpeg; }
            bool changed = false;
            if (straighten)
            {
                var d = Skew(p);
                if (d != 0) { p = Rotate(p, d); changed = true; note = "straightened " + Math.Abs(d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "°"; }
            }
            if (crop)
            {
                var r = ContentBox(p);
                if (r.HasValue) { p = Crop(p, r.Value); changed = true; note = (note == null ? "" : note + ", ") + "cropped"; }
            }
            return changed ? EncodeJpeg(p, dpi, 90) : jpeg;
        }
    }
}
