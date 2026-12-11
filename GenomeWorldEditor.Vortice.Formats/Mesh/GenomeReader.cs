using System;
using System.Collections.Generic;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    internal sealed class GProperty
    {
        public readonly string Type;
        public readonly byte[] Value;
        public readonly int ValueOffset;
        public int NameIdx = -1;
        public int TypeIdx = -1;
        public int PropVer = 0;
        public int RecordOffset = -1;
        public int RecordEnd = -1;
        public GProperty(string type, byte[] value, int valueOffset = -1) { Type = type; Value = value; ValueOffset = valueOffset; }
    }

    internal sealed class GPropertyObject
    {
        public string ClassName = string.Empty;
        public string ObjectName = string.Empty;
        public int ObjVersion;
        public int ClassVersion;
        public long End;
        public int PropsStart = -1;
        public int PropsEnd = -1;
        public int PropsVer = 0;
        public int BodyStart = -1;
        public int PropObjSizeOffset = -1;
        public int PropObjSizeStart = -1;
        public int ClassSizeOffset = -1;
        public int ClassStart = -1;
        public int ClassEnd = -1;
        public bool HasTable = false;
        public readonly Dictionary<string, GProperty> Properties = new Dictionary<string, GProperty>();
        public GProperty? Get(string name) { Properties.TryGetValue(name, out var p); return p; }
    }

    /// <summary>Minimal GENOMFLE + bCAccessorPropertyObject reader (ported from Android GenomeReader).</summary>
    internal sealed class GenomeReader
    {
        public readonly byte[] Data;
        public int Pos;
        public readonly int PayloadStart;
        public readonly int PayloadEnd;
        public List<string>? Table;
        public int LastStringIdx = -1;

        public GenomeReader(byte[] data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            List<string>? table = null;
            int payloadStart = 0;
            int payloadEnd = data.Length;

            if (data.Length >= 14 && Ascii(data, 0, 8) == "GENOMFLE")
            {
                int tableOffset = ReadInt32At(data, 10);
                payloadStart = 14;
                payloadEnd = tableOffset;
                if (payloadEnd < payloadStart || payloadEnd > data.Length)
                    throw new ArgumentException("GENOMFLE string table offset out of range");
                int p = tableOffset;
                if (ReadInt32At(data, p) != unchecked((int)0xDEADBEEF)) throw new ArgumentException("GENOMFLE string table magic mismatch");
                p += 4;
                int flag = data[p++] & 0xff;
                table = new List<string>();
                if (flag != 0)
                {
                    int count = ReadInt32At(data, p);
                    p += 4;
                    if (count < 0 || count > data.Length) throw new ArgumentException("GENOMFLE string table count");
                    for (int i = 0; i < count; i++)
                    {
                        int len = ReadU16At(data, p);
                        p += 2;
                        if (p + len > data.Length) throw new ArgumentException("GENOMFLE string table truncated");
                        table.Add(Encoding.Latin1.GetString(data, p, len));
                        p += len;
                    }
                }
            }

            Table = table;
            PayloadStart = payloadStart;
            PayloadEnd = payloadEnd;
            Pos = payloadStart;
        }

        public GPropertyObject? ReadObject()
        {
            ReadU16();
            if (ReadByte() == 0) return null;
            ReadU16();
            ReadByte();
            string className = ReadString();
            ReadU16();
            ReadByte();
            int objVersion = ReadU16();
            int propSysVersion = ReadU16();
            int sizeOffset = Pos;
            long size = ReadU32();
            int sizeStart = Pos;
            if (propSysVersion < 81) ReadString();
            if (propSysVersion < 82) Skip(20);
            size -= (Pos - sizeStart);
            long end = Pos + size;
            if (end < Pos) end = Pos;
            if (end > PayloadEnd) end = PayloadEnd;
            var o = new GPropertyObject();
            o.ClassName = className;
            o.ObjVersion = objVersion;
            o.End = end;
            o.HasTable = (Table != null);
            o.PropObjSizeOffset = sizeOffset;
            o.PropObjSizeStart = sizeStart;
            o.PropsStart = Pos;
            try { ReadProperties(o, end); } catch { Pos = (int)Math.Min(end, PayloadEnd); }
            o.PropsEnd = Pos;
            if (Pos + 2 <= end) { try { o.ClassVersion = ReadU16(); } catch { } }
            else Pos = (int)Math.Min(end, PayloadEnd);
            return o;
        }

        public void ReadProperties(GPropertyObject o) { ReadProperties(o, PayloadEnd); }

        public void ReadProperties(GPropertyObject o, long limit)
        {
            o.PropsVer = ReadU16();
            long count = ReadU32();
            if (count < 0 || count > 100000) count = Math.Max(0, Math.Min(count, 100000));
            for (int i = 0; i < count; i++)
            {
                if (Pos + 4 > limit) break;
                int recStart = Pos;
                string name; string type; int nameIdx; int typeIdx;
                try { name = ReadString(); nameIdx = LastStringIdx; type = ReadString(); typeIdx = LastStringIdx; }
                catch { break; }
                if (Pos + 6 > limit) break;
                int propVer = ReadU16();
                int size = ReadInt();
                if (size < 0 || Pos + size > limit)
                {
                    if (size > 0 && Pos < limit)
                    {
                        int can = (int)Math.Min(size, limit - Pos);
                        int valueOffset = Pos;
                        byte[] value = new byte[can];
                        Buffer.BlockCopy(Data, Pos, value, 0, can);
                        Pos += can;
                        var p = new GProperty(type, value, valueOffset) { NameIdx = nameIdx, TypeIdx = typeIdx, PropVer = propVer, RecordOffset = recStart, RecordEnd = Pos };
                        o.Properties[name] = p;
                    }
                    break;
                }
                int valueOffset2 = Pos;
                byte[] value2 = new byte[size];
                Buffer.BlockCopy(Data, Pos, value2, 0, size);
                Pos += size;
                var p2 = new GProperty(type, value2, valueOffset2) { NameIdx = nameIdx, TypeIdx = typeIdx, PropVer = propVer, RecordOffset = recStart, RecordEnd = Pos };
                o.Properties[name] = p2;
            }
        }

        public void ReadResourceTail()
        {
            int v = ReadU16();
            if (v >= 0x17) ReadU32();
            if (v < 0x1E && ReadU16() > 1) ReadByte();
        }

        public int ArrayCount()
        {
            ReadByte();
            int count = ReadInt();
            if (count < 0 || count > 100_000_000) throw new ArgumentException("array count");
            return count;
        }

        public string ReadString()
        {
            if (Table != null)
            {
                int index = ReadU16();
                LastStringIdx = index;
                if (index < 0 || index >= Table.Count) return "";
                return Table[index];
            }
            LastStringIdx = -1;
            int len = ReadU16();
            Need(len);
            string s = Encoding.Latin1.GetString(Data, Pos, len);
            Pos += len;
            return s;
        }

        public int ReadByte() { Need(1); return Data[Pos++] & 0xff; }
        public int ReadU16() { Need(2); int v = (Data[Pos] & 0xff) | ((Data[Pos + 1] & 0xff) << 8); Pos += 2; return v; }
        public long ReadU32() { Need(4); long v = (Data[Pos] & 0xffL) | ((Data[Pos + 1] & 0xffL) << 8) | ((Data[Pos + 2] & 0xffL) << 16) | ((Data[Pos + 3] & 0xffL) << 24); Pos += 4; return v; }
        public int ReadInt() { return unchecked((int)ReadU32()); }
        public float ReadFloat() { return BitConverter.Int32BitsToSingle(ReadInt()); }
        public void Skip(long n) { if (n < 0 || Pos + n > PayloadEnd) throw new ArgumentException("skip out of range"); Pos += (int)n; }
        public void Need(int n) { if (n < 0 || Pos + n > PayloadEnd) throw new ArgumentException("truncated data"); }
        public void Seek(int p) { if (p < 0 || p > PayloadEnd) throw new ArgumentException("seek out of range"); Pos = p; }
        public bool IsGenomFile() { return Table != null; }

        static string Ascii(byte[] d, int off, int len) => Encoding.ASCII.GetString(d, off, len);
        static int ReadU16At(byte[] d, int p) { if (p + 2 > d.Length) throw new ArgumentException("truncated"); return (d[p] & 0xff) | ((d[p + 1] & 0xff) << 8); }
        static int ReadInt32At(byte[] d, int p) { if (p + 4 > d.Length) throw new ArgumentException("truncated"); return (d[p] & 0xff) | ((d[p + 1] & 0xff) << 8) | ((d[p + 2] & 0xff) << 16) | (d[p + 3] << 24); }
    }
}
