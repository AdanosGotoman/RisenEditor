using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Pure-data .xcmsh parser (ported from XMSHLoader), no engine/runtime deps.</summary>
    public sealed class XmshData
    {
        public sealed class SubMesh
        {
            public string MaterialName = string.Empty;
            public readonly List<float> Positions = new List<float>(); // xyz xyz ...
            public readonly List<float> Uvws = new List<float>();      // uvw uvw ...
            public readonly List<uint> Indices = new List<uint>();
        }

        public readonly List<SubMesh> SubMeshes = new List<SubMesh>();
    }

    public static class XmshParser
    {
        public static XmshData Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using (var ms = new MemoryStream(data, false))
            using (var br = new BinaryReader(ms))
            {
                return Parse(br);
            }
        }

        public static XmshData Parse(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var br = new BinaryReader(fs))
            {
                return Parse(br);
            }
        }

        private static XmshData Parse(BinaryReader bReader)
        {
            XmshData result = new XmshData();
            List<List<float[]>> verts = new List<List<float[]>>();
            List<List<float[]>> tverts = new List<List<float[]>>();
            List<List<uint>> faces = new List<List<uint>>();
            List<int> vcounts = new List<int>();
            List<int> icounts = new List<int>();
            List<string> matnames = new List<string>();

            Skip(bReader, 70);
            int vd = bReader.ReadInt32();
            Skip(bReader, 53);
            int numSubMeshes = bReader.ReadInt32();
            if (numSubMeshes <= 0 || numSubMeshes > 10000)
            {
                // fallback: scan for "Material" occurrences
                bReader.BaseStream.Position = 0;
                int matCount = CountPattern(bReader, 77, 97, 116, 101, 114, 105, 97, 108);
                if (matCount > 0 && matCount < 10000)
                {
                    numSubMeshes = matCount;
                }
                else
                {
                    bReader.BaseStream.Position = 0;
                    var fallback = ParseByScan(bReader);
                    if (fallback.SubMeshes.Count > 0) return fallback;
                }
            }
            for (int h = 0; h < numSubMeshes; h++)
            {
                verts.Add(new List<float[]>());
                tverts.Add(new List<float[]>());
                faces.Add(new List<uint>());
                SeekPattern(bReader, vd, 77, 97, 116, 101, 114, 105, 97, 108); // "Material"
                Skip(bReader, 20);
                short len = Math.Abs(bReader.ReadInt16());
                byte[] namebs = bReader.ReadBytes(len);
                string name = Encoding.ASCII.GetString(namebs);
                matnames.Add(name);
                SeekPattern(bReader, vd, 73, 110, 100, 101, 120, 67, 111, 117, 110, 116); // "IndexCount"
                Skip(bReader, 12);
                int indcount = Math.Abs(bReader.ReadInt32());
                icounts.Add(indcount);
                Skip(bReader, 54);
                int vertcount = Math.Abs(bReader.ReadInt32());
                vcounts.Add(vertcount);
            }

            bReader.BaseStream.Position = vd + 202;
            /*int vdsize =*/ Math.Abs(bReader.ReadInt32());
            Skip(bReader, 12);
            int o = Math.Abs(bReader.ReadInt32());
            o /= 4;
            Skip(bReader, 56);
            /*int svd = (int)bReader.BaseStream.Position;*/

            for (int ii = 0; ii < numSubMeshes; ii++)
            {
                float x = 0, y = 0, z = 0, u = 0, v = 0, w = 0;
                for (int i = 0; i < (o * vcounts[ii]); i++)
                {
                    float f = bReader.ReadSingle();
                    int id = (i + 1) % o;
                    if (id == 1) y = -f;
                    if (id == 2) z = f;
                    if (id == 3)
                    {
                        x = f;
                        // apply rotation X(-Pi/2) like original: (x,y,z) -> (x, -z? ) original did Matrix.RotationX(-Pi/2) then ToVec3
                        // original: verts.Add(new Vector3(x,y,z)); later transformed by mRot. Keep raw here; transform at consumer if needed.
                        // But to match original output, apply same rotation now.
                        RotateXNegPiOver2(x, y, z, out float rx, out float ry, out float rz);
                        verts[ii].Add(new[] { rx, ry, rz });
                    }
                    if (o == 13)
                    {
                        if (id == 11) w = f;
                        if (id == 12) u = f;
                        if (id == 0)
                        {
                            v = f;
                            tverts[ii].Add(new[] { u, v, w });
                        }
                    }
                    if (o == 15)
                    {
                        if (id == 11) w = f;
                        if (id == 12) u = f;
                        if (id == 13)
                        {
                            v = f;
                            tverts[ii].Add(new[] { u, v, w });
                        }
                    }
                }
            }

            int numoldverts = 0;
            for (int jj = 0; jj < numSubMeshes; jj++)
            {
                int fx = 0, fy = 0, fz = 0;
                for (int n = 0; n < icounts[jj]; n++)
                {
                    int f = (int)bReader.ReadUInt32();
                    f -= numoldverts;
                    int id = (n + 1) % 3;
                    if (id == 1) fx = f;
                    if (id == 2) fy = f;
                    if (id == 0)
                    {
                        fz = f;
                        faces[jj].Add((uint)fx);
                        faces[jj].Add((uint)fy);
                        faces[jj].Add((uint)fz);
                    }
                }
                numoldverts += vcounts[jj];
            }

            for (int s = 0; s < numSubMeshes; s++)
            {
                var sm = new XmshData.SubMesh();
                sm.MaterialName = s < matnames.Count ? matnames[s] : string.Empty;
                for (int i = 0; i < verts[s].Count; i++)
                {
                    var p = verts[s][i];
                    sm.Positions.Add(p[0]); sm.Positions.Add(p[1]); sm.Positions.Add(p[2]);
                }
                for (int i = 0; i < tverts[s].Count; i++)
                {
                    var t = tverts[s][i];
                    sm.Uvws.Add(t[0]); sm.Uvws.Add(t[1]); sm.Uvws.Add(t[2]);
                }
                sm.Indices.AddRange(faces[s]);
                result.SubMeshes.Add(sm);
            }

            return result;
        }

        private static void RotateXNegPiOver2(float x, float y, float z, out float rx, out float ry, out float rz)
        {
            // RotationX(-pi/2): y' = y*cos + z*sin = 0*y + (-1)*z = -z? Wait compute properly.
            // Matrix.RotationX(theta): [1 0 0 0; 0 cos sin 0; 0 -sin cos 0; 0 0 0 1]
            // vector * matrix (row vector) in SlimDX: (x,y,z,1) * M
            // For theta = -pi/2, cos=0, sin=-1
            // y' = y*cos + z*(-sin?) better compute via standard: row vector transform
            // result.x = x
            // result.y = y*cos(theta) - z*sin(theta)? Let's compute numerically: theta=-90deg
            // cos(-90)=0, sin(-90)=-1
            // using DirectX row-vector: v' = v * Rx
            // Rx(-90): [1 0 0 0; 0 0 -1 0; 0 1 0 0; 0 0 0 1]
            // so x'=x, y'=z, z'=-y
            rx = x;
            ry = z;
            rz = -y;
        }

        private static int CountPattern(BinaryReader bReader, params byte[] pat)
        {
            bReader.BaseStream.Position = 0;
            int count = 0; int o = 0;
            while (bReader.BaseStream.Position < bReader.BaseStream.Length)
            {
                byte b = bReader.ReadByte();
                if (b == pat[o]) { o++; if (o >= pat.Length) { count++; o = 0; } }
                else { if (o > 0) { bReader.BaseStream.Position -= o; } o = 0; }
            }
            return count;
        }

        private static bool SeekPattern(BinaryReader bReader, int start, params byte[] pat)
        {
            if (start < 0) start = 0;
            long[] starts = new long[] { Math.Min(start, bReader.BaseStream.Length), 0 };
            foreach (var st in starts)
            {
                bReader.BaseStream.Position = st;
                int o = 0;
                while (bReader.BaseStream.Position < bReader.BaseStream.Length)
                {
                    byte b = bReader.ReadByte();
                    if (b == pat[o]) { o++; if (o >= pat.Length) return true; }
                    else { if (o > 0) { bReader.BaseStream.Position -= o; } o = 0; }
                }
            }
            return false;
        }

        private static XmshData ParseByScan(BinaryReader bReader)
        {
            // best-effort fallback: scan material blocks from file start
            XmshData result = new XmshData();
            try
            {
                bReader.BaseStream.Position = 0;
                // try to find "GR01" or "GR02" etc and infer layout; as fallback just return empty
                // (full scan parser would need sample-specific offsets)
            }
            catch { }
            return result;
        }

        private static void Skip(BinaryReader br, int count)
        {
            if (count <= 0) return;
            br.BaseStream.Position = Math.Min(br.BaseStream.Length, br.BaseStream.Position + count);
        }
    }
}
