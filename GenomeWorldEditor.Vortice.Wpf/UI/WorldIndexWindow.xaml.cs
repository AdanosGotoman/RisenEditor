using GenomeWorldEditor.Dx11.Formats.World;
using GenomeWorldEditor.Dx11.Rendering;
using Microsoft.Win32;
using System.IO;
using System.Numerics;
using System.Text;
using System.Windows;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal partial class WorldIndexWindow : Window
{
    private readonly WorldIndex _index = new();
    private readonly WpfResourceResolver _resolver = new();
    public PakStore? Paks { get => _resolver.Paks; set => _resolver.Paks = value; }
    public void AddAssetsRoot(string path) { _resolver.AddRoot(path); _resolver.IndexRoots(); }

    public WorldIndexWindow() { InitializeComponent(); }

    private void OpenFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "World (*.secdat;*.sec;*.node;*.lrentdat)|*.secdat;*.sec;*.node;*.lrentdat|All files (*.*)|*.*", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        int added = 0; var errors = new StringBuilder();
        foreach (var path in dlg.FileNames) { try { added += LoadOne(path); } catch (Exception ex) { errors.AppendLine(path + ": " + ex.Message); } }
        RefreshGrid();
        StatusText.Text = $"Instances: {_index.Instances.Count} (+{added})  Cells: {_index.Cells.Count}";
        if (errors.Length > 0) MessageBox.Show(this, errors.ToString(), "Load warnings");
    }

    private void AddAssets_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select folder with extracted meshes/materials/textures" };
        if (dlg.ShowDialog(this) != true) return;
        _resolver.AddRoot(dlg.FolderName);
        StatusText.Text = "Indexing assets folder...";
        _resolver.IndexRoots();
        StatusText.Text = $"Assets indexed. Instances: {_index.Instances.Count}";
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _index.Instances.Clear();
        _index.Cells.Clear();
        RefreshGrid();
        StatusText.Text = "Cleared.";
    }

    public int LoadFromBytes(string name, byte[] data)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        int before = _index.Instances.Count;
        if (ext == ".node")
        {
            NodeFile nf = NodeFile.Read(data);
            foreach (var m in nf.MeshRefs) _index.Add(new WorldIndex.Inst(name, m.MeshFileName, m.WorldMatrix, false, m.EntityName, Path.GetFileName(name)));
            foreach (var s in nf.SptRefs) _index.Add(new WorldIndex.Inst(name, s.SptFileName, s.WorldMatrix, false, true, s.EntityName, Path.GetFileName(name), ""));
        }
        else if (ext == ".lrentdat")
        {
            WorldFile wf = WorldFile.Open(data, name);
            foreach (var ent in wf.Ents) { if (!string.IsNullOrEmpty(ent.Mesh)) _index.Add(new WorldIndex.Inst(name, ent.Mesh, ent.World, false, ent.Name ?? "", Path.GetFileName(name))); }
        }
        else if (ext == ".secdat" || ext == ".sec")
        {
            SecDat sec = SecDat.Read(data);
            // resolve siblings from PAK when available
            if (Paks != null)
            {
                foreach (string nf in sec.NodeFiles)
                {
                    var b = Paks.ReadByName(nf);
                    if (b != null) LoadFromBytes(nf, b);
                }
                foreach (string lf in sec.LrentdatFiles)
                {
                    var b = Paks.ReadByName(lf);
                    if (b != null) LoadFromBytes(lf, b);
                }
            }
        }
        else throw new NotSupportedException("Unsupported extension: " + ext);
        return _index.Instances.Count - before;
    }

    private int LoadOne(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        int added = LoadFromBytes(path, data);
        // if secdat, also try resolve siblings on disk
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".secdat" || ext == ".sec")
        {
            SecDat sec = SecDat.Read(data);
            string baseDir = Path.GetDirectoryName(path) ?? "";
            foreach (string nf in sec.NodeFiles) { string p = ResolveNear(baseDir, nf); if (p != null) LoadOne(p); }
            foreach (string lf in sec.LrentdatFiles) { string p = ResolveNear(baseDir, lf); if (p != null) LoadOne(p); }
        }
        return added;
    }

    private static string? ResolveNear(string baseDir, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string leaf = Path.GetFileName(name.Replace('\\', '/'));
        string p = Path.Combine(baseDir, leaf); if (File.Exists(p)) return p;
        p = Path.Combine(baseDir, name.Replace('\\', '/')); if (File.Exists(p)) return p;
        return null;
    }

    private void BuildScene_Click(object sender, RoutedEventArgs e)
    {
        if (_index.Instances.Count == 0) { MessageBox.Show(this, "No world instances loaded."); return; }
        StatusText.Text = "Building scene...";
        var scene = new LoadedScene();
        int loaded = 0, missing = 0;
        var meshCache = new Dictionary<string, LoadedMeshData?>(StringComparer.OrdinalIgnoreCase);
        var texCache = new Dictionary<string, WpfResourceResolver.MaterialTexInfo?>(StringComparer.OrdinalIgnoreCase);
        int max = Math.Min(_index.Instances.Count, 500);
        for (int i = 0; i < max; i++)
        {
            var inst = _index.Instances[i];
            string key = inst.Ref ?? "";
            if (!meshCache.TryGetValue(key, out var mesh)) { try { mesh = _resolver.LoadMeshByName(inst.Ref); } catch { mesh = null; } meshCache[key] = mesh; }
            if (mesh == null) { missing++; continue; }
            // clone mesh subs list so per-instance texture binding doesn't mutate cache badly
            var meshCopy = new LoadedMeshData { SourceName = mesh.SourceName, Center = mesh.Center, Radius = mesh.Radius };
            var subs = new LoadedMeshData.Sub[mesh.SubMeshes.Length];
            for (int si = 0; si < mesh.SubMeshes.Length; si++)
            {
                var src = mesh.SubMeshes[si];
                WpfResourceResolver.MaterialTexInfo? matInfo = null;
                if (!string.IsNullOrWhiteSpace(src.MaterialName))
                {
                    if (!texCache.TryGetValue(src.MaterialName, out matInfo)) { try { matInfo = _resolver.TryLoadMaterialTextures(src.MaterialName); } catch { matInfo = null; } texCache[src.MaterialName] = matInfo; }
                }
                subs[si] = new LoadedMeshData.Sub { Vertices = src.Vertices, Indices = src.Indices, MaterialName = src.MaterialName, TextureDds = matInfo?.DiffuseDds, SpecularDds = matInfo?.SpecularDds, NormalDds = matInfo?.NormalDds, AlphaBlend = matInfo?.HasAlpha ?? false };
            }
            meshCopy.SubMeshes = subs;
            Matrix4x4 transform = Matrix4x4.Identity;
            if (inst.WorldMatrix != null && inst.WorldMatrix.Length >= 16)
            {
                var m = inst.WorldMatrix;
                transform = new Matrix4x4(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]);
            }
            var c = System.Numerics.Vector3.Transform(meshCopy.Center, transform);
            scene.Items.Add(new LoadedScene.Item { Mesh = meshCopy, Transform = transform, WorldCenter = c, WorldRadius = meshCopy.Radius, Name = inst.EntityName });
            loaded++;
        }
        ComputeSceneBounds(scene);
        MeshViewport.SetScene(scene);
        StatusText.Text = $"Scene: {loaded} loaded, {missing} missing, cap {max}/{_index.Instances.Count}";
    }

    private static void ComputeSceneBounds(LoadedScene scene)
    {
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool has = false;
        for (int i = 0; i < scene.Items.Count; i++)
        {
            var it = scene.Items[i];
            Vector3 c = Vector3.Transform(it.Mesh.Center, it.Transform);
            float r = it.Mesh.Radius;
            min = Vector3.Min(min, c - new Vector3(r)); max = Vector3.Max(max, c + new Vector3(r)); has = true;
        }
        if (has) { scene.Center = (min + max) * 0.5f; var ext = max - min; scene.Radius = Math.Max(ext.X, Math.Max(ext.Y, ext.Z)) * 0.5f; if (scene.Radius < 0.0001f) scene.Radius = 1f; }
    }

    public void RefreshGridPublic() => RefreshGrid();

    private void RefreshGrid()
    {
        var rows = new List<Row>(_index.Instances.Count);
        for (int i = 0; i < _index.Instances.Count; i++)
        {
            var it = _index.Instances[i];
            rows.Add(new Row { Idx = i, EntityName = it.EntityName, Ref = it.Ref, FileUri = Path.GetFileName(it.FileUri), SecName = it.SecName, X = it.Cx, Y = it.Cy, Z = it.Cz, Actor = it.Actor });
        }
        Grid.ItemsSource = rows;
    }

    private sealed class Row
    {
        public int Idx { get; set; }
        public string EntityName { get; set; } = "";
        public string Ref { get; set; } = "";
        public string FileUri { get; set; } = "";
        public string SecName { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public bool Actor { get; set; }
    }
}
