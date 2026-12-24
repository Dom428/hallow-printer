// Hallow Printer 1.6 - reading the text on a scanned page with Windows' own OCR (Windows.Media.Ocr through WinRT, in your Windows
// display languages). It runs on this PC only; nothing is sent anywhere. What it finds goes invisibly behind the picture in the PDF
// (PdfText16.cs). Behind IOcr, so the tests and --snap use a stand-in.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HallowPrinter
{
    public class OcrWord { public string Text; public Rect Box; }              // in pixels of the picture that was read, levelled (see Angle)
    public class OcrLine { public List<OcrWord> Words = new List<OcrWord>(); }
    public class OcrPage
    {
        public int W, H;                                                        // the size of the picture that was read
        public double Angle;                                                    // the text runs this many degrees clockwise; the boxes are given as if turned back around the picture's middle
        public List<OcrLine> Lines = new List<OcrLine>();
        public bool Any { get { foreach (var l in Lines) if (l.Words.Count > 0) return true; return false; } }
    }

    public interface IOcr
    {
        string Language { get; }                         // the language it reads, in words; null = Windows has none installed
        int MaxSide { get; }                             // the longest picture side it takes
        OcrPage Read(byte[] gray, int w, int h);         // 8-bit greyscale, w bytes a row; throws when it can't
    }

    public class RealOcr : IOcr
    {
        const int TimeoutMs = 60000;
        public string Language { get { try { return Mta(() => { var e = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages(); return e == null ? null : e.RecognizerLanguage.DisplayName; }); } catch { return null; } } }
        public int MaxSide { get { try { return Mta(() => (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension); } catch { return 2600; } } }
        public OcrPage Read(byte[] gray, int w, int h)
        {
            return Mta(() =>
            {
                var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null) throw new InvalidOperationException("Windows has no OCR language installed.");
                var dw = new Windows.Storage.Streams.DataWriter(); dw.WriteBytes(gray);
                using (var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(dw.DetachBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Gray8, w, h))
                {
                    var r = Wait(engine.RecognizeAsync(sb));
                    var o = new OcrPage { W = w, H = h, Angle = r.TextAngle ?? 0 };
                    foreach (var line in r.Lines)
                    {
                        var l = new OcrLine();
                        foreach (var x in line.Words) { var b = x.BoundingRect; l.Words.Add(new OcrWord { Text = x.Text, Box = new Rect(b.X, b.Y, b.Width, b.Height) }); }
                        o.Lines.Add(l);
                    }
                    return o;
                }
            });
        }
        static T Mta<T>(Func<T> f)
        {
            T r = default(T); Exception ex = null;
            var t = new Thread(() => { try { r = f(); } catch (Exception e) { ex = e; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA); t.Start();
            if (!t.Join(TimeoutMs + 5000)) throw new TimeoutException("Reading the text took too long.");
            if (ex != null) throw ex;
            return r;
        }
        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var until = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
            while (op.Status == Windows.Foundation.AsyncStatus.Started) { if (DateTime.UtcNow > until) { try { op.Cancel(); } catch { } throw new TimeoutException("Reading the text took too long."); } Thread.Sleep(5); }
            if (op.Status != Windows.Foundation.AsyncStatus.Completed) throw new IOException("Windows' OCR stopped (" + op.Status + ").");
            return op.GetResults();
        }
    }

    // reads the pages of one PDF: a page that can't be read is saved without text, and Note says so in plain words
    public class PageReader
    {
        public const string NoLanguage = "Windows has no OCR language installed, so the PDF is saved without searchable text. Windows Settings > Time & language > Language & region > your language > Language options adds it (\"Optical character recognition\").";
        readonly IOcr ocr; readonly int max; readonly List<int> failed = new List<int>(); int read, words; readonly bool off; bool gaveUp;
        public PageReader(IOcr o)
        {
            ocr = o; string lang = null;
            try { lang = o == null ? null : o.Language; if (lang != null) max = o.MaxSide; } catch { lang = null; }
            off = lang == null;
        }
        // jpeg: the page exactly as it goes into the PDF (turned, straightened, cropped), so the text lines up with the picture
        public OcrPage Read(byte[] jpeg, int dpi, int number)
        {
            if (off) return null;
            if (gaveUp) { failed.Add(number); return null; }
            try
            {
                int w, h; var g = Gray(jpeg, dpi, max, out w, out h);
                var p = ocr.Read(g, w, h); read++;
                if (p != null) foreach (var l in p.Lines) words += l.Words.Count;
                return p;
            }
            catch (Exception e) { failed.Add(number); if (e is TimeoutException) gaveUp = true; return null; }   // a page that hangs isn't tried again and again
        }
        public string Note
        {
            get
            {
                if (off) return NoLanguage;
                if (failed.Count > 0 && read == 0) return "Windows couldn't read the text, so the PDF is saved without searchable text.";
                if (failed.Count > 0) return "Windows couldn't read the text on page " + string.Join(", ", failed) + " - " + (failed.Count == 1 ? "that page is" : "those pages are") + " in the PDF without searchable text.";
                return words == 0 ? "No text was found on the " + (read == 1 ? "page" : "pages") + "." : "You can search it and copy its text.";
            }
        }
        // the page in grey at about 300 dpi (600 dpi scans smaller, quick 100 dpi ones larger: small print reads better), never over `max`
        public static byte[] Gray(byte[] jpeg, int dpi, int max, out int w, out int h)
        {
            int pw, ph, comps; if (!Jpeg.Info(jpeg, out pw, out ph, out comps)) throw new ArgumentException("not a JPEG");
            double k = Math.Min(3, 300.0 / (dpi > 0 ? dpi : 300)), side = Math.Max(pw, ph);
            if (side * k > max) k = max / side;
            using (var ms = new MemoryStream(jpeg, false))
            {
                var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bi.StreamSource = ms;
                bi.DecodePixelWidth = Math.Max(1, (int)(pw * k)); bi.DecodePixelHeight = Math.Max(1, (int)(ph * k)); bi.EndInit(); bi.Freeze();
                BitmapSource s = bi; if (s.Format != PixelFormats.Gray8) s = new FormatConvertedBitmap(bi, PixelFormats.Gray8, null, 0);
                w = s.PixelWidth; h = s.PixelHeight; var g = new byte[w * h]; s.CopyPixels(g, w, 0); return g;
            }
        }
    }
}