using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Pure-data .xcmsh parser (ported from Android G3 xcmsh reader / eCResourceMeshComplex_PS).</summary>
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
            var mesh = ReadG3Mesh(data);
            return ToXmshData(mesh);
        }

        public static XmshData Parse(string path)
        {
            return Parse(File.ReadAllBytes(path));
        }

        // --- G3 / Genome format (Android port) ---

        private sealed class GMeshResource
        {
            public string Name = string.Empty;
            public readonly float[] BoundsMin = new float[3];
            public readonly float[] BoundsMax = new float[3];
            public readonly List<GMeshElement> Elements = new List<GMeshElement>();
        }

        private sealed class GMeshElement
        {
            public string Material = string.Empty;
            public float[] Positions = Array.Empty<float>();
            public float[] Normals = Array.Empty<float>();
            public float[][] Uvs = new float[8][];
            public int[] Diffuse = Array.Empty<int>();
            public int[] Specular = Array.Empty<int>();
            public int[] Indices = Array.Empty<int>();
            public int VertexCount() => Positions.Length / 3;
            public float[] Uv(int ch) => (ch >= 0 && ch < Uvs.Length && Uvs[ch] != null) ? Uvs[ch] : Array.Empty<float>();
        }

        private static GMeshResource ReadG3Mesh(byte[] data)
        {
            if (data == null || data.Length == 0) throw new ArgumentException("empty file");
            var g = new GenomeReader(data);
            var obj = g.ReadObject();
            if (obj == null || obj.ClassName != "eCResourceMeshComplex_PS")
                throw new ArgumentException("not xcmsh: " + (obj?.ClassName ?? "<null>"));

            var mesh = new GMeshResource();
            var bbox = obj.Get("BoundingBox");
            if (bbox != null && bbox.Value.Length >= 24)
            {
                for (int i = 0; i < 3; i++) mesh.BoundsMin[i] = BitConverter.ToSingle(bbox.Value, i * 4);
                for (int i = 0; i < 3; i++) mesh.BoundsMax[i] = BitConverter.ToSingle(bbox.Value, 12 + i * 4);
            }

            g.ReadResourceTail();
            g.ReadFloat(); // resource priority
            int elementCount = g.ReadInt();
            if (elementCount < 0 || elementCount > 10000) throw new ArgumentException("element count");
            for (int i = 0; i < elementCount; i++) mesh.Elements.Add(ReadElement(g));
            g.Pos = (int)obj.End;
            ApplyMaxRisenCoordShift(mesh);
            return mesh;
        }

        private static GMeshElement ReadElement(GenomeReader g)
        {
            var e = new GMeshElement();
            int ver = g.ReadU16();
            g.ReadU32(); // FVF
            g.Skip(24);  // bbox
            g.ReadU32(); // size hint
            e.Material = g.ReadString();

            int streams = g.ReadInt();
            if (streams < 0 || streams > 10000) throw new ArgumentException("stream count");
            for (int s = 0; s < streams; s++)
            {
                int type = g.ReadInt();
                g.ReadU16();
                int count = g.ArrayCount();
                int elemSize = StreamElementSize(type);
                long bytes = (long)count * elemSize;
                if (bytes > g.PayloadEnd - g.Pos) throw new ArgumentException("stream truncated");
                switch (type)
                {
                    case 0: e.Indices = ReadU32Array(g, count); break;
                    case 1: e.Positions = ReadFloatArray(g, count * 3); break;
                    case 3: e.Normals = ReadFloatArray(g, count * 3); break;
                    case 4: e.Diffuse = ReadU32ArrayAsInt(g, count); break;
                    case 5: e.Specular = ReadU32ArrayAsInt(g, count); break;
                    default:
                        if (IsUvStream(type))
                        {
                            int ch = (type - 12) / 3;
                            float[] uv = ReadFloatArray(g, count * 2);
                            if (ch >= 0 && ch < e.Uvs.Length) e.Uvs[ch] = uv;
                        }
                        else
                        {
                            g.Skip(bytes);
                        }
                        break;
                }
            }

            if (ver >= 3)
            {
                for (int k = 0; k < 2; k++) g.Skip(4L * g.ArrayCount());
            }
            if (ver >= 2)
            {
                int groups = g.ArrayCount();
                for (int k = 0; k < groups; k++)
                {
                    g.Skip(4L * g.ArrayCount());
                    g.Skip(4L * g.ArrayCount());
                    g.Skip(12 + 64 + 8);
                }
            }
            if (ver >= 4)
            {
                g.Skip(24L * g.ReadInt());
                g.Skip(4L * g.ArrayCount());
            }
            ValidateElement(e);
            return e;
        }

        private static void ValidateElement(GMeshElement e)
        {
            int nv = e.VertexCount();
            if (nv == 0 || e.Indices.Length < 3) return;
            int triLen = (e.Indices.Length / 3) * 3;
            if (triLen != e.Indices.Length) { var t = new int[triLen]; Array.Copy(e.Indices, t, triLen); e.Indices = t; }
            for (int i = 0; i < e.Indices.Length; i++)
            {
                int idx = e.Indices[i];
                if (idx < 0 || idx >= nv) throw new ArgumentException("vertex index out of range");
            }
            if (e.Normals.Length != nv * 3) e.Normals = Array.Empty<float>();
            for (int ch = 0; ch < e.Uvs.Length; ch++)
            {
                var uv = e.Uvs[ch];
                if (uv != null && uv.Length != nv * 2) e.Uvs[ch] = Array.Empty<float>();
            }
            if (e.Diffuse.Length != nv) e.Diffuse = Array.Empty<int>();
            if (e.Specular.Length != nv) e.Specular = Array.Empty<int>();
        }

        private static bool IsUvStream(int type)
        {
            if (type == 12) return true;
            if (type >= 13 && type <= 59) return ((type - 13) % 3) == 2; // 15,18,21,...
            return false;
        }

        private static int StreamElementSize(int type)
        {
            if (type == 0) return 4;
            if (type == 1 || type == 3) return 12;
            if (type == 2) return 16;
            if (type >= 4 && type <= 11) return 4;
            if (type == 12) return 8;
            if (type >= 13 && type <= 59)
            {
                int m = (type - 13) % 3;
                return m == 0 ? 12 : (m == 1 ? 16 : 8);
            }
            if (type >= 60 && type <= 63) return 16;
            if (type >= 64 && type <= 67) return 12;
            if (type >= 68 && type <= 71) return 8;
            if (type == 72) return 12;
            if (type == 73) return 8;
            throw new ArgumentException("unknown vertex stream type " + type);
        }

        private static float[] ReadFloatArray(GenomeReader g, int n)
        {
            if (n < 0 || (long)n * 4 > g.PayloadEnd - g.Pos) throw new ArgumentException("float array truncated");
            var a = new float[n];
            for (int i = 0; i < n; i++) a[i] = g.ReadFloat();
            return a;
        }

        private static int[] ReadU32Array(GenomeReader g, int n)
        {
            if (n < 0 || (long)n * 4 > g.PayloadEnd - g.Pos) throw new ArgumentException("u32 array truncated");
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = (int)g.ReadU32();
            return a;
        }
        private static int[] ReadU32ArrayAsInt(GenomeReader g, int n) => ReadU32Array(g, n);

        // G3 Z-up -> DX Y-up display
        private static void ApplyMaxRisenCoordShift(GMeshResource mesh)
        {
            foreach (var e in mesh.Elements)
            {
                // (x,y,z)_g3 -> (-x,z,-y)  swap Y/Z + 180 around Y
                for (int i = 0; i + 2 < e.Positions.Length; i += 3) { float x=e.Positions[i]; float y=e.Positions[i+1]; float z=e.Positions[i+2]; e.Positions[i] = -x; e.Positions[i + 1] = z; e.Positions[i + 2] = -y; }
                for (int i = 0; i + 2 < e.Normals.Length; i += 3) { float x=e.Normals[i]; float y=e.Normals[i+1]; float z=e.Normals[i+2]; e.Normals[i] = -x; e.Normals[i + 1] = z; e.Normals[i + 2] = -y; }
                for (int ch = 0; ch < e.Uvs.Length; ch++)
                {
                    float[] uv = e.Uvs[ch]; if (uv == null) continue;
                    for (int i = 1; i < uv.Length; i += 2) uv[i] = -uv[i];
                }
                // winding: swap+no-negation is reflection; reverse winding to compensate
                for (int i = 0; i + 2 < e.Indices.Length; i += 3) { int t = e.Indices[i]; e.Indices[i] = e.Indices[i + 2]; e.Indices[i + 2] = t; }
            }
            float minX = mesh.BoundsMin[0]; float maxX = mesh.BoundsMax[0];
            float minY = mesh.BoundsMin[1]; float maxY = mesh.BoundsMax[1];
            float minZ = mesh.BoundsMin[2]; float maxZ = mesh.BoundsMax[2];
            mesh.BoundsMin[0] = -maxX; mesh.BoundsMax[0] = -minX;
            mesh.BoundsMin[1] = minZ;  mesh.BoundsMax[1] = maxZ;
            mesh.BoundsMin[2] = -maxY; mesh.BoundsMax[2] = -minY;
            for (int i = 0; i < 3; i++) { if (mesh.BoundsMin[i] > mesh.BoundsMax[i]) { float x = mesh.BoundsMin[i]; mesh.BoundsMin[i] = mesh.BoundsMax[i]; mesh.BoundsMax[i] = x; } }
        }
        private static void Swap(ref float a, ref float b) { float t = a; a = b; b = t; }

        private static XmshData ToXmshData(GMeshResource mesh)
        {
            var dst = new XmshData();
            foreach (var e in mesh.Elements)
            {
                var sm = new XmshData.SubMesh();
                sm.MaterialName = e.Material ?? string.Empty;
                // positions
                for (int i = 0; i < e.Positions.Length; i++) sm.Positions.Add(e.Positions[i]);
                // uvs -> uvw (use channel 0, w=0)
                float[] uv = e.Uv(0);
                int vcount = e.VertexCount();
                if (uv.Length == vcount * 2)
                {
                    for (int i = 0; i < vcount; i++)
                    {
                        sm.Uvws.Add(uv[i * 2 + 0]);
                        sm.Uvws.Add(uv[i * 2 + 1]);
                        sm.Uvws.Add(0f);
                    }
                }
                else
                {
                    // no uv: fill zeros
                    for (int i = 0; i < vcount; i++) { sm.Uvws.Add(0f); sm.Uvws.Add(0f); sm.Uvws.Add(0f); }
                }
                // indices
                for (int i = 0; i < e.Indices.Length; i++) sm.Indices.Add((uint)e.Indices[i]);
                dst.SubMeshes.Add(sm);
            }
            return dst;
        }
    }
}
