using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Minimal .xshmat parser (G3 eCResourceShaderMaterial_PS) - extracts texture references.</summary>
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
        public static XshmatData Parse(byte[] data)
        {
            var res = new XshmatData();
            if (data == null || data.Length == 0) return res;
            // Try G3 Genome format first
            try
            {
                var g = new GenomeReader(data);
                var matObj = g.ReadObject();
                if (matObj != null && !string.IsNullOrEmpty(matObj.ClassName))
                {
                    res.Magic = matObj.ClassName;
                    // Scan all string properties for image paths / texture hints
                    CollectFromObject(matObj, res);
                    // Also scan remaining payload for eCImageResource2 strings
                    ScanStringsInBytes(data, res);
                    FinalizeHints(res);
                    if (res.TextureHints.Count > 0 || res.Strings.Count > 0) return res;
                }
            }
            catch { }

            // Fallback: heuristic string scan (works for many formats)
            try { ScanStringsInBytes(data, res); } catch { }
            FinalizeHints(res);
            return res;
        }

        public static XshmatData Parse(string path) => Parse(File.ReadAllBytes(path));

        private static void CollectFromObject(GPropertyObject obj, XshmatData res)
        {
            foreach (var kv in obj.Properties)
            {
                TryExtractStringValue(kv.Key, kv.Value, res);
                // nested object
                if (kv.Value?.Value != null && kv.Value.Value.Length > 16)
                {
                    // try to parse nested Genome object for ImageFilePath strings
                    try
                    {
                        var inner = new GenomeReader(kv.Value.Value);
                        var innerObj = inner.ReadObject();
                        if (innerObj != null && innerObj.Properties.Count > 0) CollectFromObject(innerObj, res);
                    }
                    catch { }
                }
            }
        }

        private static void TryExtractStringValue(string propName, GProperty prop, XshmatData res)
        {
            if (prop?.Value == null || prop.Value.Length == 0) return;
            // bCString is encoded as a raw string in some cases, or as bytes; try to decode printable strings
            string s = TryDecodePrintable(prop.Value);
            if (string.IsNullOrEmpty(s)) return;
            if (s.Length > 2 && s.Length < 260)
            {
                if (!res.Strings.Contains(s)) res.Strings.Add(s);
                string low = s.ToLowerInvariant();
                if (LooksLikeTexturePath(low))
                {
                    ClassifyTexture(s, low, res);
                }
            }
        }

        private static string TryDecodePrintable(byte[] bytes)
        {
            // try Latin1/ASCII string if mostly printable
            int printable = 0;
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b == 0 && i == bytes.Length - 1) continue;
                if (b >= 0x20 && b < 0x7F) printable++;
                else if (b == 0) { /* null terminator */ }
                else return string.Empty;
            }
            if (printable < 3) return string.Empty;
            int len = bytes.Length;
            if (len > 0 && bytes[len - 1] == 0) len--;
            return Encoding.Latin1.GetString(bytes, 0, len).Trim();
        }

        private static void ScanStringsInBytes(byte[] data, XshmatData res)
        {
            // extract printable runs that look like file paths
            var sb = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                byte b = data[i];
                if (b >= 0x20 && b < 0x7F)
                {
                    sb.Append((char)b);
                }
                else
                {
                    if (sb.Length >= 4)
                    {
                        string s = sb.ToString();
                        if (!res.Strings.Contains(s)) res.Strings.Add(s);
                        string low = s.ToLowerInvariant();
                        if (LooksLikeTexturePath(low)) ClassifyTexture(s, low, res);
                    }
                    sb.Clear();
                }
            }
            if (sb.Length >= 4)
            {
                string s = sb.ToString();
                if (!res.Strings.Contains(s)) res.Strings.Add(s);
                string low = s.ToLowerInvariant();
                if (LooksLikeTexturePath(low)) ClassifyTexture(s, low, res);
            }
        }

        private static bool LooksLikeTexturePath(string low)
        {
            return low.EndsWith(".ximg") || low.EndsWith("._ximg") || low.EndsWith(".dds") || low.EndsWith(".tga") ||
                   low.EndsWith(".png") || low.EndsWith(".jpg") ||
                   ((low.Contains(".ximg") || low.Contains("._ximg") || low.Contains(".dds")) && low.IndexOf('.') > 0);
        }

        private static void ClassifyTexture(string s, string low, XshmatData res)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in res.TextureHints) seen.Add(t);
            if (!seen.Contains(s)) res.TextureHints.Add(s);

            bool isTex = low.EndsWith(".ximg") || low.EndsWith("._ximg") || low.EndsWith(".dds") || low.EndsWith(".tga") || low.EndsWith(".png") || low.EndsWith(".jpg") || low.Contains(".ximg") || low.Contains("._ximg") || low.Contains(".dds");
            if (isTex)
            {
                if (res.DiffuseTexture.Length == 0 && (low.Contains("diff") || low.Contains("albedo") || low.Contains("_d.") || low.Contains("_c.") || (!low.Contains("norm") && !low.Contains("spec")))) res.DiffuseTexture = s;
                if (res.NormalTexture.Length == 0 && (low.Contains("norm") || low.Contains("_n.") || low.Contains("nrm"))) res.NormalTexture = s;
                if (res.SpecularTexture.Length == 0 && (low.Contains("spec") || low.Contains("_s."))) res.SpecularTexture = s;
                if (low.Contains("alpha") || low.Contains("mask") || low.Contains("opacity")) res.HasAlphaHint = true;
            }
            if (low.Contains("alpha") || low.Contains("opacity") || low.Contains("blend")) res.HasAlphaHint = true;
        }

        private static void FinalizeHints(XshmatData res)
        {
            // dedupe
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dedup = new List<string>();
            foreach (var t in res.TextureHints) { if (seen.Add(t)) dedup.Add(t); }
            res.TextureHints.Clear();
            res.TextureHints.AddRange(dedup);

            if (res.DiffuseTexture.Length == 0 && res.TextureHints.Count > 0) res.DiffuseTexture = res.TextureHints[0];
        }
    }
}
