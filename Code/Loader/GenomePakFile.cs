using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameLibrary;
using GameLibrary.IO;
using System.IO;
using zlib;

namespace GenomeWorldEditor.Code.Loader
{
    public enum GenomePakAttributes : uint
    {
        GenomePakAttribute_ReadOnly = 0x00000001,  // FILE_ATTRIBUTE_READONLY
        GenomePakAttribute_Hidden = 0x00000002,  // FILE_ATTRIBUTE_HIDDEN
        GenomePakAttribute_System = 0x00000004,  // FILE_ATTRIBUTE_SYSTEM
        GenomePakAttribute_Directory = 0x00000010,  // FILE_ATTRIBUTE_DIRECTORY
        GenomePakAttribute_Archive = 0x00000020,  // FILE_ATTRIBUTE_ARCHIVE
        GenomePakAttribute_Normal = 0x00000080,  // FILE_ATTRIBUTE_NORMAL
        GenomePakAttribute_Temporary = 0x00000100,  // FILE_ATTRIBUTE_TEMPORARY
        GenomePakAttribute_Compressed = 0x00000800,  // FILE_ATTRIBUTE_COMPRESSED
        GenomePakAttribute_Encrypted = 0x00004000,  // FILE_ATTRIBUTE_ENCRYPTED
        GenomePakAttribute_Deleted = 0x00008000,  // Not used in Genome PAKs
        GenomePakAttribute_Virtual = 0x00010000,  // FILE_ATTRIBUTE_VIRTUAL
        GenomePakAttribute_Packed = 0x00020000,  // Stored in a PAK volume
        GenomePakAttribute_Cached = 0x00040000   // Not used in Genome PAKs
    };

    public enum GenomePakCompression : uint
    {
        GenomePakCompression_None = 0x00000000,
        GenomePakCompression_Auto = 0x00000001,
        GenomePakCompression_ZLib = 0x00000002
    };

    public enum GenomePakEncryption : uint
    {
        GenomePakEncryption_None = 0x00000000
    };

    public abstract class GenomePakFilePart
    {
        protected GenomePakFilePart parent;
        protected List<GenomePakFilePart> children;
        protected string name;
        public string nameCAP;
        public GenomePak _Container;

        protected void _init(GenomePak _Cont)
        {
            _Container = _Cont;
            if (name.Length != 0)
                name = name.Remove(name.Length - 1, 1);
            nameCAP = name.ToUpper();
            if (this is GenomePakDirectory && children != null)
            {
                children.Reverse();
            }
        }

        public abstract int CompressedSize
        {
            get;
        }

        public abstract int UnCompressedSize
        {
            get;
        }

        public GenomePakAttributes Attributes { get; protected set; }

        public long TimeCreated { get; protected set; }

        public long TimeLastAccessed { get; protected set; }

        public long TimeLastModified { get; protected set; }

        public string Name
        {
            get
            {
                return name;
            }

            set
            {
                name = value;
            }
        }

        public string FullName
        {
            get
            {
                if (parent != null)
                {
                    string a = parent.FullName.Length > 0 ? parent.FullName + "\\" : "";
                    return (a + Name).Replace("\\\\", "\\");
                }
                else return Container.rootFolderLoc + Name;
            }
        }

        public List<GenomePakFilePart> Children
        {
            get
            {
                return children;
            }
        }

        public GenomePakFilePart Parent
        {
            get
            {
                return parent;
            }
        }

        public override string ToString()
        {
            return Name;
        }

        public GenomePakFilePart getChild(string name)
        {
            if(children == null)return null;
            foreach (GenomePakFilePart f in children)
                if (f.nameCAP == name)
                    return f;
            return null;
        }

        public GenomePak Container
        {
            get
            {
                return _Container;
            }
        }
    }

    public class GenomePakDirectory : GenomePakFilePart
    {
        internal GenomePakDirectory(System.IO.BinaryReader bR, GenomePakFilePart P2, GenomePak Container)
        {
            base.name = string.Empty;
            base.parent = P2;
            int l = bR.ReadInt32();
            if (l != 0)
                l++;
            base.name = new string(bR.ReadChars(l));
            base.TimeCreated = bR.ReadInt64();
            base.TimeLastAccessed = bR.ReadInt64();
            base.TimeLastModified = bR.ReadInt64();
            base.Attributes = (GenomePakAttributes)bR.ReadUInt32() | GenomePakAttributes.GenomePakAttribute_Packed;
            int count = bR.ReadInt32();
            children = new List<GenomePakFilePart>();
            for (int i = 0; i < count; i++)
            {
                GenomePakAttributes attrib = (GenomePakAttributes)bR.ReadUInt32();
                if ((attrib & GenomePakAttributes.GenomePakAttribute_Directory) == GenomePakAttributes.GenomePakAttribute_Directory)
                    children.Add(new GenomePakDirectory(bR, this, Container));
                else children.Add(new GenomePakFile(bR, this, Container));
            }
            _init(Container);
        }

        internal GenomePakDirectory(string dirName, GenomePakFilePart p2, GenomePak container, List<GenomePakFilePart> kids)
        {
            base.name = dirName ?? string.Empty;
            base.parent = p2;
            base.Attributes = GenomePakAttributes.GenomePakAttribute_Directory | GenomePakAttributes.GenomePakAttribute_Packed;
            children = kids ?? new List<GenomePakFilePart>();
            _init(container);
        }

        public override int CompressedSize
        {
            get { int r = 0; foreach (GenomePakFilePart q in children) r += q.CompressedSize; return r; }
        }

        public override int UnCompressedSize
        {
            get { int r = 0; foreach (GenomePakFilePart q in children) r += q.UnCompressedSize; return r; }
        }
    }

    public class GenomePakFile : GenomePakFilePart
    {
        protected int compSize, uncompSize;
        protected long offset;
        GenomePakEncryption encrypt;
        Stream m_Stream;

        internal GenomePakFile(System.IO.BinaryReader bR, GenomePakFilePart P, GenomePak Container)
        {
            base.name = string.Empty;
            base.parent = P;
            int l = bR.ReadInt32();
            if (l != 0)
                l++;
            base.name = new string(bR.ReadChars(l));
            offset = bR.ReadInt64();
            base.TimeCreated = bR.ReadInt64();
            base.TimeLastAccessed = bR.ReadInt64();
            base.TimeLastModified = bR.ReadInt64();
            base.Attributes = (GenomePakAttributes)bR.ReadUInt32() | GenomePakAttributes.GenomePakAttribute_Packed;
            encrypt = (GenomePakEncryption)bR.ReadUInt32();
            Compression = (GenomePakCompression)bR.ReadUInt32();
            compSize = bR.ReadInt32();
            uncompSize = bR.ReadInt32();
            m_Stream = null;
            _init(Container);
        }

        internal GenomePakFile(string fileName, GenomePakFilePart p, GenomePak container, long off, long packed, long size, uint compression)
        {
            base.name = fileName ?? string.Empty;
            base.parent = p;
            base.Attributes = GenomePakAttributes.GenomePakAttribute_Packed;
            encrypt = GenomePakEncryption.GenomePakEncryption_None;
            Compression = (GenomePakCompression)compression;
            offset = off;
            compSize = (int)packed;
            uncompSize = (int)size;
            m_Stream = null;
            _init(container);
        }

        protected GenomePakFile() { }

        public GenomePakCompression Compression{ get; private set; }

        public override int CompressedSize
        {
            get { return compSize; }
        }

        public override int UnCompressedSize
        {
            get { return uncompSize; }
        }

        public long Offset
        {
            get
            {
                return offset;
            }
        }

        virtual public Stream OpenInNewStream(Stream a_Stream, FileAccess fA)
        {
            bool b0 = true;
            if (m_Stream != null && (fA & FileAccess.Write) == FileAccess.Write)
                if (!m_Stream.CanWrite)
                    b0 = false;
            if (m_Stream != null && b0)
                return m_Stream;
            else
            {
                a_Stream.Position = Offset;
                byte[] data = a_Stream.ReadBytes(CompressedSize);
                if ((this.Compression & GenomePakCompression.GenomePakCompression_ZLib) == GenomePakCompression.GenomePakCompression_ZLib)
                {
                    b0 = (fA & FileAccess.Write) == FileAccess.Write;
                    MemoryStream mStream = new MemoryStream(UnCompressedSize);
                    zlib.ZOutputStream outp = new zlib.ZOutputStream(mStream);
                    outp.Write(data, 0, data.Length);
                    outp.Position = 0;
                    outp.Flush();
                    outp.finish();
                    mStream.Position = 0;
                    return mStream;
                }
                else if (((this.Compression & GenomePakCompression.GenomePakCompression_None) == GenomePakCompression.GenomePakCompression_None) ||
                        ((this.Compression & GenomePakCompression.GenomePakCompression_Auto) == GenomePakCompression.GenomePakCompression_Auto)    )
                {
                    MemoryStream mS = new MemoryStream(data.Length);
                    mS.Write(data, 0, data.Length);
                    mS.Position = 0;
                    return mS;
                }
                return null;
            }
        }

        virtual public void Invalidate()
        {
            m_Stream = null;
        }
    }

    public class RPakFile : EFile
    {
        public GenomePakFilePart _Native;
        public GenomePak _Container;
        private Stream lastStream;
        private FileAccess lastAccess;

        public RPakFile(GenomePakFilePart p)
        {
            _Native = p;
            _Container = p._Container;
        }

        public override EFile[] Children
        {
            get
            {
                if (_Native is GenomePakDirectory)
                {
                    EFile[] f = new EFile[_Native.Children.Count];
                    for (int i = 0; i < f.Length; i++)
                        f[i] = new RPakFile(_Native.Children[i]);
                    return f;
                }
                else return null;
            }
        }

        public override string Extension
        {
            get
            {
                if (IsDirectory) return string.Empty;
                int i = _Native.Name.Length - 1;
                while(_Native.Name[i] != '.') i--;
                return _Native.Name.Substring(i, _Native.Name.Length - i);
            }
        }

        public override bool IsDirectory
        {
            get
            {
                return _Native is GenomePakDirectory;
            }
        }

        public override bool IsOpenable
        {
            get
            {
                return _Native is GenomePakFile;
            }
        }

        public override string Name
        {
            get
            {
                return _Native.Name;
            }
        }

        public override EFile Parent
        {
            get
            {
                return new RPakFile(_Native.Parent);
            }
        }

        public override string Path
        {
            get
            {
                return _Native.FullName;
            }
        }

        public override EFileReader Reader
        {
            get
            {
                throw new Exception("");
            }
        }

        public override Stream Open(FileAccess fA)
        {
            if (lastStream != null)
                throw new Exception("File was not closed!");
            lastStream =  _Container.OpenFile(this, fA);
            lastAccess = fA;
            return lastStream;
        }

        public override void Close()
        {
            if((lastAccess & FileAccess.Write) == FileAccess.Write)
                _Container.CloseFile(this, lastStream);
            lastStream = null;
        }

        public override EFile GetChild(string name)
        {
            foreach (GenomePakFilePart f in _Native.Children)
                if (f.Name == name)
                    return new RPakFile(f);
            return null;
        }

        public override void Create(FileMode fM)
        {
            throw new Exception();
        }
    }

    public sealed class GenomePak
    {
        Stream m_Stream;
        public GenomePakDirectory root;
        public string rootFolderLoc;

        public GenomePak(EFile F, Dictionary<string, GenomePakFile> files, bool DoOverwrite = false)
        {
            rootFolderLoc = F.Path.Replace(FileManager.g_pGamepath, "").ToLower().Replace(".pak", "") + "\\";
            m_Stream = F.Open(FileAccess.Read);
            BinaryReader bReader = new BinaryReader(m_Stream);

            // G3V0 detection (ported from android-pak): magic "G3V0" at offset 4.
            m_Stream.Position = 0L;
            byte[] hdr = new byte[8];
            int hr = m_Stream.Read(hdr, 0, 8);
            bool isG3V0 = hr >= 8 && hdr[4] == (byte)'G' && hdr[5] == (byte)'3' && hdr[6] == (byte)'V' && hdr[7] == (byte)'0';
            if (isG3V0)
            {
                m_Stream.Position = 0L;
                byte[] data = ReadAllBytesCompat(m_Stream);
                G3PakArchive pak = G3PakArchive.Read(data);
                root = BuildG3V0Root(pak);
                if (files != null) IndexFiles(root, files, DoOverwrite);
                m_Stream.Position = 0L;
                return;
            }

            m_Stream.Position = 24L;
            long DataOffset = m_Stream.ReadLong();
            long RootOffset = m_Stream.ReadLong();
            long VolumeSize = m_Stream.ReadLong();
            bReader.BaseStream.Position = (long)RootOffset;
            root = new GenomePakDirectory(bReader, null, this);
            if (files == null)
                return;
            IndexFiles(root, files, DoOverwrite);
        }

        private static void IndexFiles(GenomePakDirectory rootDir, Dictionary<string, GenomePakFile> files, bool doOverwrite)
        {
            Stack<GenomePakDirectory> dirs = new Stack<GenomePakDirectory>();
            dirs.Push(rootDir);
            while (dirs.Count != 0)
            {
                GenomePakDirectory cd = dirs.Pop();
                foreach (GenomePakFilePart q in cd.Children)
                {
                    if (q is GenomePakDirectory)
                    {
                        dirs.Push(q as GenomePakDirectory);
                    }
                    else if(q is GenomePakFile)
                    {
                        if (!files.ContainsKey(q.nameCAP))
                            files.Add(q.nameCAP, (GenomePakFile)q);
                        else if (doOverwrite)
                            files[q.nameCAP] = (GenomePakFile)q;
                        else throw new Exception();
                    }
                }
            }
        }

        private GenomePakDirectory BuildG3V0Root(G3PakArchive pak)
        {
            GenomePakDirectory rootDir = new GenomePakDirectory(string.Empty, null, this, new List<GenomePakFilePart>());
            Dictionary<string, GenomePakDirectory> dirs = new Dictionary<string, GenomePakDirectory>(StringComparer.OrdinalIgnoreCase);
            dirs[string.Empty] = rootDir;
            for (int i = 0; i < pak.Entries.Count; i++)
            {
                G3PakArchive.Entry e = pak.Entries[i];
                string name = (e.Name ?? string.Empty).Replace('\\', '/');
                int slash = name.LastIndexOf('/');
                string dir = slash >= 0 ? name.Substring(0, slash) : string.Empty;
                string leaf = slash >= 0 ? name.Substring(slash + 1) : name;
                GenomePakDirectory parent = EnsureG3Dir(rootDir, dirs, dir);
                GenomePakFile pf = new GenomePakFile(leaf, parent, this, e.Offset, e.PackedSize, e.Size, e.Compression);
                parent.Children.Add(pf);
            }
            return rootDir;
        }

        private GenomePakDirectory EnsureG3Dir(GenomePakDirectory rootDir, Dictionary<string, GenomePakDirectory> dirs, string dir)
        {
            if (string.IsNullOrEmpty(dir)) return rootDir;
            GenomePakDirectory existing;
            if (dirs.TryGetValue(dir, out existing)) return existing;
            int slash = dir.LastIndexOf('/');
            string parentDir = slash >= 0 ? dir.Substring(0, slash) : string.Empty;
            string leaf = slash >= 0 ? dir.Substring(slash + 1) : dir;
            GenomePakDirectory parent = EnsureG3Dir(rootDir, dirs, parentDir);
            GenomePakDirectory node = new GenomePakDirectory(leaf, parent, this, new List<GenomePakFilePart>());
            parent.Children.Add(node);
            dirs[dir] = node;
            return node;
        }

        private static byte[] ReadAllBytesCompat(Stream s)
        {
            if (s is MemoryStream)
            {
                MemoryStream ms0 = (MemoryStream)s;
                return ms0.ToArray();
            }
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
            return ms.ToArray();
        }

        public Stream OpenFile(RPakFile f, FileAccess fA)
        {
            if (f._Native is GenomePakDirectory) return null;
            return (f._Native as GenomePakFile).OpenInNewStream(m_Stream, fA);
        }

        public void CloseFile(RPakFile f, Stream newStream)
        {
            newStream.Position = 0L;
            (f._Native as GenomePakFile).Invalidate();
            Stream oldStream = (f._Native as GenomePakFile).OpenInNewStream(m_Stream, FileAccess.Read);
            bool same = oldStream.StreamsContentsAreEqual(newStream);
            oldStream.Close();
            if (!same)
            {
                System.IO.Stream FS = FileManager.GetPhysicalFileLocation(f.Path).Open(FileAccess.Write);
                FS.Write(newStream.GetAllBytes(), 0, (int)newStream.Length);
                FS.Flush();
                FS.Close();
            }
        }
    }
}
