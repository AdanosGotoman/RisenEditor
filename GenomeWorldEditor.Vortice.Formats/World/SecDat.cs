using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.World
{
/// <summary>.secdat/.sec reader: node and lrentdat file lists (plain or GENOMFLE-wrapped).</summary>
public sealed class SecDat
{
    public readonly List<string> NodeFiles = new List<string>();
    public readonly List<string> LrentdatFiles = new List<string>();
    public int Version;

    public static SecDat Read(byte[] data)
    {
        var r = new R(data);
        if (r.HasMagic("GENOMFLE"))
        {
            r.Pos = 8;
            r.U16();
            int deadbeefOffset = r.I32();
            var st = ReadStringTable(data, deadbeefOffset + 4);
            r.Pos = 14;
            var s = new SecDat { Version = r.U16() };
            int lrentdatCount = r.I32();
            int nodeCount = r.I32();
            if (lrentdatCount < 0 || lrentdatCount > 1_000_000) throw new InvalidDataException(string.Format("bad lrentdatCount={0}", lrentdatCount));
            if (nodeCount < 0 || nodeCount > 1_000_000) throw new InvalidDataException(string.Format("bad nodeCount={0}", nodeCount));
            for (int i = 0; i < lrentdatCount; i++) s.LrentdatFiles.Add(ReadEntry(r, st));
            for (int i = 0; i < nodeCount; i++) s.NodeFiles.Add(ReadEntry(r, st));
            return s;
        }
        var raw = new SecDat { Version = r.U16() };
        int lc = r.I32();
        int nc = r.I32();
        if (lc < 0 || lc > 1_000_000) throw new InvalidDataException(string.Format("bad lrentdatCount={0}", lc));
        if (nc < 0 || nc > 1_000_000) throw new InvalidDataException(string.Format("bad nodeCount={0}", nc));
        for (int i = 0; i < lc; i++) raw.LrentdatFiles.Add(r.EntryRaw());
        for (int i = 0; i < nc; i++) raw.NodeFiles.Add(r.EntryRaw());
        return raw;
    }

    private static string[] ReadStringTable(byte[] data, int off)
    {
        if (off < 0 || off + 5 > data.Length) return new string[0];
        var r = new R(data) { Pos = off };
        bool active = r.U8() != 0;
        if (!active) return new string[0];
        int count = r.I32();
        if (count < 0 || count > 1_000_000) return new string[0];
        var st = new string[count];
        for (int i = 0; i < count; i++)
        {
            int len = r.U16();
            if (len < 0 || r.Pos + len > data.Length)
            {
                st[i] = "";
                r.Pos = Math.Min(data.Length, r.Pos + Math.Max(0, len));
                continue;
            }
            st[i] = Encoding.GetEncoding(1252).GetString(data, r.Pos, len);
            r.Pos += len;
        }
        return st;
    }

    private static string ReadEntry(R r, string[] st)
    {
        int idx = r.U16();
        return idx >= 0 && idx < st.Length && st[idx] != null ? st[idx] : "";
    }

    private sealed class R
    {
        private readonly byte[] _d;
        public int Pos;
        public R(byte[] d) { _d = d; }
        public bool HasMagic(string m)
        {
            if (_d.Length < m.Length) return false;
            for (int i = 0; i < m.Length; i++) if (_d[i] != (byte)m[i]) return false;
            return true;
        }
        public int U8() => _d[Pos++] & 0xff;
        public int U16() { int v = (_d[Pos] & 0xff) | ((_d[Pos + 1] & 0xff) << 8); Pos += 2; return v; }
        public int I32() { int v = (_d[Pos] & 0xff) | ((_d[Pos + 1] & 0xff) << 8) | ((_d[Pos + 2] & 0xff) << 16) | (_d[Pos + 3] << 24); Pos += 4; return v; }
        public string EntryRaw()
        {
            int len = U16();
            if (len < 0 || Pos + len > _d.Length) throw new InvalidDataException(string.Format("bad entry len={0} pos={1}", len, Pos - 2));
            string s = Encoding.GetEncoding(1252).GetString(_d, Pos, len);
            Pos += len;
            return s;
        }
    }
}
}
