// Hallow Printer 1.1 - scanning, fuller: the document feeder (eSCL "Feeder": every page in the feeder in one go) next to the glass
// ("Scan another page"), the pages put in order (earlier / later), turned a quarter at a time, and cropped with a box you drag
// (corners to size it, the middle to move it; arrow keys move the focused corner or box, Shift for bigger steps). Turning and
// cropping are kept with the page and applied only when it's saved - one PDF with every page, or a JPG / PNG per page.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HallowPrinter
{
    public static class ScanEdit
    {
        public const double MinCrop = 0.05;   // the box can't be smaller than 5% of the page either way

        // the page as it's saved: turned, then cropped (the scan itself when neither was asked for)
        public static byte[] Final(ScanPage p)
        {
            if (p == null) return null;
            var turn = Norm(p.Turn);
            if (turn == 0 && !p.Crop.HasValue) return p.Jpeg;
            var px = Imaging.Decode(p.Jpeg);
            px = Turn(px, turn);
            if (p.Crop.HasValue) px = Imaging.Crop(px, ToPixels(p.Crop.Value, px.W, px.H));
            return Imaging.EncodeJpeg(px, p.Dpi, 92);
        }
        public static int Norm(int deg) { var d = deg % 360; if (d < 0) d += 360; return d / 90 * 90; }
        // a quarter turn at a time, clockwise (no smoothing needed: every pixel moves whole)
        public static Pix Turn(Pix p, int deg)
        {
            var d = Norm(deg); if (d == 0) return p;
            var o = d == 180 ? new Pix(p.W, p.H) : new Pix(p.H, p.W);
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    int c = p.P[y * p.W + x];
                    if (d == 90) o.P[x * o.W + (p.H - 1 - y)] = c;
                    else if (d == 180) o.P[(p.H - 1 - y) * o.W + (p.W - 1 - x)] = c;
                    else o.P[(p.W - 1 - x) * o.W + y] = c;
                }
            return o;
        }
        // a box in 0..1, kept on the page and not too small
        public static Rect Clamp(Rect r)
        {
            double w = Math.Max(MinCrop, Math.Min(1, double.IsNaN(r.Width) ? 1 : r.Width)), h = Math.Max(MinCrop, Math.Min(1, double.IsNaN(r.Height) ? 1 : r.Height));
            double x = Math.Max(0, Math.Min(1 - w, double.IsNaN(r.X) ? 0 : r.X)), y = Math.Max(0, Math.Min(1 - h, double.IsNaN(r.Y) ? 0 : r.Y));
            return new Rect(x, y, w, h);
        }
        public static bool Whole(Rect r) { return r.X <= 0.001 && r.Y <= 0.001 && r.Width >= 0.999 && r.Height >= 0.999; }
        public static Int32Rect ToPixels(Rect r, int w, int h)
        {
            var c = Clamp(r);
            int x0 = (int)Math.Round(c.X * w), y0 = (int)Math.Round(c.Y * h);
            int x1 = (int)Math.Round((c.X + c.Width) * w), y1 = (int)Math.Round((c.Y + c.Height) * h);
            x0 = Math.Max(0, Math.Min(w - 1, x0)); y0 = Math.Max(0, Math.Min(h - 1, y0));
            x1 = Math.Max(x0 + 1, Math.Min(w, x1)); y1 = Math.Max(y0 + 1, Math.Min(h, y1));
            return new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        }
        // the crop box follows the page when it's turned a quarter clockwise
        public static Rect TurnBox(Rect r, int deg)
        {
            var d = Norm(deg);
            for (int i = 0; i < d / 90; i++) r = new Rect(1 - r.Y - r.Height, r.X, r.Height, r.Width);
            return r;
        }
        // moves page i by delta places (earlier < 0, later > 0); returns its new place
        public static int Move<T>(IList<T> l, int i, int delta)
        {
            if (l == null || i < 0 || i >= l.Count) return i;
            int j = Math.Max(0, Math.Min(l.Count - 1, i + delta)); if (j == i) return i;
            var x = l[i]; l.RemoveAt(i); l.Insert(j, x); return j;
        }
        // the preview picture: turned like the page (the crop shows as the box in the editor, and as a frame on the small card)
        public static BitmapSource TurnedThumb(ScanPage p, int max)
        {
            var t = Imaging.Thumb(p.Jpeg, max);
            var d = Norm(p.Turn); if (d == 0) return t;
            var tb = new TransformedBitmap(t, new RotateTransform(d)); tb.Freeze(); return tb;
        }
    }

    public partial class Controller
    {
        public int EditPage = -1;   // the page open in the crop editor, -1 = none
        public void MovePage(int i, int delta)
        {
            if (Scan.Scanning) return;
            var j = ScanEdit.Move(Scan.Pages, i, delta);
            if (EditPage == i) EditPage = j;
            Scan.Message = j != i ? "Page " + (i + 1) + " is now page " + (j + 1) + "." : null; Fire();
        }
        public void TurnPage(int i, int quarter)
        {
            if (i < 0 || i >= Scan.Pages.Count) return;
            var p = Scan.Pages[i];
            var by = ScanEdit.Norm(quarter * 90);
            p.Turn = ScanEdit.Norm(p.Turn + by);
            if (p.Crop.HasValue) p.Crop = ScanEdit.Clamp(ScanEdit.TurnBox(p.Crop.Value, by));
            try { p.Thumb = ScanEdit.TurnedThumb(p, 420); } catch { }
            Fire();
        }
        public void SetCrop(int i, Rect? box)
        {
            if (i < 0 || i >= Scan.Pages.Count) return;
            Scan.Pages[i].Crop = box.HasValue && !ScanEdit.Whole(box.Value) ? ScanEdit.Clamp(box.Value) : (Rect?)null;
        }
        // "Crop to the page" in the editor: the box around what's on the page (the same rule as the automatic crop)
        public void AutoCrop(int i)
        {
            if (i < 0 || i >= Scan.Pages.Count) return;
            var p = Scan.Pages[i];
            try
            {
                var px = ScanEdit.Turn(Imaging.Decode(p.Jpeg), p.Turn); var b = Imaging.ContentBox(px);
                if (b.HasValue) { SetCrop(i, new Rect(b.Value.X / (double)px.W, b.Value.Y / (double)px.H, b.Value.Width / (double)px.W, b.Value.Height / (double)px.H)); Scan.Message = null; }
                else Scan.Message = "Nothing to cut off - the page already fills the scan (or it's blank).";
            }
            catch { Scan.Message = "The page couldn't be read."; }
            Fire();
        }
        public void OpenEditor(int i) { EditPage = i >= 0 && i < Scan.Pages.Count ? i : -1; Fire(); }
        public bool FeederChosen { get { var c = Scan.Current; return c != null && !c.Wia && c.Caps != null && c.Caps.Feeder && S.ScanSource == "feeder"; } }
    }

    // the crop editor: the page with a box over it - drag a corner to size it, the middle to move it. Keyboard: Tab to a corner or
    // the box, arrows move it (Shift = 5 times as far).
    public class CropView : Grid
    {
        public Rect Box; public event Action<Rect> Changed;
        readonly Canvas over; readonly Path shade; readonly Rectangle frame; readonly Thumb mover; readonly Thumb[] corners = new Thumb[4];
        readonly double W, H;
        public Thumb Mover { get { return mover; } }
        public Thumb[] Corners { get { return corners; } }

        public CropView(ImageSource img, Rect? box, double maxW, double maxH)
        {
            double iw = img.Width, ih = img.Height; if (iw <= 0 || ih <= 0) { iw = 1; ih = 1.3; }
            double k = Math.Min(maxW / iw, maxH / ih); W = Math.Round(iw * k); H = Math.Round(ih * k);
            Width = W; Height = H; HorizontalAlignment = HorizontalAlignment.Center; ClipToBounds = false;
            Box = ScanEdit.Clamp(box ?? new Rect(0, 0, 1, 1));
            Children.Add(new Image { Source = img, Width = W, Height = H, Stretch = Stretch.Fill });
            over = new Canvas { Width = W, Height = H };
            shade = new Path { Fill = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)), IsHitTestVisible = false };
            frame = new Rectangle { Stroke = Accent.FillBrush, StrokeThickness = 2, IsHitTestVisible = false };
            over.Children.Add(shade);
            mover = MakeThumb(true, "Crop box - drag to move it, or use the arrow keys");
            mover.DragDelta += (s, e) => MoveBy(e.HorizontalChange / W, e.VerticalChange / H, 0);
            over.Children.Add(mover); over.Children.Add(frame);
            var names = new[] { "Top-left corner of the crop box", "Top-right corner of the crop box", "Bottom-left corner of the crop box", "Bottom-right corner of the crop box" };
            for (int i = 0; i < 4; i++)
            {
                var c = i; var t = MakeThumb(false, names[i] + " - drag it, or use the arrow keys"); corners[i] = t;
                t.DragDelta += (s, e) => MoveBy(e.HorizontalChange / W, e.VerticalChange / H, c + 1);
                over.Children.Add(t);
            }
            Children.Add(over);
            Place();
        }
        Thumb MakeThumb(bool body, string name)
        {
            var f = new FrameworkElementFactory(typeof(Border));
            if (body) { f.SetValue(Border.BackgroundProperty, Brushes.Transparent); }
            else
            {
                f.SetValue(Border.BackgroundProperty, Accent.FillBrush); f.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
                f.SetValue(Border.BorderBrushProperty, Brushes.White); f.SetValue(Border.BorderThicknessProperty, new Thickness(2));
            }
            var t = new Thumb { Template = new ControlTemplate(typeof(Thumb)) { VisualTree = f }, Focusable = true, IsTabStop = true, Cursor = body ? Cursors.SizeAll : Cursors.SizeNWSE, ToolTip = name };
            if (!body) { t.Width = 16; t.Height = 16; }
            System.Windows.Automation.AutomationProperties.SetName(t, name);
            t.KeyDown += (s, e) =>
            {
                double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.05 : 0.01; double dx = 0, dy = 0;
                if (e.Key == Key.Left) dx = -step; else if (e.Key == Key.Right) dx = step; else if (e.Key == Key.Up) dy = -step; else if (e.Key == Key.Down) dy = step; else return;
                e.Handled = true;
                MoveBy(dx, dy, body ? 0 : Array.IndexOf(corners, (Thumb)s) + 1);
            };
            t.GotKeyboardFocus += (s, e) => frame.StrokeThickness = 3;
            t.LostKeyboardFocus += (s, e) => frame.StrokeThickness = 2;
            return t;
        }
        // which: 0 = the whole box, 1..4 = top-left, top-right, bottom-left, bottom-right
        public void MoveBy(double dx, double dy, int which)
        {
            var b = Box; double x0 = b.X, y0 = b.Y, x1 = b.Right, y1 = b.Bottom;
            if (which == 0) { b = ScanEdit.Clamp(new Rect(x0 + dx, y0 + dy, b.Width, b.Height)); }
            else
            {
                if (which == 1 || which == 3) x0 = Math.Max(0, Math.Min(x1 - ScanEdit.MinCrop, x0 + dx)); else x1 = Math.Min(1, Math.Max(x0 + ScanEdit.MinCrop, x1 + dx));
                if (which == 1 || which == 2) y0 = Math.Max(0, Math.Min(y1 - ScanEdit.MinCrop, y0 + dy)); else y1 = Math.Min(1, Math.Max(y0 + ScanEdit.MinCrop, y1 + dy));
                b = new Rect(x0, y0, x1 - x0, y1 - y0);
            }
            Box = b; Place();
            var h = Changed; if (h != null) h(Box);
        }
        void Place()
        {
            double x = Box.X * W, y = Box.Y * H, w = Box.Width * W, h = Box.Height * H;
            var outer = new RectangleGeometry(new Rect(0, 0, W, H)); var inner = new RectangleGeometry(new Rect(x, y, w, h));
            shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
            Canvas.SetLeft(frame, x); Canvas.SetTop(frame, y); frame.Width = Math.Max(1, w); frame.Height = Math.Max(1, h);
            Canvas.SetLeft(mover, x); Canvas.SetTop(mover, y); mover.Width = Math.Max(1, w); mover.Height = Math.Max(1, h);
            var pts = new[] { new Point(x, y), new Point(x + w, y), new Point(x, y + h), new Point(x + w, y + h) };
            for (int i = 0; i < 4; i++) { Canvas.SetLeft(corners[i], pts[i].X - 8); Canvas.SetTop(corners[i], pts[i].Y - 8); corners[i].Cursor = i == 0 || i == 3 ? Cursors.SizeNWSE : Cursors.SizeNESW; }
        }
    }
}
