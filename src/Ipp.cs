// Hallow Printer - IPP (RFC 8010 / 8011), written by hand: just enough to ask a network printer "how are you and how much ink is
// left?" with Get-Printer-Attributes. One HTTP POST (application/ipp) to the printer's own address on port 631 - read only, nothing
// is printed or changed. No libraries: the binary encoding is a few dozen lines.
//   request:  version 2.0, operation 0x000B, request id, operation attributes (charset, language, printer-uri, requested-attributes)
//   response: status code, then attribute groups: value tag, name length, name, value length, value (extra values have no name)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowPrinter
{
    public class IppAttr
    {
        public byte Tag; public string Name; public readonly List<object> Values = new List<object>();   // int, bool, string or byte[]
        public string Text { get { return Values.Count == 0 ? null : Values[0] as string; } }
        public int? Int { get { return Values.Count > 0 && Values[0] is int ? (int?)(int)Values[0] : null; } }
        public List<string> Texts { get { return Values.OfType<string>().ToList(); } }
        public List<int> Ints { get { return Values.OfType<int>().ToList(); } }
        // 1.5: the first-level members of a collection value ("monochrome" -> 812), e.g. printer-impressions-completed-col
        public readonly Dictionary<string, object> Members = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }
    public class IppGroup { public byte Tag; public readonly List<IppAttr> Attrs = new List<IppAttr>(); }
    public class IppMessage
    {
        public int Version = 0x0200; public int Code; public int RequestId = 1;   // Code: the operation (request) or the status (response)
        public readonly List<IppGroup> Groups = new List<IppGroup>();
        public IppAttr Find(string name) { foreach (var g in Groups) foreach (var a in g.Attrs) if (a.Name == name) return a; return null; }
        public bool Ok { get { return Code >= 0 && Code < 0x0100; } }   // successful-ok ... successful-ok-events-complete
    }

    public static class Ipp
    {
        // group (delimiter) tags
        public const byte OperationGroup = 0x01, JobGroup = 0x02, EndOfAttributes = 0x03, PrinterGroup = 0x04, UnsupportedGroup = 0x05;
        // value tags
        public const byte Unsupported = 0x10, Unknown = 0x12, NoValue = 0x13, Integer = 0x21, Boolean = 0x22, Enum = 0x23,
            OctetString = 0x30, DateTime = 0x31, Resolution = 0x32, RangeOfInteger = 0x33, BegCollection = 0x34, TextWithLanguage = 0x35,
            NameWithLanguage = 0x36, EndCollection = 0x37, Text = 0x41, Name = 0x42, Keyword = 0x44, Uri = 0x45, UriScheme = 0x46,
            Charset = 0x47, NaturalLanguage = 0x48, MimeMediaType = 0x49, MemberAttrName = 0x4A;
        public const int GetPrinterAttributesOp = 0x000B;

        // what Hallow Printer asks for (and nothing else)
        public static readonly string[] Wanted = {
            "printer-name", "printer-make-and-model", "printer-info", "printer-location", "printer-state", "printer-state-reasons",
            "printer-state-message", "printer-more-info", "printer-uuid", "printer-is-accepting-jobs", "marker-names", "marker-levels",
            "marker-colors", "marker-types", "marker-low-levels", "marker-high-levels", "media-ready", "printer-uri-supported",
            // 1.5: the page counters (PWG 5100.22 / CUPS) for the pages-printed chart and pages per cartridge - printers without them leave them out
            "printer-impressions-completed", "printer-impressions-completed-col", "printer-media-sheets-completed" };

        // ---------------------------------------------------------------- encoding
        public static byte[] Encode(IppMessage m)
        {
            var o = new MemoryStream();
            W16(o, m.Version); W16(o, m.Code); W32(o, m.RequestId);
            foreach (var g in m.Groups)
            {
                o.WriteByte(g.Tag);
                foreach (var a in g.Attrs)
                    for (int i = 0; i < Math.Max(1, a.Values.Count); i++)
                    {
                        o.WriteByte(a.Tag);
                        var name = i == 0 ? Encoding.UTF8.GetBytes(a.Name ?? "") : new byte[0];   // extra values: no name
                        W16(o, name.Length); o.Write(name, 0, name.Length);
                        var v = a.Values.Count == 0 ? new byte[0] : ValueBytes(a.Tag, a.Values[i]);
                        W16(o, v.Length); o.Write(v, 0, v.Length);
                    }
            }
            o.WriteByte(EndOfAttributes);
            return o.ToArray();
        }
        static byte[] ValueBytes(byte tag, object v)
        {
            if (v is byte[]) return (byte[])v;
            if (tag == Integer || tag == Enum) { var n = Convert.ToInt32(v); return new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }; }
            if (tag == Boolean) return new[] { (byte)(Convert.ToBoolean(v) ? 1 : 0) };
            return Encoding.UTF8.GetBytes(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");
        }
        static void W16(Stream o, int v) { o.WriteByte((byte)(v >> 8)); o.WriteByte((byte)v); }
        static void W32(Stream o, int v) { o.WriteByte((byte)(v >> 24)); o.WriteByte((byte)(v >> 16)); o.WriteByte((byte)(v >> 8)); o.WriteByte((byte)v); }

        public static IppAttr Attr(byte tag, string name, params object[] values) { var a = new IppAttr { Tag = tag, Name = name }; a.Values.AddRange(values); return a; }

        // Get-Printer-Attributes for printer-uri ("ipp://192.0.2.10:631/ipp/print")
        public static IppMessage GetPrinterAttributes(string printerUri, int requestId)
        {
            var m = new IppMessage { Code = GetPrinterAttributesOp, RequestId = requestId };
            var g = new IppGroup { Tag = OperationGroup };
            g.Attrs.Add(Attr(Charset, "attributes-charset", "utf-8"));
            g.Attrs.Add(Attr(NaturalLanguage, "attributes-natural-language", "en"));
            g.Attrs.Add(Attr(Uri, "printer-uri", printerUri));
            g.Attrs.Add(Attr(Keyword, "requested-attributes", Wanted.Cast<object>().ToArray()));
            m.Groups.Add(g);
            return m;
        }

        // ---------------------------------------------------------------- decoding (throws FormatException on anything broken)
        public static IppMessage Decode(byte[] b)
        {
            if (b == null || b.Length < 9) throw new FormatException("too short for IPP");
            var m = new IppMessage { Version = R16(b, 0), Code = R16(b, 2), RequestId = (int)R32(b, 4) };
            if ((m.Version >> 8) < 1 || (m.Version >> 8) > 2) throw new FormatException("not IPP");
            int p = 8; IppGroup g = null; IppAttr last = null; int depth = 0; string member = null;
            while (true)
            {
                if (p >= b.Length) throw new FormatException("no end-of-attributes");
                byte tag = b[p++];
                if (tag == EndOfAttributes) break;
                if (tag < 0x10) { g = new IppGroup { Tag = tag }; m.Groups.Add(g); last = null; depth = 0; continue; }
                if (g == null) throw new FormatException("a value before any group");
                if (tag == 0x7F) throw new FormatException("extended tags aren't used by printers");
                int nl = Need(b, p, 2); p += 2; Need(b, p, nl); var name = Encoding.UTF8.GetString(b, p, nl); p += nl;
                int vl = Need(b, p, 2); p += 2; Need(b, p, vl); var raw = new byte[vl]; Buffer.BlockCopy(b, p, raw, 0, vl); p += vl;
                if (depth > 0)
                {   // inside a collection (media-col-ready ...): the collection counts as one value; 1.5: its first-level members are kept
                    if (tag == BegCollection) { depth++; member = null; }
                    else if (tag == EndCollection) { depth--; member = null; }
                    else if (depth == 1 && tag == MemberAttrName) member = Encoding.UTF8.GetString(raw);
                    else if (depth == 1 && member != null && last != null) { if (!last.Members.ContainsKey(member)) last.Members[member] = Value(tag, raw); member = null; }
                    continue;
                }
                var val = Value(tag, raw);
                if (tag == BegCollection) { depth = 1; val = "(collection)"; }
                if (nl == 0)
                {
                    if (last == null) throw new FormatException("an extra value without an attribute");
                    last.Values.Add(val); continue;
                }
                last = new IppAttr { Tag = tag, Name = name }; last.Values.Add(val); g.Attrs.Add(last);
            }
            return m;
        }
        static int Need(byte[] b, int p, int n)
        {
            if (n < 0 || p + n > b.Length) throw new FormatException("cut short");
            return n == 2 ? R16(b, p) : n;
        }
        static int R16(byte[] b, int p) { return b[p] << 8 | b[p + 1]; }
        static uint R32(byte[] b, int p) { return (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]); }
        static object Value(byte tag, byte[] v)
        {
            if ((tag == Integer || tag == Enum) && v.Length == 4) return (int)R32(v, 0);
            if (tag == Boolean && v.Length == 1) return v[0] != 0;
            if (tag == TextWithLanguage || tag == NameWithLanguage)
            {   // language length, language, text length, text
                if (v.Length < 4) return "";
                int ll = R16(v, 0); if (2 + ll + 2 > v.Length) return "";
                int tl = R16(v, 2 + ll); if (4 + ll + tl > v.Length) return "";
                return Encoding.UTF8.GetString(v, 4 + ll, tl);
            }
            if (tag == OctetString || tag >= 0x40 && tag <= 0x5F) return Encoding.UTF8.GetString(v);
            if (tag == Unknown || tag == NoValue || tag == Unsupported) return null;
            return v;   // dateTime, resolution, rangeOfInteger: kept as bytes (not used)
        }

        // ---------------------------------------------------------------- what the answer means
        public static DeviceReport Report(IppMessage m)
        {
            var r = new DeviceReport { Source = "IPP" };
            if (!m.Ok) { r.Error = "The printer answered IPP with status 0x" + m.Code.ToString("X4") + "."; return r; }
            Func<string, string> s = n => { var a = m.Find(n); return a == null ? null : a.Text; };
            r.Model = s("printer-make-and-model") ?? s("printer-info");
            r.Name = s("printer-name"); r.Location = s("printer-location"); r.Message = s("printer-state-message");
            r.MoreInfo = s("printer-more-info"); r.Uuid = s("printer-uuid");
            var st = m.Find("printer-state"); var n2 = st == null ? null : st.Int;
            r.State = n2 == 3 ? "idle" : n2 == 4 ? "processing" : n2 == 5 ? "stopped" : null;
            var rs = m.Find("printer-state-reasons"); if (rs != null) r.Reasons.AddRange(rs.Texts.Where(x => x != "none"));
            var mr = m.Find("media-ready"); if (mr != null) r.MediaReady.AddRange(mr.Texts);
            var names = m.Find("marker-names"); var levels = m.Find("marker-levels"); var colors = m.Find("marker-colors");
            var types = m.Find("marker-types"); var lows = m.Find("marker-low-levels");
            if (names != null)
            {
                var nn = names.Texts;
                for (int i = 0; i < nn.Count; i++)
                {
                    var sup = new Supply { Name = nn[i] };
                    if (levels != null && i < levels.Values.Count && levels.Values[i] is int) sup.Percent = (int)levels.Values[i];
                    if (sup.Percent > 100 || sup.Percent < -3) sup.Percent = -1;
                    if (sup.Percent < 0) sup.Percent = sup.Percent == -3 ? Supply.SomeLeft : Supply.UnknownLevel;
                    if (colors != null && i < colors.Values.Count) sup.Colors = Supply.ParseColors(colors.Values[i] as string);
                    if (types != null && i < types.Values.Count) sup.Kind = types.Values[i] as string;
                    if (lows != null && i < lows.Values.Count && lows.Values[i] is int) sup.LowPercent = (int)lows.Values[i];
                    if (sup.Colors.Count == 0) sup.Colors = Supply.GuessColors(sup.Name);
                    r.Supplies.Add(sup);
                }
            }
            Counters(m, r);   // 1.5
            return r;
        }
        // 1.5: the page counters - every page (impressions, else sheets), and black-and-white / colour when the printer splits them
        public static void Counters(IppMessage m, DeviceReport r)
        {
            Func<string, long> n = name => { var a = m.Find(name); return a != null && a.Tag == Integer && a.Int.HasValue && a.Int.Value >= 0 ? a.Int.Value : -1; };
            r.PagesTotal = n("printer-impressions-completed");
            if (r.PagesTotal < 0) r.PagesTotal = n("printer-media-sheets-completed");
            var col = m.Find("printer-impressions-completed-col");
            if (col != null && col.Members.Count > 0)
            {
                Func<string, long> mem = k => { object v; return col.Members.TryGetValue(k, out v) && v is int && (int)v >= 0 ? (int)v : -1; };
                long mono = mem("monochrome"), full = mem("full-color"), hi = mem("highlight-color");
                if (mono >= 0) r.PagesMono = mono;
                if (full >= 0 || hi >= 0) r.PagesColor = Math.Max(0, full) + Math.Max(0, hi);
                if (r.PagesTotal < 0 && (mono >= 0 || r.PagesColor >= 0)) r.PagesTotal = Math.Max(0, mono) + Math.Max(0, r.PagesColor);
            }
        }
        // "ipp://host:631/ipp/print" -> "http://host:631/ipp/print" (ipps -> https)
        public static string HttpUrl(string ippUri)
        {
            if (ippUri.StartsWith("ipps://", StringComparison.OrdinalIgnoreCase)) return "https://" + ippUri.Substring(7);
            if (ippUri.StartsWith("ipp://", StringComparison.OrdinalIgnoreCase)) return "http://" + ippUri.Substring(6);
            return ippUri;
        }
        public static string PrinterUri(string host, int port, string resourcePath, bool secure)
        {
            var rp = (resourcePath ?? "ipp/print").Trim().TrimStart('/'); if (rp.Length == 0) rp = "ipp/print";
            return (secure ? "ipps://" : "ipp://") + Net.HostForUrl(host) + ":" + (port > 0 ? port : 631) + "/" + rp;
        }

        // asks the printer (one POST). null error = the report is filled in.
        public static DeviceReport Ask(INet net, string printerUri, int timeoutMs)
        {
            var body = Encode(GetPrinterAttributes(printerUri, 1));
            var res = net.Send("POST", HttpUrl(printerUri), "application/ipp", body, timeoutMs);
            if (res.Error != null) return new DeviceReport { Source = "IPP", Error = res.Error };
            if (res.Status != 200) return new DeviceReport { Source = "IPP", Error = "The printer's IPP page answered " + res.Status + "." };
            try { return Report(Decode(res.Body)); }
            catch (FormatException e) { return new DeviceReport { Source = "IPP", Error = "The printer's IPP answer couldn't be read (" + e.Message + ")." }; }
        }
    }
}
