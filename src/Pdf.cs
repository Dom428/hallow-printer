// Hallow Printer - a minimal PDF writer for scans, written by hand: one page per JPEG, the JPEG stored as it is (DCTDecode - no
// re-compression, no quality lost), each page exactly the size of the scan (pixels / dpi). Catalog, pages, one image and one
// two-line content stream per page, an xref table. Nothing else - no fonts, no scripts, no links.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HallowPrinter
{
    public static class Jpeg
    {
        public static bool IsJpeg(byte[] b) { return b != null && b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8; }
        // size and colour channels from the frame header (SOF0-SOF15 except DHT / JPG / DAC); false when it isn't a readable JPEG
        public static bool Info(byte[] b, out int width, out int height, out int components)
        {
            width = height = components = 0;
            if (!IsJpeg(b)) return false;
            int p = 2;
            while (p + 4 <= b.Length)
            {
                if (b[p] != 0xFF) return false;
                byte m = b[p + 1];
                if (m == 0xFF) { p++; continue; }                       // fill byte
                if (m == 0xD8 || m >= 0xD0 && m <= 0xD7 || m == 0x01) { p += 2; continue; }   // no length
                if (m == 0xD9 || m == 0xDA) return false;               // end / scan data before a frame header
                int len = b[p + 2] << 8 | b[p + 3]; if (len < 2 || p + 2 + len > b.Length) return false;
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                {
                    if (len < 8) return false;
                    height = b[p + 5] << 8 | b[p + 6]; width = b[p + 7] << 8 | b[p + 8]; components = b[p + 9];
                    return width > 0 && height > 0 && (components == 1 || components == 3 || components == 4);
                }
                p += 2 + len;
            }
            return false;
        }
    }

    public static class Pdf
    {
        // pages: JPEG bytes and the dpi each was scanned at (<= 0: 300)
        public static byte[] FromJpegs(IList<byte[]> jpegs, IList<int> dpis, DateTime created)
        {
            if (jpegs == null || jpegs.Count == 0) throw new ArgumentException("no pages");
            var inv = CultureInfo.InvariantCulture;
            var o = new MemoryStream(); var offsets = new List<long>();
            Action<string> w = s => { var b = Encoding.ASCII.GetBytes(s); o.Write(b, 0, b.Length); };
            Action<int> begin = n => { while (offsets.Count < n) offsets.Add(0); offsets[n - 1] = o.Length; w(n + " 0 obj\n"); };
            w("%PDF-1.4\n"); o.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);   // binary marker line
            int n0 = jpegs.Count; int info = 3 + 3 * n0;
            var kids = new StringBuilder();
            for (int i = 0; i < n0; i++) kids.Append(3 + 3 * i).Append(" 0 R ");
            begin(1); w("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            begin(2); w("<< /Type /Pages /Kids [" + kids.ToString().Trim() + "] /Count " + n0 + " >>\nendobj\n");
            for (int i = 0; i < n0; i++)
            {
                int pw, ph, comps;
                if (!Jpeg.Info(jpegs[i], out pw, out ph, out comps)) throw new ArgumentException("page " + (i + 1) + " isn't a JPEG");
                var dpi = dpis != null && i < dpis.Count && dpis[i] > 0 ? dpis[i] : 300;
                double wPt = pw * 72.0 / dpi, hPt = ph * 72.0 / dpi;
                int page = 3 + 3 * i, img = page + 1, content = page + 2;
                begin(page);
                w("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + wPt.ToString("0.##", inv) + " " + hPt.ToString("0.##", inv) + "] /Resources << /XObject << /Im0 " + img + " 0 R >> /ProcSet [/PDF /ImageC /ImageB] >> /Contents " + content + " 0 R >>\nendobj\n");
                begin(img);
                var cs = comps == 1 ? "/DeviceGray" : comps == 4 ? "/DeviceCMYK /Decode [1 0 1 0 1 0 1 0]" : "/DeviceRGB";
                w("<< /Type /XObject /Subtype /Image /Width " + pw + " /Height " + ph + " /ColorSpace " + cs + " /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpegs[i].Length + " >>\nstream\n");
                o.Write(jpegs[i], 0, jpegs[i].Length); w("\nendstream\nendobj\n");
                var draw = "q " + wPt.ToString("0.##", inv) + " 0 0 " + hPt.ToString("0.##", inv) + " 0 0 cm /Im0 Do Q\n";
                begin(content); w("<< /Length " + draw.Length + " >>\nstream\n" + draw + "endstream\nendobj\n");
            }
            begin(info); w("<< /Producer (Hallow Printer) /CreationDate (D:" + created.ToString("yyyyMMddHHmmss", inv) + ") >>\nendobj\n");
            long xref = o.Length;
            w("xref\n0 " + (offsets.Count + 1) + "\n0000000000 65535 f \n");
            foreach (var off in offsets) w(off.ToString("0000000000", inv) + " 00000 n \n");
            w("trailer\n<< /Size " + (offsets.Count + 1) + " /Root 1 0 R /Info " + info + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            return o.ToArray();
        }
    }
}
