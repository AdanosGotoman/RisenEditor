using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Minimal ._xmat/.xshmat parser: container header + best-effort texture string extraction.</summary>
    public sealed class XshmatData
    {
        public string Magic = string.Empty;
        public int PropOffset;
        public int PropLength;
        public int DataOffset;
        public int DataLength;
        public DateTime FileTime;
        public string FileExt = string.Empty;
        public readonly List<string> Strings = new List<string>();
        public readonly List<string> TextureHints = new List<string>();
        public string DiffuseTexture = string.Empty;
        public string NormalTexture = string.Empty;
        public string SpecularTexture = string.Empty;
        public bool HasAlphaHint;
    }

    public static class XshmatParser
    {
        public static XshmatData Parse(string path) => Parse(File.ReadAllBytes(path));
        public static XshmatData Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 40) throw new InvalidDataException("xshmat too small");
            var res = new XshmatData();
            res.Magic = Encoding.ASCII.GetString(data, 0, Math.Min(8, data.Length));
            res.PropOffset = BitConverter.ToInt32(data, 8);
            res.PropLength = BitConverter.ToInt32(data, 12);
            res.DataOffset = BitConverter.ToInt32(data, 16);
            res.DataLength = BitConverter.ToInt32(data, 20);
            long ft = BitConverter.ToInt64(data, 24);
            try { res.FileTime = DateTime.FromFileTime(ft); } catch { res.FileTime = DateTime.MinValue; }
            if (data.Length >= 40) res.FileExt = Encoding.ASCII.GetString(data, 32, 8).TrimEnd('\0', ' ');

            // Best-effort: extract printable ASCII strings.
            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                if (b >= 32 && b <= 126) { sb.Append((char)b); continue; }
                Flush(sb, res);
            }
            Flush(sb, res);

            // Heuristic texture hints
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < res.Strings.Count; i++)
            {
                string s = res.Strings[i];
                string low = s.ToLowerInvariant();
                bool isTex = low.EndsWith(".ximg") || low.EndsWith("._ximg") || low.EndsWith(".dds") || low.EndsWith(".tga") || low.EndsWith(".png") || low.EndsWith(".jpg");
                bool looks = isTex || low.Contains("diff") || low.Contains("norm") || low.Contains("spec");
                if (looks && seen.Add(s)) res.TextureHints.Add(s);
                if (isTex)
                {
                    if (res.DiffuseTexture.Length == 0 && (low.Contains("diff") || low.Contains("albedo") || low.Contains("_d.") || low.Contains("_c."))) res.DiffuseTexture = s;
                    if (res.NormalTexture.Length == 0 && (low.Contains("norm") || low.Contains("_n.") || low.Contains("nrm"))) res.NormalTexture = s;
                    if (res.SpecularTexture.Length == 0 && (low.Contains("spec") || low.Contains("_s."))) res.SpecularTexture = s;
                    if (low.Contains("alpha") || low.Contains("mask") || low.Contains("opacity")) res.HasAlphaHint = true;
                }
                if (low.Contains("alpha") || low.Contains("opacity") || low.Contains("blend")) res.HasAlphaHint = true;
            }
            if (res.DiffuseTexture.Length == 0 && res.TextureHints.Count > 0) res.DiffuseTexture = res.TextureHints[0];
            return res;
        }

        private static void Flush(StringBuilder sb, XshmatData res)
        {
            if (sb.Length >= 4)
            {
                string s = sb.ToString();
                // filter obvious junk
                bool hasLetter = false;
                for (int i = 0; i < s.Length; i++) if (char.IsLetter(s[i])) { hasLetter = true; break; }
                if (hasLetter) res.Strings.Add(s);
            }
            sb.Clear();
        }
    }
}
