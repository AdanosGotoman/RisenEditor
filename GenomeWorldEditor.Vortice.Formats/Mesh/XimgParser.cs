using System;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Parses .ximg/._ximg: extracts DDS payload or decodes G3IMG to DDS (BGRA32).</summary>
    public sealed class XimgData
    {
        public int DataOffset;
        public int DataLength;
        public byte[] Payload = Array.Empty<byte>();
    }

    public static class XimgParser
    {
        public static XimgData Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 24) throw new InvalidDataException("ximg too small");

            // DDS directly
            if (data.Length >= 4 && ASCII(data, 0, 4) == "DDS ")
                return new XimgData { DataOffset = 0, DataLength = data.Length, Payload = data };

            // G3IMG
            if (data.Length >= 27 && ASCII(data, 22, 5) == "G3IMG")
                return new XimgData { DataOffset = 0, DataLength = data.Length, Payload = DecodeG3ImgToDds(data) };

            // legacy: blob at offset 16/20 (may be DDS)
            int dataOffset = BitConverter.ToInt32(data, 16);
            int dataLength = BitConverter.ToInt32(data, 20);
            if (dataOffset >= 0 && dataLength > 0 && dataOffset + dataLength <= data.Length)
            {
                var payload = new byte[dataLength];
                Buffer.BlockCopy(data, dataOffset, payload, 0, dataLength);
                // if payload is DDS or G3IMG decode it
                if (payload.Length >= 4 && ASCII(payload, 0, 4) == "DDS ")
                    return new XimgData { DataOffset = dataOffset, DataLength = dataLength, Payload = payload };
                if (payload.Length >= 27 && ASCII(payload, 22, 5) == "G3IMG")
                    return new XimgData { DataOffset = dataOffset, DataLength = dataLength, Payload = DecodeG3ImgToDds(payload) };
                return new XimgData { DataOffset = dataOffset, DataLength = dataLength, Payload = payload };
            }

            throw new InvalidDataException("unsupported ximg format");
        }

        public static XimgData Parse(string path) => Parse(File.ReadAllBytes(path));

        private static byte[] DecodeG3ImgToDds(byte[] data)
        {
            if (data.Length < 87) throw new InvalidDataException("ximg too small");
            int width = BitConverter.ToInt32(data, 31);
            int height = BitConverter.ToInt32(data, 35);
            int mipCount = BitConverter.ToInt32(data, 47);
            string fourCC = ASCII(data, 55, 4);
            int compression = DxtCompression(fourCC);
            if (compression == 0) throw new InvalidDataException("unsupported ximg compression: " + fourCC);
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192) throw new InvalidDataException("bad ximg size");
            int offset = 87;
            int mw = width, mh = height;
            for (int i = mipCount - 1; i > 0; i--)
            {
                offset += CompressedSize(mw, mh, compression);
                mw = Math.Max(1, mw / 2); mh = Math.Max(1, mh / 2);
                if (offset > data.Length) throw new InvalidDataException("ximg mip offset out of range");
            }
            int size = CompressedSize(width, height, compression);
            if (offset + size > data.Length) throw new InvalidDataException("ximg data truncated");
            var argb = new int[width * height];
            DecodeDXT(data, offset, width, height, compression, argb);
            // downscale large textures like Android
            if (width > 512 || height > 512)
            {
                Downscale(ref argb, ref width, ref height, 512);
            }
            return BuildDdsBgra32(width, height, argb);
        }

        private static void Downscale(ref int[] src, ref int w, ref int h, int maxTex)
        {
            int nw = w, nh = h;
            while (nw > maxTex || nh > maxTex) { nw = Math.Max(1, nw / 2); nh = Math.Max(1, nh / 2); }
            int[] dst = new int[nw * nh];
            for (int y = 0; y < nh; y++)
            {
                int sy = Math.Min(h - 1, (int)((long)y * h / nh));
                int syo = sy * w;
                int dyo = y * nw;
                for (int x = 0; x < nw; x++)
                {
                    int sx = Math.Min(w - 1, (int)((long)x * w / nw));
                    dst[dyo + x] = src[syo + sx];
                }
            }
            src = dst; w = nw; h = nh;
        }

        private static byte[] BuildDdsBgra32(int width, int height, int[] argb)
        {
            // Minimal DDS with uncompressed BGRA8
            byte[] dds = new byte[128 + width * height * 4];
            void W32(int o, uint v) { BitConverter.GetBytes(v).CopyTo(dds, o); }
            W32(0, 0x20534444); // DDS 
            W32(4, 124); // header size
            W32(8, 0x1 | 0x2 | 0x4 | 0x1000); // CAPS|HEIGHT|WIDTH|PIXELFORMAT
            W32(12, (uint)height);
            W32(16, (uint)width);
            W32(20, (uint)(width * 4)); // pitch
            W32(76, 32); // pf size
            W32(80, 0x41); // DDPF_RGB | DDPF_ALPHAPIXELS
            W32(88, 32); // bitcount
            W32(92, 0x00FF0000); // R mask
            W32(96, 0x0000FF00); // G mask
            W32(100, 0x000000FF); // B mask
            W32(104, 0xFF000000); // A mask
            W32(108, 0x1000); // CAPS_TEXTURE
            int p = 128;
            for (int i = 0; i < argb.Length; i++)
            {
                int c = argb[i]; // ARGB
                dds[p++] = (byte)(c & 0xFF);       // B
                dds[p++] = (byte)((c >> 8) & 0xFF);  // G
                dds[p++] = (byte)((c >> 16) & 0xFF); // R
                dds[p++] = (byte)((c >> 24) & 0xFF); // A
            }
            return dds;
        }

        private static int DxtCompression(string fourCC)
        {
            if (fourCC == "DXT1") return 1;
            if (fourCC == "DXT3") return 3;
            if (fourCC == "DXT5") return 5;
            return 0;
        }
        private static int CompressedSize(int w, int h, int comp) => ((w + 3) / 4) * ((h + 3) / 4) * (comp == 1 ? 8 : 16);

        private static void DecodeDXT(byte[] data, int off, int w, int h, int comp, int[] output)
        {
            int bw = (w + 3) / 4, bh = (h + 3) / 4;
            int pos = off;
            int[] colors = new int[16];
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (comp == 1) { DecodeDXT1Block(data, pos, colors); pos += 8; }
                    else if (comp == 3) { DecodeDXT3Block(data, pos, colors); pos += 16; }
                    else { DecodeDXT5Block(data, pos, colors); pos += 16; }
                    for (int py = 0; py < 4; py++)
                    {
                        int yy = by * 4 + py; if (yy >= h) continue;
                        for (int px = 0; px < 4; px++)
                        {
                            int xx = bx * 4 + px; if (xx >= w) continue;
                            output[yy * w + xx] = colors[py * 4 + px];
                        }
                    }
                }
            }
        }

        private static int Rgb565(int c)
        {
            int r = ((c >> 11) & 0x1f); r = (r << 3) | (r >> 2);
            int g = ((c >> 5) & 0x3f); g = (g << 2) | (g >> 4);
            int b = (c & 0x1f); b = (b << 3) | (b >> 2);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }
        private static int LerpColor(int c0, int c1, int num, int den)
        {
            int r = (((c0 >> 16) & 0xff) * (den - num) + ((c1 >> 16) & 0xff) * num) / den;
            int g = (((c0 >> 8) & 0xff) * (den - num) + ((c1 >> 8) & 0xff) * num) / den;
            int b = ((c0 & 0xff) * (den - num) + (c1 & 0xff) * num) / den;
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
        }
        private static void DecodeDXT1Block(byte[] d, int p, int[] output)
        {
            int c0 = (d[p] & 0xff) | ((d[p + 1] & 0xff) << 8);
            int c1 = (d[p + 2] & 0xff) | ((d[p + 3] & 0xff) << 8);
            int bits = (d[p + 4] & 0xff) | ((d[p + 5] & 0xff) << 8) | ((d[p + 6] & 0xff) << 16) | ((d[p + 7] & 0xff) << 24);
            int[] c = new int[4];
            c[0] = Rgb565(c0); c[1] = Rgb565(c1);
            if (c0 > c1) { c[2] = LerpColor(c[0], c[1], 1, 3); c[3] = LerpColor(c[0], c[1], 2, 3); }
            else { c[2] = LerpColor(c[0], c[1], 1, 2); c[3] = 0x00000000; }
            for (int i = 0; i < 16; i++) output[i] = c[(bits >> (2 * i)) & 3];
        }
        private static void DecodeDXT3Block(byte[] d, int p, int[] output)
        {
            DecodeDXT1Color(d, p + 8, output, false);
            for (int i = 0; i < 16; i++)
            {
                int ab = d[p + (i / 2)] & 0xff;
                int a = (i % 2 == 0 ? (ab & 0x0f) : ((ab >> 4) & 0x0f)) * 17;
                output[i] = (a << 24) | (output[i] & 0x00FFFFFF);
            }
        }
        private static void DecodeDXT5Block(byte[] d, int p, int[] output)
        {
            int a0 = d[p] & 0xff, a1 = d[p + 1] & 0xff;
            long alphaBits = 0;
            for (int i = 0; i < 6; i++) alphaBits |= ((long)(d[p + 2 + i] & 0xff)) << (8 * i);
            int[] a = new int[8];
            a[0] = a0; a[1] = a1;
            if (a0 > a1) { for (int i = 2; i < 8; i++) a[i] = ((8 - i) * a0 + (i - 1) * a1) / 7; }
            else { for (int i = 2; i < 6; i++) a[i] = ((6 - i) * a0 + (i - 1) * a1) / 5; a[6] = 0; a[7] = 255; }
            DecodeDXT1Color(d, p + 8, output, true);
            for (int i = 0; i < 16; i++)
            {
                int ai = (int)((alphaBits >> (3 * i)) & 7);
                output[i] = (a[ai] << 24) | (output[i] & 0x00FFFFFF);
            }
        }
        private static void DecodeDXT1Color(byte[] d, int p, int[] output, bool forceFourColor)
        {
            int c0 = (d[p] & 0xff) | ((d[p + 1] & 0xff) << 8);
            int c1 = (d[p + 2] & 0xff) | ((d[p + 3] & 0xff) << 8);
            int bits = (d[p + 4] & 0xff) | ((d[p + 5] & 0xff) << 8) | ((d[p + 6] & 0xff) << 16) | ((d[p + 7] & 0xff) << 24);
            int[] c = new int[4];
            c[0] = Rgb565(c0); c[1] = Rgb565(c1);
            if (forceFourColor || c0 > c1) { c[2] = LerpColor(c[0], c[1], 1, 3); c[3] = LerpColor(c[0], c[1], 2, 3); }
            else { c[2] = LerpColor(c[0], c[1], 1, 2); c[3] = c[1]; }
            for (int i = 0; i < 16; i++) output[i] = c[(bits >> (2 * i)) & 3];
        }

        private static string ASCII(byte[] d, int off, int len)
        {
            if (off < 0 || off + len > d.Length) return "";
            return Encoding.ASCII.GetString(d, off, len);
        }
    }
}
