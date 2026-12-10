using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Minimal .xact parser/probe (skeleton port): header info + best-effort embedded string refs.</summary>
    public sealed class XactData
    {
        public string SourceName = string.Empty;
        public int Size;
        public string Magic = string.Empty;
        public readonly List<string> Strings = new List<string>();
        public readonly List<string> MeshHints = new List<string>();
        public readonly List<string> MaterialHints = new List<string>();
    }

    public static class XactParser
    {
        public static XactData Parse(string path) => Parse(File.ReadAllBytes(path), Path.GetFileName(path));
        public static XactData Parse(byte[] data, string sourceName = "")
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var res = new XactData { SourceName = sourceName ?? "", Size = data.Length };
            if (data.Length >= 8) res.Magic = Encoding.ASCII.GetString(data, 0, 8).TrimEnd('\0', ' ');

            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                if (b >= 32 && b <= 126) { sb.Append((char)b); continue; }
                Flush(sb, res);
            }
            Flush(sb, res);

            var seenM = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenT = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < res.Strings.Count; i++)
            {
                string s = res.Strings[i];
                string low = s.ToLowerInvariant();
                if ((low.EndsWith(".xcmsh") || low.EndsWith(".xlmsh") || low.EndsWith("._xmsh") || low.EndsWith(".xskn")) && seenM.Add(s))
                    res.MeshHints.Add(s);
                if ((low.EndsWith("._xmat") || low.EndsWith(".xshmat") || low.EndsWith(".ximg") || low.EndsWith("._ximg")) && seenT.Add(s))
                    res.MaterialHints.Add(s);
            }
            return res;
        }

        private static void Flush(StringBuilder sb, XactData res)
        {
            if (sb.Length >= 4)
            {
                string s = sb.ToString();
                bool hasLetter = false;
                for (int i = 0; i < s.Length; i++) if (char.IsLetter(s[i])) { hasLetter = true; break; }
                if (hasLetter && res.Strings.Count < 5000) res.Strings.Add(s);
            }
            sb.Clear();
        }
    }
}
