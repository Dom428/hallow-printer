// Hallow Printer 1.6 - the invisible text of a searchable PDF, written by hand: each word the OCR found is placed (text mode 3 =
// neither filled nor drawn) exactly over its picture, stretched to the width of its box, turned with the line when the page is a
// little crooked. The font is a tiny one made here whose only letter is empty: every different character of the document gets a number
// of its own, and the ToUnicode map says which character each number is - so any script copies out right, emoji included.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;

namespace HallowPrinter
{
    public class PdfTextFont
    {
        const double Advance = 0.5, Below = 0.2;     // each letter is half as wide as the text is high; a fifth of the height is under the baseline
        readonly Dictionary<int, int> codes = new Dictionary<int, int>(); readonly List<int> chars = new List<int>();
        public bool Any { get { return chars.Count > 0; } }
        int Code(int ch) { int c; if (codes.TryGetValue(ch, out c)) return c; if (chars.Count >= 0xFFFE) return 0; chars.Add(ch); codes[ch] = chars.Count; return chars.Count; }

        // the characters of a word; what isn't text (control characters, half a surrogate pair) is left out
        public static List<int> Chars(string s)
        {
            var l = new List<int>(); s = s ?? "";
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { l.Add(char.ConvertToUtf32(s[i], s[i + 1])); i++; }
                else if (!char.IsSurrogate(s[i]) && !char.IsControl(s[i]) && !char.IsWhiteSpace(s[i]) && s[i] != '\uFFFE' && s[i] != '\uFFFF') l.Add(s[i]);
            }
            return l;
        }
        static bool RightToLeft(int c) { return c >= 0x590 && c <= 0x8FF || c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFC; }
        // scripts written without spaces: Windows gives every sign as a "word" of its own
        static bool NoSpaces(int c) { return c >= 0x2E80 && c <= 0x9FFF && !(c >= 0x3130 && c <= 0x318F) || c >= 0xF900 && c <= 0xFAFF || c >= 0xFF00 && c <= 0xFFEF || c >= 0x20000 && c <= 0x3FFFF; }

        // the text part of a page's content stream ("" = no text); wPt x hPt: the page in points
        public string Content(OcrPage page, double wPt, double hPt)
        {
            if (page == null || page.W <= 0 || page.H <= 0) return "";
            var sb = new StringBuilder(); double kx = wPt / page.W, ky = hPt / page.H;
            double a = page.Angle * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a), mx = page.W / 2.0, my = page.H / 2.0;
            foreach (var line in page.Lines)
            {
                var ws = line.Words.Where(w => w.Box.Width > 0 && w.Box.Height > 0 && Chars(w.Text).Count > 0).ToList(); if (ws.Count == 0) continue;
                double top = ws.Min(w => w.Box.Y), bottom = ws.Max(w => w.Box.Bottom), size = Math.Max(1, (bottom - top) * ky), baseY = bottom - Below * (bottom - top);
                for (int i = 0; i < ws.Count; i++)
                {
                    var w = ws[i]; var cs = Chars(w.Text); bool rtl = cs.Any(RightToLeft);
                    // where the word starts, turned with the page (pixels from the top left), then in points from the bottom left
                    double dx = (rtl ? w.Box.Right : w.Box.X) - mx, dy = baseY - my;
                    double x = (mx + dx * cos - dy * sin) * kx, y = hPt - (my + dx * sin + dy * cos) * ky;
                    double dir = rtl ? -1 : 1;   // right to left: the letters run from the right edge to the left
                    if (sb.Length == 0) sb.Append("BT 3 Tr\n");
                    sb.Append("/F1 ").Append(N(size, 3)).Append(" Tf ").Append(N(100 * w.Box.Width * kx / (cs.Count * Advance * size), 3)).Append(" Tz ")
                        .Append(N(cos * dir, 5)).Append(' ').Append(N(-sin * dir, 5)).Append(' ').Append(N(sin, 5)).Append(' ').Append(N(cos, 5)).Append(' ').Append(N(x, 3)).Append(' ').Append(N(y, 3)).Append(" Tm <");
                    foreach (var c in cs) sb.Append(Code(c).ToString("X4"));
                    sb.Append("> Tj\n");
                    if (i + 1 == ws.Count) continue;
                    var next = ws[i + 1]; if (NoSpaces(cs[cs.Count - 1]) && NoSpaces(Chars(next.Text)[0])) continue;
                    double gap = Math.Max(0.05 * size, (rtl ? w.Box.X - next.Box.Right : next.Box.X - w.Box.Right) * kx);
                    sb.Append(N(100 * gap / (Advance * size), 3)).Append(" Tz <").Append(Code(' ').ToString("X4")).Append("> Tj\n");
                }
            }
            return sb.Length == 0 ? "" : sb.Append("ET\n").ToString();
        }
        static string N(double v, int digits) { var r = Math.Round(v, digits); return (r == 0 ? 0 : r).ToString("0.#####", CultureInfo.InvariantCulture); }

        // the six font objects, first = the number of the first one (the one the pages name)
        public void Write(int first, Action<int> begin, Action<string> w, Action<byte[]> raw)
        {
            Action<int, string, byte[]> stream = (n, extra, data) => { begin(n); w("<< /Length " + data.Length + extra + " >>\nstream\n"); raw(data); w("\nendstream\nendobj\n"); };
            begin(first); w("<< /Type /Font /Subtype /Type0 /BaseFont /HallowInvisible /Encoding /Identity-H /DescendantFonts [" + (first + 1) + " 0 R] /ToUnicode " + (first + 5) + " 0 R >>\nendobj\n");
            begin(first + 1); w("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /HallowInvisible /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor " + (first + 2) + " 0 R /DW 500 /CIDToGIDMap " + (first + 4) + " 0 R >>\nendobj\n");
            begin(first + 2); w("<< /Type /FontDescriptor /FontName /HallowInvisible /Flags 5 /FontBBox [0 -200 500 800] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 800 /StemV 80 /FontFile2 " + (first + 3) + " 0 R >>\nendobj\n");
            var ttf = EmptyFont(); stream(first + 3, " /Length1 " + ttf.Length, ttf);
            var map = new byte[2 * (chars.Count + 1)]; for (int i = 1; i <= chars.Count; i++) map[2 * i + 1] = 1;   // every number shows the one empty letter
            stream(first + 4, "", map);
            stream(first + 5, "", Encoding.ASCII.GetBytes(ToUnicode()));
        }
        public string ToUnicode()
        {
            var sb = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            for (int i = 0; i < chars.Count; i += 100)   // at most 100 in a block
            {
                int n = Math.Min(100, chars.Count - i); sb.Append(n).Append(" beginbfchar\n");
                for (int j = i; j < i + n; j++) sb.Append('<').Append((j + 1).ToString("X4")).Append("> <").Append(string.Concat(char.ConvertFromUtf32(chars[j]).Select(c => ((int)c).ToString("X4")))).Append(">\n");
                sb.Append("endbfchar\n");
            }
            return sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
        }

        // a TrueType font with two empty letters (".notdef" and the one every character uses), 1000 units to the em, 500 wide
        public static byte[] EmptyFont()
        {
            Func<object[], byte[]> be = vals =>   // short = 2 bytes, int = 4, long = 8, all big-endian
            {
                var m = new MemoryStream();
                foreach (var v in vals)
                {
                    int n = v is short ? 2 : v is int ? 4 : 8; long x = Convert.ToInt64(v);
                    for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(x >> (8 * i)));
                }
                return m.ToArray();
            };
            Func<int[], byte[]> s16 = vals => be(vals.Select(v => (object)unchecked((short)v)).ToArray());
            Func<byte[][], byte[]> join = parts => parts.SelectMany(p => p).ToArray();
            var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { "OS/2", join(new[] { s16(new[] { 0, 500, 400, 5, 0, 650, 600, 0, 75, 650, 600, 0, 350, 50, 300, 0 }), new byte[10], be(new object[] { 1, 0, 0, 0 }), Encoding.ASCII.GetBytes("HLLW"), s16(new[] { 0x40, 0x20, 0x20, 800, -200, 0, 800, 200 }) }) },
                { "cmap", s16(new[] { 0, 1, 3, 1, 0, 12, 4, 32, 0, 4, 4, 1, 0, 0x20, 0xFFFF, 0, 0x20, 0xFFFF, 1 - 0x20, 1, 0, 0 }) },
                { "glyf", new byte[4] },
                { "head", join(new[] { be(new object[] { 0x00010000, 0x00010000, 0, 0x5F0F3CF5 }), s16(new[] { 0, 1000 }), be(new object[] { 0L, 0L }), s16(new[] { 0, 0, 0, 0, 0, 8, 2, 0, 0 }) }) },
                { "hhea", join(new[] { be(new object[] { 0x00010000 }), s16(new[] { 800, -200, 0, 500, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 2 }) }) },
                { "hmtx", s16(new[] { 500, 0, 500, 0 }) },
                { "loca", s16(new[] { 0, 0, 0 }) },
                { "maxp", join(new[] { be(new object[] { 0x00010000 }), s16(new[] { 2, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }) }) },
                { "name", s16(new[] { 0, 0, 6 }) },
                { "post", join(new[] { be(new object[] { 0x00030000, 0 }), new byte[24] }) },
            };
            Func<byte[], uint> sum = b => { uint t = 0; for (int i = 0; i < b.Length; i += 4) for (int j = 0; j < 4; j++) t += (uint)(i + j < b.Length ? b[i + j] : 0) << (24 - 8 * j); return t; };
            int count = tables.Count, pow = 8; var body = new MemoryStream(); var dir = new List<byte[]> { be(new object[] { 0x00010000 }), s16(new[] { count, pow * 16, 3, count * 16 - pow * 16 }) };
            int at = 12 + 16 * count, headAt = 0;
            foreach (var t in tables)
            {
                if (t.Key == "head") headAt = at;
                dir.Add(Encoding.ASCII.GetBytes(t.Key)); dir.Add(be(new object[] { unchecked((int)sum(t.Value)), at, t.Value.Length }));
                body.Write(t.Value, 0, t.Value.Length); at += t.Value.Length; while (at % 4 != 0) { body.WriteByte(0); at++; }
            }
            var font = join(new[] { join(dir.ToArray()), body.ToArray() });
            var adj = be(new object[] { unchecked((int)(0xB1B0AFBAu - sum(font))) }); Array.Copy(adj, 0, font, headAt + 8, 4);
            return font;
        }
    }
}