using GenomeWorldEditor.Dx11.Formats.Pak;
using System.IO;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal sealed class PakStore
{
    public sealed class PakItem
    {
        public string PakPath = "";
        public string[] VolumePaths = Array.Empty<string>();
        public G3PakArchive Archive = null!;
    }

    private readonly List<PakItem> _paks = new();
    public IReadOnlyList<PakItem> Paks => _paks;

    public void Add(string path)
    {
        string[] vols = ResolveVolumes(path);
        var arch = G3PakArchive.Read(vols[0]);
        _paks.Add(new PakItem { PakPath = path, VolumePaths = vols, Archive = arch });
    }

    private static string[] ResolveVolumes(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string dir = Path.GetDirectoryName(path) ?? ".";
        string name = Path.GetFileName(path);
        // .p00/.p01...
        if (ext.Length == 4 && ext.StartsWith(".p") && char.IsDigit(ext[2]) && char.IsDigit(ext[3]))
        {
            string baseName = name.Substring(0, name.Length - 4);
            var list = new List<string>();
            for (int i = 0; i < 100; i++)
            {
                string p = Path.Combine(dir, baseName + ".p" + i.ToString("00"));
                if (File.Exists(p)) list.Add(p); else if (i > 0) break;
            }
            if (list.Count > 0) return list.ToArray();
        }
        return new[] { path };
    }

    public (PakItem pak, G3PakArchive.Entry entry)? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string leaf = System.IO.Path.GetFileName(name.Replace('\\', '/'));
        for (int i = _paks.Count - 1; i >= 0; i--)
        {
            var pak = _paks[i];
            for (int j = 0; j < pak.Archive.Entries.Count; j++)
            {
                var e = pak.Archive.Entries[j];
                var en = e.Name?.Replace('\\', '/') ?? "";
                if (string.Equals(System.IO.Path.GetFileName(en), leaf, StringComparison.OrdinalIgnoreCase))
                    return (pak, e);
            }
        }
        return null;
    }

    public byte[]? ReadByName(string? name)
    {
        var found = Find(name);
        if (found == null) return null;
        var pak = found.Value.pak;
        if (pak.VolumePaths.Length > 1)
            return pak.Archive.ReadEntry(found.Value.entry, pak.VolumePaths);
        return pak.Archive.ReadEntry(found.Value.entry, pak.PakPath);
    }
}
