using GenomeWorldEditor.Dx11.Formats.Pak;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal sealed class PakStore
{
    public sealed class PakItem
    {
        public string PakPath = "";
        public byte[] Data = Array.Empty<byte>();
        public G3PakArchive Archive = null!;
    }

    private readonly List<PakItem> _paks = new();
    public IReadOnlyList<PakItem> Paks => _paks;

    public void Add(string path)
    {
        byte[] data = System.IO.File.ReadAllBytes(path);
        var arch = G3PakArchive.Read(data);
        _paks.Add(new PakItem { PakPath = path, Data = data, Archive = arch });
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
        return found.Value.pak.Archive.ReadEntry(found.Value.entry, found.Value.pak.Data);
    }
}
