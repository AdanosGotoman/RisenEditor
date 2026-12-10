using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Pak
{
    /// <summary>
    /// Read-only Gothic 3 G3V0 archive reader (.pak/.p00/.p01/.mod).
    /// Ported from genome-re/android-pak (g3.pak.Pak / PakViewer).
    /// </summary>
    public sealed class G3PakArchive
    {
        public sealed class Entry
        {
            public string Name = string.Empty;
            public long Offset;
            public long PackedSize;
            public long Size;
            public uint Encryption;
            public uint Compression; // 0 = stored, 2 = zlib
            public string Source = string.Empty;
        }

        public readonly List<Entry> Entries = new List<Entry>();
        public readonly List<string> Log = new List<string>();

        public static G3PakArchive Read(byte[] data)
        {
            return Read(data, null);
        }

        public static G3PakArchive Read(string path)
        {
            using (var fs = File.OpenRead(path))
                return Read(fs, null);
        }

        public static G3PakArchive Read(Stream stream, List<string> log)
        {
            // Read header first (0x60 bytes is enough for G3V0 offsets)
            int headerLen = (int)Math.Min(stream.Length, 0x60);
            stream.Seek(0, SeekOrigin.Begin);
            byte[] header = ReadExactly(stream, headerLen);
            ValidateHeader(header, log ?? new List<string>());

            ulong dirOff = BitConverter.ToUInt64(header, 32);
            ulong dirEnd = BitConverter.ToUInt64(header, 48);
            long end = (long)Math.Max(dirEnd, 0x60);
            if (end > stream.Length) end = stream.Length;
            byte[] buf = new byte[end];
            Buffer.BlockCopy(header, 0, buf, 0, header.Length);
            if (end > header.Length)
            {
                stream.Seek(header.Length, SeekOrigin.Begin);
                ReadExactlyTo(stream, buf, header.Length, (int)(end - header.Length));
            }
            return Read(buf, log);
        }

        private static void ReadExactlyTo(Stream s, byte[] buf, int off, int len)
        {
            int nread = 0;
            while (nread < len)
            {
                int n = s.Read(buf, off + nread, len - nread);
                if (n <= 0) throw new EndOfStreamException("unexpected EOF in PAK");
                nread += n;
            }
        }

        private static void ValidateHeader(byte[] data, List<string> outLog)
        {
            if (data == null || data.Length < 48) throw new ArgumentException("truncated PAK header");
            uint magic = BitConverter.ToUInt32(data, 0);
            string magicText = Encoding.ASCII.GetString(data, 4, 4);
            if (magic != 305419896u || magicText != "G3V0") throw new InvalidDataException("not a G3V0 PAK");
            outLog.Add("magic=0x" + magic.ToString("X8") + " text='" + magicText + "'");
        }

        public static G3PakArchive Read(byte[] data, List<string> log)
        {
            List<string> outLog = log ?? new List<string>();
            if (data == null || data.Length < 48)
                throw new ArgumentException("truncated PAK header");

            outLog.Add("PAK input bytes=" + data.Length);
            outLog.Add("magic=" + Ascii(data, 4, 4));
            outLog.Add("version=" + ReadU32(data, 0));
            outLog.Add("revision=" + ReadU32(data, 8));
            outLog.Add("header encryption=" + ReadU32(data, 12));
            outLog.Add("header compression=" + ReadU32(data, 16));
            outLog.Add("reserved=" + ReadU32(data, 20));

            if (Ascii(data, 4, 4) != "G3V0")
                throw new InvalidDataException("not a G3V0 archive");

            ulong offsetFiles = ReadU64(data, 24);
            ulong dirOff = ReadU64(data, 32);
            ulong volumeSize = ReadU64(data, 40);
            ulong dirEnd = volumeSize;
            outLog.Add("offsetFiles=" + offsetFiles + " offsetDirectories=" + dirOff + " volumeSize=" + volumeSize);

            if (dirOff > (ulong)data.Length || dirEnd < dirOff || dirEnd > (ulong)data.Length)
                throw new InvalidDataException("PAK directory offset out of range");

            G3PakArchive pak = new G3PakArchive();
            pak.Log.AddRange(outLog);
            Cursor c = new Cursor(data, (int)dirOff, (int)dirEnd);
            ReadDir(c, pak.Entries, 0, pak.Log);
            pak.Log.Add("directory read done entries=" + pak.Entries.Count);
            return pak;
        }

        public byte[] ReadEntry(Entry e, byte[] archiveData)
        {
            if (e.Encryption != 0)
                throw new NotSupportedException("encrypted PAK entry not supported: " + e.Name);
            if (e.Offset < 0 || e.PackedSize < 0 || e.Offset + e.PackedSize > archiveData.Length)
                throw new InvalidDataException("entry data out of range");

            byte[] src = new byte[(int)e.PackedSize];
            Buffer.BlockCopy(archiveData, (int)e.Offset, src, 0, src.Length);
            return DecodeEntry(e, src);
        }

        public byte[] ReadEntry(Entry e, Stream stream)
        {
            if (e.Encryption != 0)
                throw new NotSupportedException("encrypted PAK entry not supported: " + e.Name);
            if (e.Offset < 0 || e.PackedSize < 0) throw new InvalidDataException("entry data out of range");
            if (stream.CanSeek && e.Offset + e.PackedSize > stream.Length) throw new InvalidDataException("entry data out of range");
            stream.Seek(e.Offset, SeekOrigin.Begin);
            byte[] src = ReadExactly(stream, (int)e.PackedSize);
            return DecodeEntry(e, src);
        }

        public byte[] ReadEntry(Entry e, string archivePath)
        {
            using (var fs = File.OpenRead(archivePath))
                return ReadEntry(e, fs);
        }

        public byte[] ReadEntry(Entry e, string[] archivePaths)
        {
            if (archivePaths == null || archivePaths.Length == 0) throw new ArgumentException("archivePaths");
            if (archivePaths.Length == 1) return ReadEntry(e, archivePaths[0]);
            using (var ms = new MultiFileStream(archivePaths))
                return ReadEntry(e, ms);
        }

        private static byte[] DecodeEntry(Entry e, byte[] src)
        {
            if (e.Compression == 0) return src;
            if (e.Compression != 2) throw new NotSupportedException("unknown compression " + e.Compression);
            if (e.Size < 0 || e.Size > int.MaxValue) throw new InvalidDataException("entry size too large");
            return InflateZlib(src, (int)e.Size);
        }

        private static byte[] ReadExactly(Stream s, int len)
        {
            byte[] buf = new byte[len];
            int off = 0;
            while (off < len)
            {
                int n = s.Read(buf, off, len - off);
                if (n <= 0) throw new EndOfStreamException("unexpected EOF in PAK entry");
                off += n;
            }
            return buf;
        }

        public Entry Find(string name)
        {
            string n = Normalize(name);
            for (int i = 0; i < Entries.Count; i++)
            {
                if (string.Equals(Entries[i].Name, n, StringComparison.OrdinalIgnoreCase))
                    return Entries[i];
            }
            return null;
        }

        private static void ReadDir(Cursor c, List<Entry> entries, int depth, List<string> log)
        {
            if (depth > 64) throw new InvalidDataException("PAK directory too deep");
            c.Skip(24); // FILETIME x3
            c.ReadU64(); // reserved
            uint attr = c.ReadU32();
            if ((attr & 0x10u) == 0) throw new InvalidDataException("expected PAK directory");
            string dirName = Normalize(c.ReadString());
            log.Add("DIR depth=" + depth + " name='" + dirName + "' attr=" + attr);

            uint dirs = c.ReadU32();
            if (dirs > 1000000u) throw new InvalidDataException("directory count");
            log.Add("DIRS name='" + dirName + "' count=" + dirs);
            for (uint i = 0; i < dirs; i++)
                ReadDir(c, entries, depth + 1, log);

            uint files = c.ReadU32();
            if (files > 10000000u) throw new InvalidDataException("file count");
            log.Add("FILES name='" + dirName + "' count=" + files);
            for (uint i = 0; i < files; i++)
            {
                c.Skip(24);
                c.ReadU64();
                c.ReadU32(); // attributes
                Entry e = new Entry();
                e.Offset = (long)c.ReadU64();
                e.PackedSize = (long)c.ReadU64();
                e.Size = (long)c.ReadU64();
                e.Encryption = c.ReadU32();
                e.Compression = c.ReadU32();
                e.Name = Normalize(c.ReadString());
                e.Source = c.ReadString();
                log.Add("FILE name='" + e.Name + "' size=" + e.Size + " packed=" + e.PackedSize +
                        " offset=" + e.Offset + " comp=" + CompName(e.Compression) + " enc=" + e.Encryption +
                        " source='" + e.Source + "'");
                entries.Add(e);
            }
        }

        private static byte[] InflateZlib(byte[] src, int expectedSize)
        {
            if (src == null || src.Length < 2)
                throw new InvalidDataException("zlib stream too short");

            // Zlib header: CMF/FLG (2 bytes). Optional DICT not supported.
            byte cmf = src[0];
            byte flg = src[1];
            int cm = cmf & 15;
            if (cm != 8)
                throw new InvalidDataException("unsupported zlib compression method: " + cm);
            if ((flg & 32) != 0)
                throw new NotSupportedException("zlib preset dictionary not supported");

            int offset = 2;
            byte[] output = new byte[expectedSize];
            using (MemoryStream ms = new MemoryStream(src, offset, src.Length - offset))
            using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress))
            {
                int total = 0;
                while (total < output.Length)
                {
                    int n = ds.Read(output, total, output.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (total != output.Length)
                    throw new InvalidDataException("zlib output size mismatch: got " + total + " expected " + expectedSize);
            }
            return output;
        }

        private static string CompName(uint c)
        {
            if (c == 0) return "stored";
            if (c == 2) return "zlib";
            return "unknown(" + c + ")";
        }

        private static string Normalize(string s)
        {
            if (s == null) return string.Empty;
            s = s.Replace('\\', '/');
            while (s.StartsWith("/")) s = s.Substring(1);
            while (s.EndsWith("/")) s = s.Substring(0, s.Length - 1);
            return s;
        }

        private sealed class Cursor
        {
            private readonly byte[] _d;
            private int _pos;
            private readonly int _end;

            public Cursor(byte[] d, int pos, int end)
            {
                _d = d;
                _pos = pos;
                _end = end;
            }

            private void Need(int n)
            {
                if (n < 0 || _pos + n > _end)
                    throw new InvalidDataException("PAK directory truncated");
            }

            public void Skip(long n)
            {
                if (n < 0 || _pos + n > _end)
                    throw new InvalidDataException("PAK directory truncated");
                _pos += (int)n;
            }

            public uint ReadU32()
            {
                Need(4);
                uint v = (uint)(_d[_pos] | (_d[_pos + 1] << 8) | (_d[_pos + 2] << 16) | (_d[_pos + 3] << 24));
                _pos += 4;
                return v;
            }

            public ulong ReadU64()
            {
                uint lo = ReadU32();
                uint hi = ReadU32();
                return ((ulong)hi << 32) | lo;
            }

            public string ReadString()
            {
                Need(4);
                uint len = ReadU32();
                if (len == 0) return string.Empty;
                Need((int)len + 1);
                // G3 PAK names are typically ANSI/Windows-1252; keep ISO-8859-1 compatible behavior.
                string s = Encoding.GetEncoding(1252).GetString(_d, _pos, (int)len);
                _pos += (int)len + 1;
                return s;
            }
        }

        private static uint ReadU32(byte[] d, int p)
        {
            return (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24));
        }

        private static ulong ReadU64(byte[] d, int p)
        {
            return ((ulong)ReadU32(d, p + 4) << 32) | ReadU32(d, p);
        }

        private static string Ascii(byte[] d, int off, int len)
        {
            return Encoding.ASCII.GetString(d, off, len);
        }
    }
}
