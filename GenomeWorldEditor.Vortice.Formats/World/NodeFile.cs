using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.World
{
    /// <summary>.node reader: referenced mesh/spt resources and exact world-matrix offsets. Ported from genome-re.</summary>
    public sealed class NodeFile
    {
        public sealed class MeshRef
        {
            public string EntityName = "";
            public string MeshFileName = "";
            public float[] WorldMatrix = new float[16];
            public int MatrixOffset = -1;
        }

        public sealed class SptRef
        {
            public string EntityName = "";
            public string SptFileName = "";
            public float[] WorldMatrix = new float[16];
            public int MatrixOffset = -1;
        }

        public readonly List<MeshRef> MeshRefs = new List<MeshRef>();
        public readonly List<SptRef> SptRefs = new List<SptRef>();

        public static NodeFile Read(byte[] data)
        {
            NodeFile nf = new NodeFile();
            R r = new R(data);
            int version = r.U16();
            int entityCount = r.I32();
            if (entityCount < 0 || entityCount > 10000000)
                throw new InvalidDataException("bad entityCount=" + entityCount + " version=" + version + " pos=" + (r.Pos - 4) + " head=" + HexHead(data));
            for (int i = 0; i < entityCount; i++) ReadEntity(r, nf, i);
            while (true)
            {
                int parent = r.I32();
                if (parent == -1) { r.I32(); break; }
                r.I32();
            }
            return nf;
        }

        private static void ReadEntity(R r, NodeFile nf, int idx)
        {
            int start = r.Pos;
            try
            {
                bool hasCreator = r.Bool();
                bool disablePatch = r.Bool();
                Entity e = new Entity();
                e.DisablePatchWithTemplate = disablePatch;
                e.Read(r);
                if (hasCreator && !e.DisablePatchWithTemplate) r.Guid();
                for (int ci = 0; ci < e.Classes.Count; ci++)
                {
                    ClassBlock c = e.Classes[ci];
                    if (IsVisualMeshClass(c.ClassName))
                    {
                        string mesh = c.GetStringProp("ResourceFileName");
                        if (string.IsNullOrEmpty(mesh)) mesh = c.GetStringProp("ResourceFilePath");
                        if (!string.IsNullOrEmpty(mesh))
                        {
                            MeshRef mr = new MeshRef();
                            mr.EntityName = e.Name;
                            mr.MeshFileName = mesh;
                            mr.WorldMatrix = e.WorldMatrix;
                            mr.MatrixOffset = e.WorldMatrixOffset;
                            nf.MeshRefs.Add(mr);
                        }
                    }
                    if (c.ClassName == "eCSpeedTree_PS")
                    {
                        string spt = c.GetStringProp("ResourceFilePath");
                        if (string.IsNullOrEmpty(spt)) spt = c.GetStringProp("ResourceFileName");
                        if (!string.IsNullOrEmpty(spt))
                        {
                            SptRef sr = new SptRef();
                            sr.EntityName = e.Name;
                            sr.SptFileName = spt;
                            sr.WorldMatrix = e.WorldMatrix;
                            sr.MatrixOffset = e.WorldMatrixOffset;
                            nf.SptRefs.Add(sr);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("entity[" + idx + "] at pos=" + start + ": " + ex.Message, ex);
            }
        }

        private static string HexHead(byte[] d)
        {
            int n = Math.Min(d.Length, 32);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(d[i].ToString("X2", CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }

        private static bool IsVisualMeshClass(string cn)
        {
            return cn == "eCVisualMeshDynamic_PS" || cn == "eCVisualMeshStatic_PS" || cn == "eCVisualMeshBase_PS";
        }

        private sealed class Entity
        {
            public string Name = "";
            public float[] WorldMatrix = new float[16];
            public int WorldMatrixOffset = -1;
            public bool DisablePatchWithTemplate;
            public readonly List<ClassBlock> Classes = new List<ClassBlock>();

            public void Read(R r)
            {
                r.U16();
                bool hasCreator = r.Bool();
                if (hasCreator) r.Guid();
                r.Skip(24);
                r.Skip(60);
                int eVer = r.U16();
                if (eVer != 0x53)
                {
                    r.U16();
                    int e3 = r.U16();
                    if (e3 == 0x53) r.U16();
                    else { r.Pos -= 6; r.U16(); r.U16(); }
                }
                else r.U16();
                r.Guid();
                for (int i = 0; i < 7; i++) r.Bool();
                r.F32();
                r.U16();
                r.U8();
                r.Bool();
                r.Bool();
                r.Bool();
                Name = r.Entry();
                int posAfterName = r.Pos;
                int matPos = DetectWorldMatrixPos(r, posAfterName);
                int extra = matPos - posAfterName;
                r.Pos = matPos;
                WorldMatrixOffset = matPos;
                for (int mi = 0; mi < 16; mi++) WorldMatrix[mi] = r.F32();
                r.Skip(64 - extra);
                r.Skip(24); r.Skip(24); r.Skip(24); r.Skip(16); r.Skip(16);
                r.F32();
                r.Bool();
                r.F32();
                r.Skip(8);
                r.F32();
                r.Bool();
                r.Bool();
                int classCount = r.I32();
                if (classCount < 0 || classCount > 100000)
                {
                    bool fixedCount = false;
                    for (int skip = 0; skip < 4 && !fixedCount; skip++)
                    {
                        int alt = r.PeekI32();
                        r.I32();
                        if (alt >= 0 && alt <= 100000) { classCount = alt; fixedCount = true; }
                    }
                    if (!fixedCount)
                        throw new InvalidDataException("bad classCount=" + classCount + " entity=" + Name + " pos=" + (r.Pos - 4) + " posAfterName=" + posAfterName);
                }
                for (int i = 0; i < classCount; i++)
                {
                    int cp = r.Pos;
                    try { Classes.Add(ReadClass(r)); }
                    catch (Exception ex)
                    {
                        throw new InvalidDataException("class[" + i + "/" + classCount + "] entity=" + Name + " at " + cp + " posAfterName=" + posAfterName + " classCountPos=" + (cp - 4) + ": " + ex.Message, ex);
                    }
                }
            }

            private static bool LooksLikeMatrix(byte[] d, int p, int end)
            {
                if (p < 0 || p + 64 > end) return false;
                for (int i = 0; i < 16; i++)
                {
                    int off = p + i * 4;
                    float f = BitConverter.ToSingle(d, off);
                    if (float.IsNaN(f) || float.IsInfinity(f) || Math.Abs(f) > 1.0e7f) return false;
                }
                float m3 = BitConverter.ToSingle(d, p + 12);
                float m7 = BitConverter.ToSingle(d, p + 28);
                float m11 = BitConverter.ToSingle(d, p + 44);
                float m15 = BitConverter.ToSingle(d, p + 60);
                return Math.Abs(m3) < 0.01f && Math.Abs(m7) < 0.01f && Math.Abs(m11) < 0.01f && Math.Abs(m15 - 1.0f) < 0.01f;
            }

            private static int DetectWorldMatrixPos(R r, int posAfterName)
            {
                bool a = LooksLikeMatrix(r.D, posAfterName, r.End);
                bool b = LooksLikeMatrix(r.D, posAfterName + 4, r.End);
                if (b && !a) return posAfterName + 4;
                if (a && !b) return posAfterName;
                if (b && a) return posAfterName + 4;
                return posAfterName;
            }
        }

        private sealed class ClassBlock
        {
            public string ClassName = "";
            public readonly List<Prop> Props = new List<Prop>();
            public string GetStringProp(string name)
            {
                for (int i = 0; i < Props.Count; i++) if (Props[i].Name == name) return Props[i].AsString();
                return null;
            }
        }

        private sealed class Prop
        {
            public string Name;
            public string Type;
            public int ValueOffset;
            public byte[] Value;
            public string AsString()
            {
                if (Value == null || Value.Length < 2) return null;
                int len = (Value[0] & 0xFF) | ((Value[1] & 0xFF) << 8);
                if (len <= 0 || 2 + len > Value.Length) return null;
                return Encoding.GetEncoding(1252).GetString(Value, 2, len);
            }
        }

        private static ClassBlock ReadClass(R r)
        {
            r.U16(); // classVersion
            r.Skip(6);
            string className = r.Str();
            r.Skip(5);
            r.U16();
            int size = r.I32();
            int deadcodePos = r.Pos + size;
            r.U16();
            int propCount = r.I32();
            ClassBlock cb = new ClassBlock();
            cb.ClassName = className;
            if (propCount > 100000)
            {
                if (deadcodePos >= r.Pos && deadcodePos <= r.End) r.Pos = deadcodePos;
                r.U32();
                return cb;
            }
            for (int i = 0; i < propCount && r.Pos < deadcodePos; i++)
            {
                string propName = r.Str();
                string propType = r.Str();
                r.U16();
                int propSize = r.I32();
                if (propSize < 0 || r.Pos + propSize > deadcodePos) { r.Pos = deadcodePos; break; }
                Prop p = new Prop();
                p.Name = propName;
                p.Type = propType;
                p.ValueOffset = r.Pos;
                p.Value = new byte[propSize];
                Buffer.BlockCopy(r.D, r.Pos, p.Value, 0, propSize);
                r.Pos += propSize;
                cb.Props.Add(p);
            }
            r.Pos = deadcodePos;
            r.U32(); // deadcode
            return cb;
        }

        private sealed class R
        {
            public readonly byte[] D;
            public int Pos;
            public int End;
            public R(byte[] d) { D = d; End = d.Length; }
            public int U8() { return D[Pos++] & 0xFF; }
            public int U16() { int v = (D[Pos] & 0xFF) | ((D[Pos + 1] & 0xFF) << 8); Pos += 2; return v; }
            public uint U32() { uint v = (uint)(D[Pos] & 0xFF) | ((uint)(D[Pos + 1] & 0xFF) << 8) | ((uint)(D[Pos + 2] & 0xFF) << 16) | ((uint)(D[Pos + 3] & 0xFF) << 24); Pos += 4; return v; }
            public int I32() { return (int)U32(); }
            public int PeekI32() { if (Pos + 4 > End) return -1; return (D[Pos] & 0xFF) | ((D[Pos + 1] & 0xFF) << 8) | ((D[Pos + 2] & 0xFF) << 16) | ((D[Pos + 3] & 0xFF) << 24); }
            public float F32() { float f = BitConverter.ToSingle(D, Pos); Pos += 4; return f; }
            public bool Bool() { return U8() != 0; }
            public void Skip(int n) { Pos += n; }
            public void Guid() { Skip(16); }
            public string Entry()
            {
                int len = U16();
                if (len < 0 || Pos + len > End) { Pos = End; return ""; }
                string s = Encoding.GetEncoding(1252).GetString(D, Pos, len);
                Pos += len;
                return s;
            }
            public string Str() { return Entry(); }
        }
    }
}
