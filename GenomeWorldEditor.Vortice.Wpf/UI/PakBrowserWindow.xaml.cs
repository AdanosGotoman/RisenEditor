using GenomeWorldEditor.Dx11.Formats.Mesh;
using GenomeWorldEditor.Dx11.Formats.Pak;
using GenomeWorldEditor.Dx11.Rendering;
using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal partial class PakBrowserWindow : Window
{
    private readonly PakStore _store;
    private readonly List<Row> _all = new();
    public Action<string, byte[]>? BuildWorldAction { get; set; }

    public PakBrowserWindow(PakStore store)
    {
        _store = store;
        InitializeComponent();
        RefreshList();
    }

    private void AddPak_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "G3 PAK (*.pak;*.p00;*.p01;*.p02;*.p03;*.mod)|*.pak;*.p00;*.p01;*.p02;*.p03;*.mod|All files (*.*)|*.*", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var p in dlg.FileNames)
        {
            try { _store.Add(p); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "PAK add error"); }
        }
        RefreshList();
    }

    private void RefreshList()
    {
        _all.Clear();
        foreach (var pak in _store.Paks)
        {
            string pakName = Path.GetFileName(pak.PakPath) ?? string.Empty;
            foreach (var e in pak.Archive.Entries)
            {
                _all.Add(new Row { Name = e.Name, Size = e.Size, PackedSize = e.PackedSize, Compression = e.Compression, Offset = e.Offset, PakName = pakName, Entry = e, Pak = pak });
            }
        }
        ApplyFilter();
        StatusText.Text = $"PAKs: {_store.Paks.Count}  Entries: {_all.Count}";
    }

    private void ApplyFilter()
    {
        string f = FilterBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(f)) { Grid.ItemsSource = _all.ToList(); return; }
        Grid.ItemsSource = _all.Where(r => r.Name.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void FilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();

    private Row? Selected() => Grid.SelectedItem as Row;

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        var rows = Grid.SelectedItems.Cast<Row>().ToList();
        if (rows.Count == 0) return;
        var dlg = new OpenFolderDialog { Title = "Select extract folder" };
        if (dlg.ShowDialog(this) != true) return;
        int ok = 0;
        foreach (var r in rows)
        {
            try
            {
                byte[] data = r.Pak.VolumePaths.Length > 1 ? r.Pak.Archive.ReadEntry(r.Entry, r.Pak.VolumePaths) : r.Pak.Archive.ReadEntry(r.Entry, r.Pak.PakPath);
                string outPath = Path.Combine(dlg.FolderName, r.Name.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
                File.WriteAllBytes(outPath, data);
                ok++;
            }
            catch { }
        }
        StatusText.Text = $"Extracted {ok}/{rows.Count} to {dlg.FolderName}";
    }

    private void OpenMesh_Click(object sender, RoutedEventArgs e)
    {
        var r = Selected();
        if (r == null) return;
        try
        {
            string ext = Path.GetExtension(r.Name).ToLowerInvariant();
            byte[] data = r.Pak.VolumePaths.Length > 1 ? r.Pak.Archive.ReadEntry(r.Entry, r.Pak.VolumePaths) : r.Pak.Archive.ReadEntry(r.Entry, r.Pak.PakPath);
            XmshData mesh = (ext == ".xact" || ext == "._xmac") ? ToXmshData(XactGeometryParser.Parse(data, r.Name)) : XmshParser.Parse(data);
            var loaded = BuildLoadedMesh(mesh);
            // bind textures from PAK
            var resolver = new WpfResourceResolver { Paks = _store };
            foreach (var sm in loaded.SubMeshes)
            {
                var tex = resolver.TryLoadTextureDdsForMaterial(sm.MaterialName);
                if (tex != null) sm.TextureDds = tex;
            }
            MeshViewport.SetMesh(loaded);
            StatusText.Text = $"Loaded mesh: {r.Name} ({mesh.SubMeshes.Count} submeshes)";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.ToString(), "Mesh open error"); }
    }

    private void OpenTexture_Click(object sender, RoutedEventArgs e)
    {
        var r = Selected();
        if (r == null) return;
        try
        {
            byte[] data = r.Pak.VolumePaths.Length > 1 ? r.Pak.Archive.ReadEntry(r.Entry, r.Pak.VolumePaths) : r.Pak.Archive.ReadEntry(r.Entry, r.Pak.PakPath);
            string ext = Path.GetExtension(r.Name).ToLowerInvariant();
            byte[] payload = (ext == ".ximg" || ext == "._ximg") ? XimgParser.Parse(data).Payload : data;
            MeshViewport.SetTextureDds(payload);
            StatusText.Text = $"Texture sent to viewport: {r.Name}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.ToString(), "Texture open error"); }
    }

    private void OpenWorld_Click(object sender, RoutedEventArgs e)
    {
        var r = Selected();
        if (r == null) return;
        try
        {
            byte[] data = r.Pak.VolumePaths.Length > 1 ? r.Pak.Archive.ReadEntry(r.Entry, r.Pak.VolumePaths) : r.Pak.Archive.ReadEntry(r.Entry, r.Pak.PakPath);
            if (BuildWorldAction != null)
            {
                BuildWorldAction(r.Name, data);
                StatusText.Text = $"World sent to build: {r.Name}";
            }
            else
            {
                StatusText.Text = $"World loaded (no builder): {r.Name} bytes={data.Length}";
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.ToString(), "World open error"); }
    }

    private static XmshData ToXmshData(XactMeshData act)
    {
        var mesh = new XmshData();
        foreach (var s in act.SubMeshes)
        {
            var sm = new XmshData.SubMesh();
            sm.MaterialName = s.MaterialName; sm.Positions.AddRange(s.Positions); sm.Uvws.AddRange(s.Uvws); sm.Indices.AddRange(s.Indices);
            mesh.SubMeshes.Add(sm);
        }
        return mesh;
    }

    private static LoadedMeshData BuildLoadedMesh(XmshData mesh)
    {
        var data = new LoadedMeshData();
        var subs = new List<LoadedMeshData.Sub>(mesh.SubMeshes.Count);
        var min = new System.Numerics.Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new System.Numerics.Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool hasPos = false;
        foreach (var sm in mesh.SubMeshes)
        {
            int vcount = sm.Positions.Count / 3;
            if (vcount == 0 || sm.Indices.Count == 0) continue;
            var verts = new GenomeWorldEditor.Dx11.Geometry.VertexPositionNormalTexture[vcount];
            for (int i = 0; i < vcount; i++)
            {
                int o = i * 3;
                var p = new System.Numerics.Vector3(sm.Positions[o], sm.Positions[o + 1], sm.Positions[o + 2]);
                var uv = i * 3 < sm.Uvws.Count ? new System.Numerics.Vector2(sm.Uvws[i * 3], sm.Uvws[i * 3 + 1]) : System.Numerics.Vector2.Zero;
                verts[i] = new GenomeWorldEditor.Dx11.Geometry.VertexPositionNormalTexture(p, System.Numerics.Vector3.UnitY, uv);
                min = System.Numerics.Vector3.Min(min, p); max = System.Numerics.Vector3.Max(max, p); hasPos = true;
            }
            var normals = new System.Numerics.Vector3[vcount];
            for (int i = 0; i + 2 < sm.Indices.Count; i += 3)
            {
                int ia = (int)sm.Indices[i]; int ib = (int)sm.Indices[i + 1]; int ic = (int)sm.Indices[i + 2];
                if ((uint)ia >= (uint)vcount || (uint)ib >= (uint)vcount || (uint)ic >= (uint)vcount) continue;
                var a = verts[ia].Position; var b = verts[ib].Position; var c = verts[ic].Position;
                var n = System.Numerics.Vector3.Cross(b - a, c - a); float len = n.Length(); if (len > 1e-8f) n /= len; else n = System.Numerics.Vector3.UnitY;
                normals[ia] += n; normals[ib] += n; normals[ic] += n;
            }
            for (int i = 0; i < vcount; i++) { var n = normals[i]; float len = n.Length(); n = len > 1e-8f ? n / len : System.Numerics.Vector3.UnitY; verts[i] = new GenomeWorldEditor.Dx11.Geometry.VertexPositionNormalTexture(verts[i].Position, n, verts[i].TextureCoordinate); }
            subs.Add(new LoadedMeshData.Sub { Vertices = verts, Indices = sm.Indices.ToArray(), MaterialName = sm.MaterialName });
        }
        data.SubMeshes = subs.ToArray();
        if (hasPos) { data.Center = (min + max) * 0.5f; var extv = max - min; data.Radius = Math.Max(extv.X, Math.Max(extv.Y, extv.Z)) * 0.5f; if (data.Radius < 0.0001f) data.Radius = 1f; }
        return data;
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public long Size { get; set; }
        public long PackedSize { get; set; }
        public uint Compression { get; set; }
        public long Offset { get; set; }
        public string PakName { get; set; } = "";
        public G3PakArchive.Entry Entry { get; set; } = null!;
        public PakStore.PakItem Pak { get; set; } = null!;
    }
}
