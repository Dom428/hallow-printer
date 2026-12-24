// Hallow Printer 1.6 - one scanned page as it will be saved: turned, straightened and cropped in a single pass over the scan, so a
// 600 dpi colour page is in memory once as scanned and once as the result, never more. The scan itself is never changed. Also the
// automatic part: how crooked the page is and where the paper is - worked out on a smaller copy.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter
{
    public static partial class ScanEdit
    {
        const int SmallSide = 1800;   // enough for finding the angle and the paper
        public static bool Edited(ScanPage p) { return Norm(p.Turn) != 0 || p.Skew != 0 || p.Crop.HasValue; }

        // turn (quarters, clockwise), then straighten (skew degrees, the corners that come in are white), then the crop box
        public static BitmapSource Render(Pix s, int turn, double skew, Rect? crop, int dpi)
        {
            int t = Norm(turn), tw = t == 90 || t == 270 ? s.H : s.W, th = t == 90 || t == 270 ? s.W : s.H;
            var r = crop.HasValue ? ToPixels(crop.Value, tw, th) : new Int32Rect(0, 0, tw, th);
            // the pixel (x, y) of the turned page is s.P[at + x * ax + y * ay]
            int at = t == 90 ? (s.H - 1) * s.W : t == 180 ? s.H * s.W - 1 : t == 270 ? s.W - 1 : 0;
            int ax = t == 90 ? -s.W : t == 180 ? -1 : t == 270 ? s.W : 1, ay = t == 90 ? 1 : t == 180 ? -s.W : t == 270 ? -1 : s.W;
            double a = skew * Math.PI / 180, sin = Math.Sin(a), cos = Math.Cos(a), cx = tw / 2.0, cy = th / 2.0;
            int bytes = s.Gray ? 1 : 3, stride = (r.Width * bytes + 3) / 4 * 4; var P = s.P;
            var wb = new WriteableBitmap(r.Width, r.Height, dpi, dpi, s.Gray ? PixelFormats.Gray8 : PixelFormats.Bgr24, null);
            const int Strip = 64; var buf = new byte[stride * Strip];
            for (int y0 = 0; y0 < r.Height; y0 += Strip)
            {
                int rows = Math.Min(Strip, r.Height - y0), first = y0;
                Parallel.For(0, rows, i =>
                {
                    int y = r.Y + first + i, o = i * stride;
                    for (int x = r.X; x < r.X + r.Width; x++, o += bytes)
                    {
                        int c;
                        if (skew == 0) c = P[at + x * ax + y * ay];
                        else
                        {
                            double dx = x - cx, dy = y - cy, sx = dx * cos - dy * sin + cx, sy = dx * sin + dy * cos + cy;
                            int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
                            if (ix < 0 || iy < 0 || ix + 1 >= tw || iy + 1 >= th) c = 0xFFFFFF;
                            else
                            {
                                int fx = (int)((sx - ix) * 256), fy = (int)((sy - iy) * 256), j = at + ix * ax + iy * ay;
                                c = Mix(P[j], P[j + ax], P[j + ay], P[j + ax + ay], fx, fy);
                            }
                        }
                        buf[o] = (byte)c; if (bytes == 3) { buf[o + 1] = (byte)(c >> 8); buf[o + 2] = (byte)(c >> 16); }
                    }
                });
                wb.WritePixels(new Int32Rect(0, y0, r.Width, rows), buf, stride, 0);
            }
            wb.Freeze(); return wb;
        }
        static int Mix(int a, int b, int c, int d, int fx, int fy)
        {
            int wa = (256 - fx) * (256 - fy), wb = fx * (256 - fy), wc = (256 - fx) * fy, wd = fx * fy, o = 0;
            for (int sh = 0; sh <= 16; sh += 8) o |= ((((a >> sh) & 0xFF) * wa + ((b >> sh) & 0xFF) * wb + ((c >> sh) & 0xFF) * wc + ((d >> sh) & 0xFF) * wd + 32768) >> 16) << sh;
            return o;
        }
        // the whole page at full size, as saved
        public static BitmapSource Picture(ScanPage p)
        {
            var b = Render(Imaging.Decode(p.Jpeg), p.Turn, p.Skew, p.Crop, p.Dpi);
            Imaging.LetGo(p.Jpeg); return b;   // the decoded scan, before the result is packed again
        }
        // a small picture of the page as it will be saved (crop = false: for the editor, where the crop shows as a box)
        public static BitmapSource Preview(ScanPage p, int max, bool crop)
        {
            var px = Imaging.DecodeSmall(p.Jpeg, max); return Render(px, p.Turn, p.Skew, crop ? p.Crop : null, 96);
        }

        // finds how crooked the page is (0 = straight, or nothing to go by) and, when asked, where the paper is; both kept with the page
        public static void Auto(ScanPage p, bool straighten, bool crop)
        {
            if (!straighten && !crop) return;
            var px = Turn(Imaging.DecodeSmall(p.Jpeg, SmallSide), p.Turn);
            if (straighten)
            {
                // a page scanned on its side has its lines running down: go by whichever way they stand out more (the angle is the same)
                double level, side, s1 = Imaging.Skew(px, out level), s2 = Imaging.Skew(Turn(px, 90), out side);
                p.Skew = side > level ? s2 : s1;
            }
            if (crop)
            {
                if (p.Skew != 0) px = Imaging.Rotate(px, p.Skew);
                var b = Imaging.PaperBox(px) ?? Imaging.ContentBox(px);
                p.Crop = b.HasValue ? Clamp(new Rect(b.Value.X / (double)px.W, b.Value.Y / (double)px.H, b.Value.Width / (double)px.W, b.Value.Height / (double)px.H)) : (Rect?)null;
            }
        }
        // "straightened 1.5°, turned 90°, cropped", or null
        public static string Words(ScanPage p)
        {
            var l = new System.Collections.Generic.List<string>();
            if (Norm(p.Turn) != 0) l.Add("turned " + Norm(p.Turn) + "°");
            if (p.Skew != 0) l.Add("straightened " + Math.Abs(p.Skew).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "°");
            if (p.Crop.HasValue) l.Add("cropped");
            return l.Count == 0 ? null : string.Join(", ", l);
        }
    }

    public static partial class Imaging
    {
        // the picture with its longer side at most `max` (never larger than it is)
        public static Pix DecodeSmall(byte[] jpeg, int max)
        {
            int w, h, c; if (!Jpeg.Info(jpeg, out w, out h, out c) || Math.Max(w, h) <= max) return Decode(jpeg);
            using (var ms = new MemoryStream(jpeg, false))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bi.StreamSource = ms;
                if (w >= h) bi.DecodePixelWidth = max; else bi.DecodePixelHeight = max;
                bi.EndInit(); return FromSource(bi);
            }
        }
        // the pixels of a big page are 100 MB and more, and .NET would let several pages of them pile up: hand them back now
        public static void LetGo(byte[] jpeg)
        {
            int w, h, c; if (!Jpeg.Info(jpeg, out w, out h, out c) || w * (long)h < 8000000) return;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
        static Pix FromSource(BitmapSource f)
        {
            bool gray = f.Format == PixelFormats.Gray8;
            if (f.Format != PixelFormats.Bgr32) f = new FormatConvertedBitmap(f, PixelFormats.Bgr32, null, 0);
            var p = new Pix(f.PixelWidth, f.PixelHeight) { Gray = gray };
            f.CopyPixels(p.P, p.W * 4, 0);
            for (int i = 0; i < p.P.Length; i++) p.P[i] &= 0xFFFFFF;
            return p;
        }
        public static byte[] EncodeJpeg(BitmapSource s, int quality)
        {
            var e = new JpegBitmapEncoder { QualityLevel = quality }; e.Frames.Add(BitmapFrame.Create(s));
            using (var ms = new MemoryStream()) { e.Save(ms); return ms.ToArray(); }
        }

        // where the paper lies when the scanner's lid is dark or grey: at least two sides of the scan are the same even, darker tone, and
        // the paper is what's clearly brighter. Null = a white lid (the paper's edge can't be seen - ContentBox goes by what's on it).
        public static Int32Rect? PaperBox(Pix p)
        {
            int step = Math.Max(1, Math.Min(p.W, p.H) / 600), edge = Math.Max(1, Math.Min(p.W, p.H) / 100);
            Func<int, int, int> lum = (x, y) => Pix.Lum(p.P[y * p.W + x]);
            var sides = new[] {
                Enumerable.Range(0, p.W / step).Select(i => lum(i * step, edge)), Enumerable.Range(0, p.W / step).Select(i => lum(i * step, p.H - 1 - edge)),
                Enumerable.Range(0, p.H / step).Select(i => lum(edge, i * step)), Enumerable.Range(0, p.H / step).Select(i => lum(p.W - 1 - edge, i * step)),
            }.Select(s => s.OrderBy(v => v).ToArray()).ToList();
            if (sides.Any(s => s.Length < 8)) return null;
            var even = sides.Where(s => s[s.Length / 2] < 215 && s[s.Length * 3 / 4] - s[s.Length / 4] <= 24).Select(s => s[s.Length / 2]).OrderBy(v => v).ToList();
            if (even.Count < 2 || even[even.Count - 1] - even[0] > 30) return null;
            int lid = even[even.Count / 2], bright = lid + Math.Max(18, (255 - lid) / 2);
            int[] cols = new int[p.W / step + 1], rows = new int[p.H / step + 1];
            for (int y = 0, j = 0; y < p.H; y += step, j++) for (int x = 0, i = 0; x < p.W; x += step, i++) if (lum(x, y) > bright) { cols[i]++; rows[j]++; }
            int needRow = cols.Length / 8, needCol = rows.Length / 8;   // a line of the paper is bright over a good part, not in a few specks
            int x0 = Array.FindIndex(cols, c => c > needCol), x1 = Array.FindLastIndex(cols, c => c > needCol), y0 = Array.FindIndex(rows, c => c > needRow), y1 = Array.FindLastIndex(rows, c => c > needRow);
            if (x0 < 0 || y0 < 0) return null;
            int l = x0 * step, t = y0 * step, w = Math.Min(p.W, (x1 + 1) * step) - l, h = Math.Min(p.H, (y1 + 1) * step) - t;
            if (w < p.W / 10 || h < p.H / 10 || w * (long)h > 0.97 * p.W * p.H) return null;
            return new Int32Rect(l, t, w, h);
        }
    }
}