using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Pure-data .xmot parser (ported from XMOTLoader), no GameLibrary/SlimDX.</summary>
    public sealed class XmotData
    {
        public string SourceName = string.Empty;
        public string FileExt = string.Empty;
        public string MotionClass = string.Empty;
        public string EditorName = string.Empty;
        public string WorkPath = string.Empty;
        public string WorkDate = string.Empty;
        public readonly List<Joint> Joints = new List<Joint>();

        public sealed class Joint
        {
            public string Name = string.Empty;
            public uint Type;
            public readonly List<Key4> ParentKeys = new List<Key4>();
            public readonly List<Key5> ChildKeys = new List<Key5>();
            public readonly List<Key5> Keys03 = new List<Key5>();
            public readonly List<Key5> Keys04 = new List<Key5>();
        }
        public sealed class Key4 { public Vector3 Pos; public float Time; }
        public sealed class Key5 { public Vector3 Pos; public float Quaternion; public float Time; }
    }

    public static class XmotParser
    {
        public static XmotData Parse(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));
        public static XmotData Parse(byte[] data, string sourceName = "")
        {
            using (var ms = new MemoryStream(data, false))
            using (var br = new BinaryReader(ms))
            {
                var r = new R(br);
                var res = new XmotData { SourceName = sourceName ?? "" };
                uint resMagic = r.U32();
                uint resClass = r.U32();
                uint propOffset = r.U32();
                uint propLength = r.U32();
                uint dataOffset = r.U32();
                uint dataLength = r.U32();
                uint rawDateTime = r.U32();
                res.FileExt = r.Chars(8).TrimEnd('\0', ' ');

                r.Pos = (int)propOffset;
                ReadXmotHeader(r, res);

                r.Pos = (int)dataOffset;
                ReadBone3D(r, res);
                return res;
            }
        }

        private static void ReadXmotHeader(R r, XmotData res)
        {
            r.U16(); r.U8(); r.U16(); r.U8(); // header prefix
            res.MotionClass = r.Str16(); // NameClass
            r.U8(); // NumberClass
            r.U16(); // NumberOfBlock
            r.U16(); r.U16(); // EndOfBlock, EndOfBlock
            r.U32(); // SizeOfBlock
            r.U16(); // EndOfBlock
            uint numberEffects = r.U32();
            r.Str16(); // NameEffects
            r.Str16(); // NameClassObj
            r.U16(); // CommandsOfBlockEffects
            r.U32(); // SizeOfBlockEffects
            r.U8();  // NumberBlockOfEffects
            // IMAGE_EFFECTS
            uint nEff = r.U32();
            if (nEff > 0)
            {
                for (int i = 0; i < nEff; i++) { r.U16(); r.Str16(); }
                r.U16();
            }
            else
            {
                r.U16();
            }
        }

        private static void ReadBone3D(R r, XmotData res)
        {
            r.U32(); // NumberOfBlock
            r.U32(); // SizeOfBlock
            r.Bytes(3); // NameXSM
            r.U32(); // NumOfBlocks
            // RedactorMAX_MAYA
            byte type = r.U8();
            // unknown block
            r.U32(); r.U32(); r.U32(); r.U32(); r.U32(); r.U32();
            r.I16(); r.U8(); r.U8();
            res.EditorName = r.Str32();
            res.WorkPath = r.Str32();
            res.WorkDate = r.Str32();
            r.U32(); // Zero
            r.U32(); // Command202
            r.U32(); // DataUnKnown
            r.U32(); // Num_01
            uint numJoints = r.U32();
            ReadVertex4_6(r); // Primitive3D_Setup
            for (int i = 0; i < numJoints; i++)
            {
                res.Joints.Add(ReadJoint(r));
            }
        }

        private static XmotData.Joint ReadJoint(R r)
        {
            var j = new XmotData.Joint();
            uint keysParent = r.U32();
            uint keysChild = r.U32();
            uint keys03 = r.U32();
            uint keys04 = r.U32();
            j.Type = r.U32();
            j.Name = r.Str32();
            for (int i = 0; i < keysParent; i++) j.ParentKeys.Add(new XmotData.Key4 { Pos = r.Vec3(), Time = r.F32() });
            for (int i = 0; i < keysChild; i++) j.ChildKeys.Add(new XmotData.Key5 { Pos = r.Vec3(), Quaternion = r.F32(), Time = r.F32() });
            for (int i = 0; i < keys03; i++) j.Keys03.Add(new XmotData.Key5 { Pos = r.Vec3(), Quaternion = r.F32(), Time = r.F32() });
            for (int i = 0; i < keys04; i++) j.Keys04.Add(new XmotData.Key5 { Pos = r.Vec3(), Quaternion = r.F32(), Time = r.F32() });
            if (r.Pos < r.Length) ReadVertex4_6(r);
            return j;
        }

        private static void ReadVertex4_6(R r)
        {
            // 4 * Vertex4 (vec3+float) + 2 * Vertex6 (vec3+quat4 floats)
            for (int i = 0; i < 4; i++) { r.Vec3(); r.F32(); }
            for (int i = 0; i < 2; i++) { r.Vec3(); r.F32(); r.F32(); r.F32(); /*w computed in original*/ }
        }

        private sealed class R
        {
            private readonly BinaryReader _br;
            public R(BinaryReader br) { _br = br; }
            public int Pos { get => (int)_br.BaseStream.Position; set => _br.BaseStream.Position = value; }
            public long Length => _br.BaseStream.Length;
            public byte U8() => _br.ReadByte();
            public ushort U16() => _br.ReadUInt16();
            public short I16() => _br.ReadInt16();
            public uint U32() => _br.ReadUInt32();
            public float F32() => _br.ReadSingle();
            public byte[] Bytes(int n) => _br.ReadBytes(n);
            public string Chars(int n)
            {
                var b = _br.ReadBytes(n);
                return Encoding.ASCII.GetString(b);
            }
            public Vector3 Vec3() => new Vector3(_br.ReadSingle(), _br.ReadSingle(), _br.ReadSingle());
            public string Str16()
            {
                short l = _br.ReadInt16();
                if (l <= 0) return string.Empty;
                var b = _br.ReadBytes(l);
                return Encoding.ASCII.GetString(b);
            }
            public string Str32()
            {
                uint l = _br.ReadUInt32();
                if (l == 0 || l > 1024 * 1024) return string.Empty;
                var b = _br.ReadBytes((int)l);
                return Encoding.ASCII.GetString(b);
            }
        }
    }
}
