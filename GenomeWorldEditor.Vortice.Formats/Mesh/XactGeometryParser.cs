using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Pure-data .xact/._xmac parser (subset port of XMACLoader): nodes, materials, mesh vertices/uv/indices.</summary>
    public sealed class XactMeshData
    {
        public sealed class Node { public string Name = ""; public Vector3 Pos; public Quaternion Rot; public uint Parent; public readonly List<uint> Children = new List<uint>(); }
        public sealed class Material { public string Name = ""; public string Diffuse = ""; public string Specular = ""; public string Normal = ""; }
        public sealed class SubMesh { public string MaterialName = ""; public readonly List<float> Positions = new List<float>(); public readonly List<float> Uvws = new List<float>(); public readonly List<float> Normals = new List<float>(); public readonly List<uint> Indices = new List<uint>(); }

        public readonly List<Node> Nodes = new List<Node>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<SubMesh> SubMeshes = new List<SubMesh>();
        public string SourceName = "";
    }

    public static class XactGeometryParser
    {
        public static XactMeshData Parse(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));
        public static XactMeshData Parse(byte[] data, string sourceName = "")
        {
            var res = new XactMeshData { SourceName = sourceName ?? "" };
            using (var ms = new MemoryStream(data, false))
            using (var br = new BinaryReader(ms))
            {
                var r = new R(br);
                if (data.Length < 160) return res;
                r.Seek(136);
                uint xacFileSize = r.U32();
                string sig = Encoding.ASCII.GetString(r.Bytes(3));
                if (sig != "XAC") return res; // not actor mesh container
                r.Seek(146);
                if (r.U8() != 0)
                {
                    // endian-swapped variant exists in original loader; not handled here.
                }
                r.Seek(148);
                List<Vector3> vertices = new List<Vector3>();
                List<Vector3> normals = new List<Vector3>();
                List<Vector3> uvs = new List<Vector3>();
                List<uint> indices = new List<uint>();
                while (r.Tell() < (int)xacFileSize + 140 && r.Tell() + 8 <= r.Len)
                {
                    uint secID = r.U32();
                    if (secID == 1) ReadMeshSection(r, vertices, normals, uvs, indices);
                    else if (secID == 11) ReadNodes(r, res);
                    else if (secID == 13) ReadMaterials(r, res);
                    else break; // unknown/unsupported section layout
                }

                // Build one submesh per material (best-effort), or one global.
                if (indices.Count > 0 && vertices.Count > 0)
                {
                    int matCount = Math.Max(1, res.Materials.Count);
                    for (int mi = 0; mi < matCount; mi++)
                    {
                        var sm = new XactMeshData.SubMesh();
                        sm.MaterialName = mi < res.Materials.Count ? res.Materials[mi].Name : "";
                        sm.Positions.Capacity = vertices.Count * 3;
                        for (int i = 0; i < vertices.Count; i++)
                        {
                            Vector3 p = vertices[i];
                            // apply same X rotation as original (-Pi/2): (x,z,-y) after loader stored (x,-y,z)
                            // Original stored (x, -y, z) then rotated later. Here we keep parsed as-is? safer: apply same final transform.
                            sm.Positions.Add(p.X); sm.Positions.Add(p.Z); sm.Positions.Add(-p.Y);
                        }
                        for (int i = 0; i < uvs.Count; i++) { sm.Uvws.Add(uvs[i].X); sm.Uvws.Add(uvs[i].Y); sm.Uvws.Add(0); }
                        for (int i = 0; i < normals.Count; i++) { sm.Normals.Add(normals[i].X); sm.Normals.Add(normals[i].Z); sm.Normals.Add(-normals[i].Y); }
                        sm.Indices.AddRange(indices);
                        res.SubMeshes.Add(sm);
                        // if only one index set, don't duplicate per material
                        if (res.Materials.Count <= 1) break;
                    }
                }
            }
            return res;
        }

        private static void ReadMeshSection(R r, List<Vector3> vertices, List<Vector3> normals, List<Vector3> uvs, List<uint> indices)
        {
            int size = r.I32();
            int sectionEnd = r.Tell() + size + 4;
            r.Skip(4);
            int nodeNum = r.I32();
            int nBaseVerts = r.I32();
            uint nVertices = r.U32();
            int nIndices = r.I32();
            uint nFaces = (uint)(nIndices / 3);
            r.Skip(22);
            short magicValue = r.I16();
            r.Skip(-12);
            while (sectionEnd != r.Tell() && r.Tell() < r.Len)
            {
                r.Skip(10);
                if (r.Tell() + 2 > r.Len) break;
                short mvCheck = r.I16();
                r.Skip(-12);
                if (mvCheck == magicValue)
                {
                    int subSecID = r.I32();
                    int subSecBlockSize = r.I32();
                    r.Skip(4);
                    if (subSecID == 0 && subSecBlockSize == 12) ReadVerts(r, vertices);
                    else if (subSecID == 1 && subSecBlockSize == 12) ReadVec3List(r, normals);
                    else if (subSecID == 2 && subSecBlockSize == 16) ReadTangents(r);
                    else if (subSecID == 3 && subSecBlockSize == 8) ReadUVs(r, uvs);
                    else if (subSecID == 5 && subSecBlockSize == 4) ReadBaseVerts(r, nVertices);
                    else { r.Skip(-12); ReadFaces(r, indices); }
                }
                else if ((uint)(indices.Count / 3) != nFaces)
                    ReadFaces(r, indices);
                else break;
            }
            if (r.Tell() < sectionEnd) r.Seek(sectionEnd);
        }

        private static void ReadVerts(R r, List<Vector3> vertices)
        {
            r.Skip(4);
            uint count = r.U32();
            for (int i = 0; i < count; i++)
            {
                float x = r.F32(); float y = -r.F32(); float z = r.F32();
                vertices.Add(new Vector3(x, y, z));
                r.Skip(4);
            }
        }
        private static void ReadVec3List(R r, List<Vector3> list)
        {
            r.Skip(4); uint count = r.U32();
            for (int i = 0; i < count; i++) { float x = r.F32(); float y = r.F32(); float z = r.F32(); list.Add(new Vector3(x,y,z)); r.Skip(4); }
        }
        private static void ReadTangents(R r) { r.Skip(4); uint count = r.U32(); for (int i = 0; i < count; i++) { r.Skip(16); r.Skip(4); } }
        private static void ReadUVs(R r, List<Vector3> uvs)
        {
            r.Skip(4); uint count = r.U32();
            for (int i = 0; i < count; i++) { float u = r.F32(); float v = r.F32(); uvs.Add(new Vector3(u, 1.0f - v, 0)); r.Skip(4); }
        }
        private static void ReadBaseVerts(R r, uint nVertices) { r.Skip(4); uint count = r.U32(); for (int i = 0; i < count && i < nVertices; i++) { r.U32(); r.Skip(4); } }
        private static void ReadFaces(R r, List<uint> indices)
        {
            r.Skip(4); uint count = r.U32();
            for (int i = 0; i < count; i++)
            {
                uint a = r.U32(); uint b = r.U32(); uint c = r.U32();
                indices.Add(c); indices.Add(b); indices.Add(a);
                r.Skip(4);
            }
        }

        private static void ReadNodes(R r, XactMeshData res)
        {
            int size = r.I32();
            int end = r.Tell() + size + 4;
            r.Skip(4); uint count = r.U32(); r.Skip(4);
            for (int i = 0; i < count; i++)
            {
                var q = new Quaternion(r.F32(), r.F32(), r.F32(), r.F32());
                var v = new Vector3(r.F32(), r.F32(), r.F32());
                r.Skip(32);
                var n = new XactMeshData.Node { Name = Encoding.ASCII.GetString(r.Bytes(64)).TrimEnd('\0'), Rot = q, Pos = v, Parent = r.U32() };
                r.Skip(4); uint cCount = r.U32();
                for (int k = 0; k < cCount; k++) n.Children.Add(r.U32());
                res.Nodes.Add(n);
            }
            if (r.Tell() < end) r.Seek(end);
        }

        private static void ReadMaterials(R r, XactMeshData res)
        {
            int size = r.I32();
            int end = r.Tell() + size + 4;
            r.Skip(4); /*uint total =*/ r.U32(); /*uint std =*/ r.U32(); /*uint fx =*/ r.U32();
            // Material block layout is complex (names/maps/params). Full parse is a follow-up.
            // Keep stream aligned so other sections can be skipped safely.
            if (r.Tell() < end) r.Seek(end);
        }

        private sealed class R
        {
            private readonly BinaryReader _br;
            public R(BinaryReader br) { _br = br; }
            public int Len => (int)_br.BaseStream.Length;
            public int Tell() => (int)_br.BaseStream.Position;
            public void Seek(int p) => _br.BaseStream.Position = Math.Max(0, Math.Min(Len, p));
            public void Skip(int n) => Seek(Tell() + n);
            public byte U8() => _br.ReadByte();
            public short I16() => _br.ReadInt16();
            public ushort U16() => _br.ReadUInt16();
            public int I32() => _br.ReadInt32();
            public uint U32() => _br.ReadUInt32();
            public float F32() => _br.ReadSingle();
            public byte[] Bytes(int n) => _br.ReadBytes(n);
        }
    }
}
