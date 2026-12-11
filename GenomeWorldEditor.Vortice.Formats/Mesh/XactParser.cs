using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Minimal G3 .xact (eCResourceAnimationActor_PS / FXA) mesh parser for geometry import.</summary>
    public static class XactParser
    {
        private const uint FXA_MAGIC = 0x20415846; // "FXA "

        public static XmshData Parse(string path) => Parse(File.ReadAllBytes(path), path);
        public static XmshData Parse(byte[] data, string sourceName = "")
        {
            if (data == null || data.Length == 0) throw new ArgumentException("empty xact");
            if (!IsGenomFile(data)) throw new ArgumentException("not a GENOMFLE resource");
            var r = new R(data);

            long fxaEnd = -1; long next = -1;
            try
            {
                r.Seek(74);
                long oldEnd = r.ReadU32() + 78;
                if (r.ReadU32() == FXA_MAGIC && oldEnd > 78 && oldEnd <= data.Length) { fxaEnd = oldEnd; next = r.Pos + 2; }
            }
            catch { }

            if (fxaEnd < 0)
            {
                for (int i = 0; i + 16 <= data.Length; i++)
                {
                    uint magic = BitConverter.ToUInt32(data, i);
                    if (magic != 0x616E6567) continue; // 'gena'
                    ushort ver = BitConverter.ToUInt16(data, i + 4);
                    if (ver != 4) continue;
                    uint size = BitConverter.ToUInt32(data, i + 6);
                    int fxaPos = i + 10;
                    if (fxaPos + 6 > data.Length) continue;
                    uint fxaMagic = BitConverter.ToUInt32(data, fxaPos);
                    if (fxaMagic != FXA_MAGIC) continue;
                    long end = (long)fxaPos + size;
                    if (end <= fxaPos || end > data.Length) continue;
                    fxaEnd = end; next = fxaPos + 6; // after FXA+2 bytes version
                }
            }
            if (fxaEnd < 0) throw new ArgumentException("Invalid .xact file: no FXA chunk found.");

            var result = new XmshData();
            var materials = new List<string>();

            while (next < fxaEnd && next + 12 <= data.Length)
            {
                r.Seek((int)next);
                uint secId = r.ReadU32();
                uint rawSize = r.ReadU32();
                uint secSize = rawSize + 12;
                next += secSize;
                r.ReadU32(); // skip
                long dataStart = r.Pos;
                long dataEnd = dataStart + rawSize;
                if (dataEnd > data.Length) break;

                if (secId == 3) // Mesh
                {
                    ReadMesh(r, result, materials);
                }
                else if (secId == 6) // Material
                {
                    r.Skip(68);
                    string matName = r.ReadS32();
                    materials.Add(matName ?? "");
                }
                r.Seek((int)dataEnd);
            }

            if (materials.Count > 0)
            {
                for (int i = 0; i < result.SubMeshes.Count; i++)
                {
                    var sm = result.SubMeshes[i];
                    if (string.IsNullOrEmpty(sm.MaterialName) && i < materials.Count) sm.MaterialName = materials[i];
                }
            }

            return result;
        }

        private static void ReadMesh(R r, XmshData result, List<string> materials)
        {
            int node = r.ReadI32();
            int numOrgVerts = r.ReadI32();
            int numUVerts = r.ReadI32();
            int numFaces = r.ReadI32() / 3;
            int numMaterials = r.ReadI32();
            int numChannels = r.ReadI32();
            r.ReadU32();

            var splitVerts = new float[numUVerts * 3];
            var splitUV = numChannels > 0 ? new float[numUVerts * 2] : null;

            int splitBase = 0;
            for (int s = 0; s < numMaterials; s++)
            {
                var sm = new XmshData.SubMesh();
                int materialId = r.ReadByte() & 0xFF;
                r.ReadByte(); r.ReadByte(); r.ReadByte();
                sm.MaterialName = (materialId < materials.Count) ? materials[materialId] : ((s < materials.Count) ? materials[s] : "");
                int indexCount = r.ReadI32();
                int vertexCount = r.ReadI32();
                for (int v = 0; v < vertexCount; v++)
                {
                    int org = r.ReadI32();
                    float x = r.ReadF32(); float y = r.ReadF32(); float z = r.ReadF32();
                    int i = splitBase + v;
                    if ((i * 3 + 2) < splitVerts.Length)
                    {
                        splitVerts[i * 3] = x; splitVerts[i * 3 + 1] = y; splitVerts[i * 3 + 2] = z;
                    }
                    float nx = r.ReadF32(); float ny = r.ReadF32(); float nz = r.ReadF32(); // normals (discard)
                    if (numChannels > 0)
                    {
                        float uu = r.ReadF32(); float vv = r.ReadF32();
                        if (splitUV != null && (i * 2 + 1) < splitUV.Length) { splitUV[i * 2] = uu; splitUV[i * 2 + 1] = vv; }
                    }
                }
                int[] face = new int[indexCount];
                for (int k = 0; k < indexCount; k++) face[k] = r.ReadI32();
                for (int v = 0; v < vertexCount; v++)
                {
                    int i = splitBase + v;
                    if ((i * 3 + 2) < splitVerts.Length)
                    {
                        sm.Positions.Add(splitVerts[i * 3]); sm.Positions.Add(splitVerts[i * 3 + 1]); sm.Positions.Add(splitVerts[i * 3 + 2]);
                    }
                    else { sm.Positions.Add(0); sm.Positions.Add(0); sm.Positions.Add(0); }
                    if (splitUV != null && (i * 2 + 1) < splitUV.Length) { sm.Uvws.Add(splitUV[i * 2]); sm.Uvws.Add(splitUV[i * 2 + 1]); sm.Uvws.Add(0); }
                    else { sm.Uvws.Add(0); sm.Uvws.Add(0); sm.Uvws.Add(0); }
                }
                for (int k = 0; k < indexCount; k++)
                {
                    uint idx = (uint)face[k];
                    if (idx < (uint)vertexCount) sm.Indices.Add(idx);
                }
                if (sm.Indices.Count > 0 && sm.Positions.Count > 0)
                    result.SubMeshes.Add(sm);
                splitBase += vertexCount;
            }
        }

        private static bool IsGenomFile(byte[] data)
        {
            if (data.Length < 8) return false;
            return data[0] == (byte)'G' && data[1] == (byte)'E' && data[2] == (byte)'N' && data[3] == (byte)'O' && data[4] == (byte)'M' && data[5] == (byte)'F' && data[6] == (byte)'L' && data[7] == (byte)'E';
        }

        private sealed class R
        {
            private readonly byte[] _d; public int Pos; public R(byte[] d){_d=d;}
            public void Seek(int p){ Pos=p; }
            public void Skip(int n){ Pos+=n; }
            public byte ReadByte(){ return _d[Pos++]; }
            public ushort ReadU16(){ var v=BitConverter.ToUInt16(_d,Pos); Pos+=2; return v; }
            public short ReadI16(){ var v=BitConverter.ToInt16(_d,Pos); Pos+=2; return v; }
            public uint ReadU32(){ var v=BitConverter.ToUInt32(_d,Pos); Pos+=4; return v; }
            public int ReadI32(){ var v=BitConverter.ToInt32(_d,Pos); Pos+=4; return v; }
            public long ReadI64(){ var v=BitConverter.ToInt64(_d,Pos); Pos+=8; return v; }
            public float ReadF32(){ var v=BitConverter.ToSingle(_d,Pos); Pos+=4; return v; }
            public void ReadV3(){ Pos+=12; }
            public string ReadS32()
            {
                int len = ReadU16();
                if (len <= 0) return string.Empty;
                if (Pos + len > _d.Length) { Pos = _d.Length; return string.Empty; }
                string s = Encoding.GetEncoding(1252).GetString(_d, Pos, len);
                Pos += len;
                return s;
            }
            public string ReadString() { return ReadS32(); }
        }
    }
}
