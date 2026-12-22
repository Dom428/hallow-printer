// Hallow Printer - SNMP v1 / v2c, written by hand (BER encoding, GET and GET-NEXT only): the fallback for printers that don't
// answer IPP. It reads the Printer-MIB (RFC 3805) supplies table - prtMarkerSuppliesDescription / Level / MaxCapacity / Type and
// the colorant names - and the Host-Resources error bits (hrPrinterDetectedErrorState). Community "public", UDP 161, read only:
// Hallow Printer never sends a SET.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HallowPrinter
{
    public class SnmpVar
    {
        public string Oid; public byte Tag; public object Value;   // long (INTEGER / Counter / Gauge / TimeTicks), byte[] (OCTET STRING), string (OID), null
        public long? Num { get { return Value is long ? (long?)(long)Value : null; } }
        public string Str { get { var b = Value as byte[]; return b == null ? null : Snmp.Printable(b); } }
        public bool Missing { get { return Tag == Snmp.NoSuchObject || Tag == Snmp.NoSuchInstance || Tag == Snmp.EndOfMib; } }
    }
    public class SnmpPdu
    {
        public int Version = 1;            // 0 = v1, 1 = v2c
        public string Community = "public";
        public byte Type = Snmp.GetRequest; public int RequestId, ErrorStatus, ErrorIndex;
        public readonly List<SnmpVar> Vars = new List<SnmpVar>();
    }

    public static class Snmp
    {
        public const byte Integer = 0x02, OctetString = 0x04, Null = 0x05, ObjectId = 0x06, Sequence = 0x30,
            IpAddress = 0x40, Counter32 = 0x41, Gauge32 = 0x42, TimeTicks = 0x43, Counter64 = 0x46,
            NoSuchObject = 0x80, NoSuchInstance = 0x81, EndOfMib = 0x82,
            GetRequest = 0xA0, GetNextRequest = 0xA1, Response = 0xA2;

        // Printer-MIB / Host-Resources OIDs
        public const string SuppliesEntry = "1.3.6.1.2.1.43.11.1.1";       // .3 colorant index, .5 type, .6 description, .8 max capacity, .9 level
        public const string ColorantValue = "1.3.6.1.2.1.43.12.1.1.4.1";   // .<index> = "cyan", "black" ...
        public const string ErrorState = "1.3.6.1.2.1.25.3.5.1.2";         // hrPrinterDetectedErrorState.<device>
        public const string SysDescr = "1.3.6.1.2.1.1.1.0";
        public const string MarkerLifeCount = "1.3.6.1.2.1.43.10.2.1.4", MarkerCounterUnit = "1.3.6.1.2.1.43.10.2.1.3";   // 1.5: prtMarkerLifeCount / prtMarkerCounterUnit.<device>.<marker>
        // 1.5: the first marker's life count, only when its unit is impressions (7) or sheets (8) - or not said; -1 = none
        public static long LifeCount(List<SnmpVar> counts, List<SnmpVar> units)
        {
            var c = counts == null ? null : counts.FirstOrDefault(v => v != null && v.Num.HasValue && v.Num.Value >= 0);
            if (c == null) return -1;
            var suffix = c.Oid.Substring(MarkerLifeCount.Length);
            var u = units == null ? null : units.FirstOrDefault(v => v != null && v.Oid == MarkerCounterUnit + suffix && v.Num.HasValue);
            if (u != null && u.Num.Value != 7 && u.Num.Value != 8) return -1;
            return c.Num.Value;
        }
        public static int TestPort;   // test mode only: the tests' fake responder on 127.0.0.1 (the real port is 161)

        // ---------------------------------------------------------------- BER
        static void Len(Stream o, int n)
        {
            if (n < 0x80) { o.WriteByte((byte)n); return; }
            var b = new List<byte>(); while (n > 0) { b.Insert(0, (byte)n); n >>= 8; }
            o.WriteByte((byte)(0x80 | b.Count)); foreach (var x in b) o.WriteByte(x);
        }
        static byte[] Tlv(byte tag, byte[] content) { var o = new MemoryStream(); o.WriteByte(tag); Len(o, content.Length); o.Write(content, 0, content.Length); return o.ToArray(); }
        static byte[] Cat(IEnumerable<byte[]> parts) { var o = new MemoryStream(); foreach (var p in parts) o.Write(p, 0, p.Length); return o.ToArray(); }
        public static byte[] Int(long v)
        {
            // two's complement, as short as it can be
            var b = new List<byte>();
            do { b.Insert(0, (byte)(v & 0xFF)); v >>= 8; } while (!(v == 0 && (b[0] & 0x80) == 0) && !(v == -1 && (b[0] & 0x80) != 0));
            return b.ToArray();
        }
        public static byte[] Unsigned(long v) { var b = Int(v); return b; }
        public static byte[] OidBytes(string oid)
        {
            var arcs = oid.Trim('.').Split('.').Select(x => long.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (arcs.Length < 2) throw new FormatException("an OID needs two arcs");
            var o = new MemoryStream();
            Base128(o, arcs[0] * 40 + arcs[1]);
            for (int i = 2; i < arcs.Length; i++) Base128(o, arcs[i]);
            return o.ToArray();
        }
        static void Base128(Stream o, long v)
        {
            var b = new List<byte> { (byte)(v & 0x7F) }; v >>= 7;
            while (v > 0) { b.Insert(0, (byte)(0x80 | (v & 0x7F))); v >>= 7; }
            foreach (var x in b) o.WriteByte(x);
        }
        static byte[] ValueTlv(SnmpVar v)
        {
            if (v.Value == null) return Tlv(v.Tag == 0 ? Null : v.Tag, new byte[0]);
            if (v.Value is byte[]) return Tlv(v.Tag == 0 ? OctetString : v.Tag, (byte[])v.Value);
            if (v.Value is string) return Tlv(ObjectId, OidBytes((string)v.Value));
            return Tlv(v.Tag == 0 ? Integer : v.Tag, Int(Convert.ToInt64(v.Value)));
        }
        public static byte[] Encode(SnmpPdu p)
        {
            var vbs = p.Vars.Select(v => Tlv(Sequence, Cat(new[] { Tlv(ObjectId, OidBytes(v.Oid)), ValueTlv(v) })));
            var pdu = Tlv(p.Type, Cat(new[] { Tlv(Integer, Int(p.RequestId)), Tlv(Integer, Int(p.ErrorStatus)), Tlv(Integer, Int(p.ErrorIndex)), Tlv(Sequence, Cat(vbs)) }));
            return Tlv(Sequence, Cat(new[] { Tlv(Integer, Int(p.Version)), Tlv(OctetString, Encoding.ASCII.GetBytes(p.Community ?? "public")), pdu }));
        }

        // reads one TLV at pos; returns the content's start and sets end (throws FormatException when it doesn't fit)
        static int Read(byte[] b, ref int pos, out byte tag, out int end)
        {
            if (pos + 2 > b.Length) throw new FormatException("cut short");
            tag = b[pos++]; int n = b[pos++];
            if ((n & 0x80) != 0)
            {
                int k = n & 0x7F; if (k == 0 || k > 4 || pos + k > b.Length) throw new FormatException("bad length");
                n = 0; for (int i = 0; i < k; i++) n = n << 8 | b[pos++];
                if (n < 0) throw new FormatException("bad length");
            }
            int start = pos; end = pos + n; if (end > b.Length) throw new FormatException("cut short");
            pos = end; return start;
        }
        static long ReadInt(byte[] b, int start, int end, bool unsigned)
        {
            if (end - start > 9 || end <= start) return 0;
            long v = unsigned || (b[start] & 0x80) == 0 ? 0 : -1;
            for (int i = start; i < end; i++) v = v << 8 | b[i];
            return v;
        }
        public static string OidString(byte[] b, int start, int end)
        {
            if (end <= start) throw new FormatException("empty OID");
            var arcs = new List<long>(); long v = 0;
            for (int i = start; i < end; i++)
            {
                v = (v << 7) + (b[i] & 0x7F);
                if ((b[i] & 0x80) == 0) { arcs.Add(v); v = 0; }
            }
            var first = arcs[0]; var l = new List<long> { first < 80 ? first / 40 : 2, first < 80 ? first % 40 : first - 80 }; l.AddRange(arcs.Skip(1));
            return string.Join(".", l);
        }
        public static SnmpPdu Decode(byte[] b)
        {
            if (b == null) throw new FormatException("nothing");
            int pos = 0; byte tag; int end;
            Read(b, ref pos, out tag, out end); if (tag != Sequence) throw new FormatException("not SNMP");
            pos = 0; pos = Read(b, ref pos, out tag, out end); int msgEnd = end;
            var p = new SnmpPdu();
            int s = Read(b, ref pos, out tag, out end); if (tag != Integer) throw new FormatException("no version"); p.Version = (int)ReadInt(b, s, end, false);
            s = Read(b, ref pos, out tag, out end); if (tag != OctetString) throw new FormatException("no community"); p.Community = Encoding.ASCII.GetString(b, s, end - s);
            s = Read(b, ref pos, out tag, out end); p.Type = tag; pos = s; int pduEnd = end;
            s = Read(b, ref pos, out tag, out end); p.RequestId = (int)ReadInt(b, s, end, false);
            s = Read(b, ref pos, out tag, out end); p.ErrorStatus = (int)ReadInt(b, s, end, false);
            s = Read(b, ref pos, out tag, out end); p.ErrorIndex = (int)ReadInt(b, s, end, false);
            s = Read(b, ref pos, out tag, out end); if (tag != Sequence) throw new FormatException("no variable list");
            pos = s; int listEnd = end;
            while (pos < listEnd)
            {
                var vs = Read(b, ref pos, out tag, out end); int vbEnd = end; int q = vs;
                var os = Read(b, ref q, out tag, out end); if (tag != ObjectId) throw new FormatException("no OID");
                var v = new SnmpVar { Oid = OidString(b, os, end) };
                var cs = Read(b, ref q, out tag, out end); v.Tag = tag;
                if (tag == Integer) v.Value = ReadInt(b, cs, end, false);
                else if (tag == Counter32 || tag == Gauge32 || tag == TimeTicks || tag == Counter64) v.Value = ReadInt(b, cs, end, true);
                else if (tag == OctetString || tag == IpAddress) { var x = new byte[end - cs]; Buffer.BlockCopy(b, cs, x, 0, x.Length); v.Value = x; }
                else if (tag == ObjectId) v.Value = OidString(b, cs, end);
                else v.Value = null;
                p.Vars.Add(v); pos = vbEnd;
            }
            return p;
        }
        // an OCTET STRING as text (printers send ASCII / UTF-8, sometimes with a trailing NUL)
        public static string Printable(byte[] b)
        {
            var s = Encoding.UTF8.GetString(b).TrimEnd('\0', ' ', '\r', '\n');
            return new string(s.Where(c => c >= ' ' || c == '\t').ToArray());
        }
        // "1.3.6.1.2.1.43.11.1.1.9.1.2" is under "1.3.6.1.2.1.43.11.1.1"?
        public static bool Under(string oid, string root) { return oid != null && oid.StartsWith(root + "."); }

        // ---------------------------------------------------------------- asking
        static int nextId = Environment.TickCount & 0x3FFFFFFF;
        public static SnmpPdu Ask(IUdp udp, string host, int port, string community, int version, byte type, IEnumerable<string> oids, int timeoutMs)
        {
            var req = new SnmpPdu { Version = version, Community = community, Type = type, RequestId = System.Threading.Interlocked.Increment(ref nextId) };
            foreach (var o in oids) req.Vars.Add(new SnmpVar { Oid = o, Tag = Null });
            var raw = udp.Exchange(host, port, Encode(req), timeoutMs);
            if (raw == null) return null;
            try
            {
                var r = Decode(raw);
                return r.Type == Response && r.RequestId == req.RequestId ? r : null;
            }
            catch (FormatException) { return null; }
        }
        // GET-NEXT through one subtree (at most `max` steps - a printer's supplies table is a few dozen values)
        public static List<SnmpVar> Walk(IUdp udp, string host, int port, string community, int version, string root, int max, int timeoutMs)
        {
            var l = new List<SnmpVar>(); var at = root;
            for (int i = 0; i < max; i++)
            {
                var r = Ask(udp, host, port, community, version, GetNextRequest, new[] { at }, timeoutMs);
                if (r == null || r.ErrorStatus != 0 || r.Vars.Count == 0) break;
                var v = r.Vars[0];
                if (v.Missing || !Under(v.Oid, root) || v.Oid == at) break;
                l.Add(v); at = v.Oid;
            }
            return l;
        }

        // the supplies and error bits as a report (Error set when the printer didn't answer SNMP at all)
        public static DeviceReport Report(IUdp udp, string host, string community, int timeoutMs)
        {
            var r = new DeviceReport { Source = "SNMP" };
            var port = Paths.TestMode && TestPort > 0 ? TestPort : 161; var version = 1;
            var first = Ask(udp, host, port, community, version, GetRequest, new[] { SysDescr }, timeoutMs);
            if (first == null) { version = 0; first = Ask(udp, host, port, community, version, GetRequest, new[] { SysDescr }, timeoutMs); }
            if (first == null) { r.Error = "The printer didn't answer SNMP (community \"" + community + "\")."; return r; }
            if (first.Vars.Count > 0 && !first.Vars[0].Missing) r.Model = first.Vars[0].Str;
            var table = Walk(udp, host, port, community, version, SuppliesEntry, 400, timeoutMs);
            var colorants = Walk(udp, host, port, community, version, ColorantValue, 64, timeoutMs).ToDictionary(v => v.Oid.Substring(ColorantValue.Length + 1), v => v.Str ?? "");
            FillSupplies(r, table, colorants);
            // 1.5: the page counter (Printer-MIB prtMarkerLifeCount of the first marker, when its unit is impressions or sheets)
            r.PagesTotal = LifeCount(Walk(udp, host, port, community, version, MarkerLifeCount, 4, timeoutMs), Walk(udp, host, port, community, version, MarkerCounterUnit, 4, timeoutMs));
            var err = Walk(udp, host, port, community, version, ErrorState, 4, timeoutMs).FirstOrDefault();
            if (err != null && err.Value is byte[]) r.Reasons.AddRange(ErrorBits((byte[])err.Value));
            return r;
        }
        // the supplies table (column.1.index = value) -> one Supply per index
        public static void FillSupplies(DeviceReport r, List<SnmpVar> table, Dictionary<string, string> colorants)
        {
            var rows = new SortedDictionary<int, Dictionary<int, SnmpVar>>();
            foreach (var v in table)
            {
                var rest = v.Oid.Substring(SuppliesEntry.Length + 1).Split('.');   // column, hrDeviceIndex, supply index
                int col, idx; if (rest.Length < 3 || !int.TryParse(rest[0], out col) || !int.TryParse(rest[2], out idx)) continue;
                Dictionary<int, SnmpVar> row; if (!rows.TryGetValue(idx, out row)) rows[idx] = row = new Dictionary<int, SnmpVar>();
                row[col] = v;
            }
            foreach (var row in rows.Values)
            {
                SnmpVar d, lvl, max, typ, col;
                row.TryGetValue(6, out d); row.TryGetValue(9, out lvl); row.TryGetValue(8, out max); row.TryGetValue(5, out typ); row.TryGetValue(3, out col);
                var type = typ != null && typ.Num.HasValue ? (int)typ.Num.Value : 0;
                // 3 toner, 4 waste toner, 5 ink, 6 ink cartridge, 7 ink ribbon, 8 waste ink, 9 opc, 21 toner cartridge... - waste boxes etc. aren't ink
                if (type != 0 && type != 3 && type != 5 && type != 6 && type != 7 && type != 21 && type != 1) continue;
                var s = new Supply { Name = d != null ? d.Str : "Supply", Kind = type == 3 || type == 21 ? "toner" : type == 0 || type == 1 ? null : "ink-cartridge" };
                s.Percent = Percent(lvl != null ? lvl.Num : null, max != null ? max.Num : null);
                string cname;
                if (col != null && col.Num.HasValue && colorants != null && colorants.TryGetValue("1." + col.Num.Value, out cname) || col != null && col.Num.HasValue && colorants != null && colorants.TryGetValue(col.Num.Value.ToString(), out cname))
                    s.Colors = Supply.GuessColors(cname);
                if (s.Colors.Count == 0) s.Colors = Supply.GuessColors(s.Name);
                r.Supplies.Add(s);
            }
        }
        // level / max as a percentage; Printer-MIB's special values: -2 unknown, -3 "some remaining"; max -1 / -2 = no maximum known
        public static int Percent(long? level, long? max)
        {
            if (!level.HasValue) return Supply.UnknownLevel;
            if (level.Value == -3) return Supply.SomeLeft;
            if (level.Value < 0) return Supply.UnknownLevel;
            if (!max.HasValue || max.Value <= 0) return level.Value <= 100 ? (int)level.Value : Supply.UnknownLevel;
            return (int)Math.Max(0, Math.Min(100, Math.Round(level.Value * 100.0 / max.Value)));
        }
        // hrPrinterDetectedErrorState (two bytes of bits) -> IPP-style reasons
        public static List<string> ErrorBits(byte[] b)
        {
            var l = new List<string>();
            if (b.Length > 0)
            {
                if ((b[0] & 0x80) != 0) l.Add("media-low"); if ((b[0] & 0x40) != 0) l.Add("media-empty"); if ((b[0] & 0x20) != 0) l.Add("toner-low");
                if ((b[0] & 0x10) != 0) l.Add("toner-empty"); if ((b[0] & 0x08) != 0) l.Add("door-open"); if ((b[0] & 0x04) != 0) l.Add("media-jam");
                if ((b[0] & 0x02) != 0) l.Add("offline"); if ((b[0] & 0x01) != 0) l.Add("service-requested");
            }
            if (b.Length > 1)
            {
                if ((b[1] & 0x80) != 0) l.Add("input-tray-missing"); if ((b[1] & 0x40) != 0) l.Add("output-tray-missing"); if ((b[1] & 0x20) != 0) l.Add("marker-supply-missing");
                if ((b[1] & 0x10) != 0) l.Add("output-area-almost-full"); if ((b[1] & 0x08) != 0) l.Add("output-area-full"); if ((b[1] & 0x04) != 0) l.Add("input-tray-empty");
            }
            return l;
        }
    }
}
