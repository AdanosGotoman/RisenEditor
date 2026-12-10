using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.World
{
    /// <summary>
    /// GENOMFLE world (.lrentdat/.node) reader/editor (move/save bytes).
    /// Ported from genome-re/android-app (g3.xcmsh.WorldFile) / desktop Genome.Core.WorldFile.
    /// </summary>
    public sealed class WorldFile
    {
        public sealed class Entity
        {
            public string Name = "";
            public byte[] Guid = new byte[16];
            public byte[] CreatorGuid = new byte[20];
            public bool HasCreatorGuid;
            public float[] World = new float[16];
            public string Mesh;
            public string Source = "";
            public int Index;
            public Span Span = new Span();
            public float[] TreeMin = new float[3];
            public float[] TreeMax = new float[3];
            public float[] NodeMin = new float[3];
            public float[] NodeMax = new float[3];
            public List<string> Classes = new List<string>();
        }

        public sealed class Span
        {
            public int Start;
            public int End;
            public int Guid;
            public int Matrix;
            public int Vis = -1;
            public bool Valid;
        }

        public string Path;
        public byte[] Src;
        public bool IsLrent;
        public List<Entity> Ents = new List<Entity>();
        public List<byte[]> Raw = new List<byte[]>();
        public List<bool> Deleted = new List<bool>();
        public List<int[]> Links = new List<int[]>();
        public List<string> Table = new List<string>();
        public Dictionary<string, int> StrIdx = new Dictionary<string, int>(StringComparer.Ordinal);
        public int CountOff;
        public int LinksBeg;
        public int LinksEnd;
        public bool Dirty;
        public bool TableChanged;
        public byte[] OrigRoot = new byte[24];

        private WorldFile(string path, byte[] data, bool isLrent)
        {
            Path = path;
            Src = data;
            IsLrent = isLrent;
        }

        public static WorldFile Open(byte[] d, string path)
        {
            if (d == null || d.Length < 22) throw new InvalidDataException("file too small");
            if (Encoding.ASCII.GetString(d, 0, 8) != "GENOMFLE") throw new InvalidDataException("old/unsupported format (need GENOMFLE)");
            bool isLrent = d.Length >= 22 && Encoding.ASCII.GetString(d, 14, 8) == "GENOMEDL";
            R r = Genome(d);
            WorldFile wf = new WorldFile(path, d, isLrent);
            if (r.Table != null)
            {
                for (int i = 0; i < r.Table.Length; i++)
                {
                    string s = r.Table[i];
                    wf.Table.Add(s);
                    if (!wf.StrIdx.ContainsKey(s)) wf.StrIdx[s] = wf.Table.Count - 1;
                }
            }
            if (isLrent)
            {
                r.Pos = 22;
                int v = r.U16();
                if (v != 0x53) throw new InvalidDataException("lrentdat version not supported: 0x" + v.ToString("X"));
                r.Skip(6); r.Str(); r.Skip(5);
                r.U16(); r.U32(); r.U16();
                int nprops = (int)r.U32();
                for (int i = 0; i < nprops; i++) { r.Str(); r.Str(); r.U16(); int sz = r.I32(); r.Skip(sz); }
                r.U16(); r.Skip(33);
            }
            else
            {
                r.Pos = 14;
                int v = r.U16();
                if (v != 0x53) throw new InvalidDataException("node version not supported: 0x" + v.ToString("X"));
            }
            List<Entity> ents = ReadEntities(r, path, isLrent);
            wf.Ents.AddRange(ents);
            wf.CountOff = r.CountOff;
            wf.LinksBeg = r.LinksStart;
            wf.LinksEnd = r.LinksEnd;
            for (int i = 0; i < r.Links.Count; i++) wf.Links.Add(new int[] { r.Links[i][0], r.Links[i][1] });
            for (int i = 0; i < ents.Count; i++)
            {
                Entity e = ents[i];
                byte[] raw = new byte[e.Span.End - e.Span.Start];
                Buffer.BlockCopy(d, e.Span.Start, raw, 0, raw.Length);
                wf.Raw.Add(raw);
                wf.Deleted.Add(false);
            }
            if (ents.Count > 0)
            {
                Entity e0 = ents[0];
                int o = e0.Span.Matrix - e0.Span.Start + 128;
                if (o + 24 <= wf.Raw[0].Length) Buffer.BlockCopy(wf.Raw[0], o, wf.OrigRoot, 0, 24);
            }
            return wf;
        }

        private static List<Entity> ReadEntities(R r, string source, bool isLrent)
        {
            int n = r.I32();
            if (n < 0 || n > 10000000) throw new InvalidDataException("bad entity count " + n);
            List<Entity> ents = new List<Entity>(Math.Max(0, n));
            r.CountOff = r.Pos - 4;
            for (int i = 0; i < n; i++)
            {
                Entity e = new Entity();
                e.Source = source;
                e.Index = i;
                e.Span.Start = r.Pos;
                e.Span.Vis = -1;
                if (isLrent) ReadLrentEntity(r, e); else ReadNodeEntity(r, e);
                e.Span.End = r.Pos;
                e.Span.Valid = true;
                ents.Add(e);
            }
            r.LinksStart = r.Pos;
            while (true)
            {
                int a = r.I32();
                int b = r.I32();
                if (a == -1) break;
                r.Links.Add(new int[] { a, b });
            }
            r.LinksEnd = r.Pos;
            return ents;
        }

        private static void ReadLrentEntity(R r, Entity e)
        {
            r.U16(); r.U16();
            bool creator = r.U8() != 0;
            if (creator)
            {
                for (int i = 0; i < 20; i++) e.CreatorGuid[i] = r.D[r.Pos + i];
                r.Skip(20);
                e.HasCreatorGuid = true;
            }
            ReadEntityCommon(r, e);
        }

        private static void ReadNodeEntity(R r, Entity e)
        {
            int hc = r.U8();
            int dp = r.U8();
            r.U16();
            bool hasCreator = r.U8() != 0;
            if (hasCreator) r.Skip(20);
            e.Span.Vis = r.Pos;
            r.Skip(24 + 60);
            ReadEntityCommon(r, e);
            if (hc != 0 && dp == 0) r.Skip(20);
        }

        private static void ReadEntityCommon(R r, Entity e)
        {
            int ev = r.U16();
            if (ev != 0x53) throw new InvalidDataException("eCEntity version unsupported: 0x" + ev.ToString("X"));
            r.U16();
            e.Span.Guid = r.Pos;
            for (int i = 0; i < 16; i++) e.Guid[i] = r.D[r.Pos + i];
            r.Skip(20);
            r.Skip(7);
            r.F32();
            r.Skip(2 + 1 + 3);
            e.Name = r.Str();
            e.Span.Matrix = r.Pos;
            for (int i = 0; i < 16; i++) e.World[i] = r.F32();
            r.Skip(64);
            ReadVec3(r, e.TreeMin); ReadVec3(r, e.TreeMax);
            r.Skip(24);
            ReadVec3(r, e.NodeMin); ReadVec3(r, e.NodeMax);
            r.Skip(32);
            r.F32(); r.U8(); r.F32(); r.U32(); r.F32(); r.Skip(2);
            int n = r.I32();
            if (n < 0 || n > 2000) throw new InvalidDataException("bad class count " + n);
            for (int i = 0; i < n; i++) ReadClass(r, e);
        }

        private static void ReadClass(R r, Entity e)
        {
            r.U16();
            r.Skip(6);
            string name = r.Str();
            e.Classes.Add(name);
            r.Skip(5);
            int end = PropsBodyEnd(r);
            if (end < r.Pos || end > r.D.Length) throw new InvalidDataException("bad class size " + name);
            r.Pos = end;
            if (r.U32() != 0xDEADC0DEu) throw new InvalidDataException("missing DEADC0DE for " + name);
        }

        private static int PropsBodyEnd(R r)
        {
            r.U16();
            long size = r.U32();
            int end = r.Pos + (int)size;
            r.U16();
            int n = (int)r.U32();
            for (int i = 0; i < n; i++) { r.Str(); r.Str(); r.U16(); int sz = r.I32(); r.Skip(sz); }
            r.U16();
            return end;
        }

        private static void ReadVec3(R r, float[] o) { o[0] = r.F32(); o[1] = r.F32(); o[2] = r.F32(); }

        public byte[] Bytes()
        {
            int[] remap = new int[Ents.Count];
            int n = 0;
            for (int i = 0; i < Ents.Count; i++) { if (Deleted[i]) remap[i] = -1; else remap[i] = n++; }
            MemoryStream outMs = new MemoryStream(Src.Length + 4096);
            outMs.Write(Src, 0, CountOff);
            WriteI32(outMs, n);
            for (int i = 0; i < Ents.Count; i++) if (!Deleted[i]) { byte[] b = Raw[i]; outMs.Write(b, 0, b.Length); }
            for (int li = 0; li < Links.Count; li++)
            {
                int[] l = Links[li];
                int a = (l[0] >= 0 && l[0] < remap.Length) ? remap[l[0]] : -1;
                int b = (l[1] >= 0 && l[1] < remap.Length) ? remap[l[1]] : -1;
                if (a < 0 || b < 0) continue;
                WriteI32(outMs, a); WriteI32(outMs, b);
            }
            WriteI32(outMs, -1); WriteI32(outMs, -1);
            int tabOld = (int)ReadU32(Src, 10);
            if (LinksEnd < tabOld) outMs.Write(Src, LinksEnd, tabOld - LinksEnd);
            int tabNew = (int)outMs.Length;
            if (TableChanged)
            {
                WriteU32(outMs, 0xDEADBEEF);
                outMs.WriteByte(1);
                WriteU32(outMs, (uint)Table.Count);
                for (int ti = 0; ti < Table.Count; ti++)
                {
                    string ts = Table[ti] ?? string.Empty;
                    byte[] sb = Encoding.GetEncoding(1252).GetBytes(ts);
                    WriteU16(outMs, (ushort)sb.Length);
                    outMs.Write(sb, 0, sb.Length);
                }
                int p = tabOld + 4;
                if (p < Src.Length && (Src[p] & 0xFF) != 0)
                {
                    int ns = ReadI32(Src, p + 1); p += 5;
                    for (int i = 0; i < ns && p + 2 <= Src.Length; i++) { int ln = ReadU16(Src, p); p += 2 + ln; }
                }
                else { p = Math.Min(Src.Length, p + 1); }
                if (p < Src.Length) outMs.Write(Src, p, Src.Length - p);
            }
            else
            {
                outMs.Write(Src, tabOld, Src.Length - tabOld);
            }
            byte[] result = outMs.ToArray();
            WriteU32(result, 10, (uint)tabNew);
            return result;
        }

        private static R Genome(byte[] d)
        {
            R r = new R(d);
            if (d.Length >= 22 && Encoding.ASCII.GetString(d, 0, 8) == "GENOMFLE")
            {
                int deadbeef = (int)ReadU32(d, 10);
                r.Table = ReadStringTable(d, deadbeef);
            }
            return r;
        }

        private static string[] ReadStringTable(byte[] d, int off)
        {
            try
            {
                if (off < 0 || off + 5 > d.Length) return new string[0];
                if (ReadU32(d, off) != 0xDEADBEEFu) return new string[0];
                int p = off + 4;
                int flag = d[p++] & 0xFF;
                if (flag == 0) return new string[0];
                int n = ReadI32(d, p); p += 4;
                if (n < 0 || n > 500000) return new string[0];
                string[] t = new string[n];
                for (int i = 0; i < n; i++)
                {
                    int len = ReadU16(d, p); p += 2;
                    if (p + len > d.Length) { t[i] = ""; p = d.Length; break; }
                    t[i] = Encoding.GetEncoding(1252).GetString(d, p, len);
                    p += len;
                }
                return t;
            }
            catch { return new string[0]; }
        }

        private static void WriteI32(MemoryStream s, int v)
        {
            s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)((v >> 8) & 0xFF)); s.WriteByte((byte)((v >> 16) & 0xFF)); s.WriteByte((byte)((v >> 24) & 0xFF));
        }
        private static void WriteU32(MemoryStream s, uint v)
        {
            s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)((v >> 8) & 0xFF)); s.WriteByte((byte)((v >> 16) & 0xFF)); s.WriteByte((byte)((v >> 24) & 0xFF));
        }
        private static void WriteU16(MemoryStream s, ushort v)
        {
            s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)((v >> 8) & 0xFF));
        }
        private static uint ReadU32(byte[] d, int o)
        {
            return (uint)(d[o] & 0xFF) | ((uint)(d[o + 1] & 0xFF) << 8) | ((uint)(d[o + 2] & 0xFF) << 16) | ((uint)(d[o + 3] & 0xFF) << 24);
        }
        private static int ReadI32(byte[] d, int o) { return (int)ReadU32(d, o); }
        private static int ReadU16(byte[] d, int o) { return (d[o] & 0xFF) | ((d[o + 1] & 0xFF) << 8); }
        private static void WriteU32(byte[] d, int o, uint v)
        {
            d[o] = (byte)(v & 0xFF); d[o + 1] = (byte)((v >> 8) & 0xFF); d[o + 2] = (byte)((v >> 16) & 0xFF); d[o + 3] = (byte)((v >> 24) & 0xFF);
        }

        private sealed class R
        {
            public readonly byte[] D;
            public int Pos;
            public int CountOff;
            public int LinksStart;
            public int LinksEnd;
            public string[] Table;
            public readonly List<int[]> Links = new List<int[]>();

            public R(byte[] d) { D = d; }
            public int U8() { return D[Pos++] & 0xFF; }
            public int U16() { int v = (D[Pos] & 0xFF) | ((D[Pos + 1] & 0xFF) << 8); Pos += 2; return v; }
            public uint U32() { uint v = (uint)(D[Pos] & 0xFF) | ((uint)(D[Pos + 1] & 0xFF) << 8) | ((uint)(D[Pos + 2] & 0xFF) << 16) | ((uint)(D[Pos + 3] & 0xFF) << 24); Pos += 4; return v; }
            public int I32() { return (int)U32(); }
            public float F32() { float f = BitConverter.ToSingle(D, Pos); Pos += 4; return f; }
            public void Skip(int n) { Pos += n; }
            public string Str()
            {
                if (Table != null)
                {
                    int idx = U16();
                    if (idx >= 0 && idx < Table.Length) return Table[idx] ?? "";
                    return "";
                }
                int len = U16();
                if (len < 0 || Pos + len > D.Length) { Pos = D.Length; return ""; }
                string s = Encoding.GetEncoding(1252).GetString(D, Pos, len);
                Pos += len;
                return s;
            }
        }
    }
}
