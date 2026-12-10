using System.Text;
using System.Numerics;
using GenomeWorldEditor.Dx11.Formats.World;
using GenomeWorldEditor.Dx11.Rendering;

namespace GenomeWorldEditor.Dx11.WinForms.UI;

public sealed class WorldIndexForm : Form
{
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private readonly Label _status = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
    private readonly WorldIndex _index = new();
    private readonly ResourceResolver _resolver = new();

    public WorldIndexForm()
    {
        Text = "World Index (Vortice)";
        Width = 1300;
        Height = 800;
        StartPosition = FormStartPosition.CenterParent;

        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var open = new Button { Text = "Open world files...", AutoSize = true };
        var addRoot = new Button { Text = "Add assets folder...", AutoSize = true };
        var buildScene = new Button { Text = "Build Scene (viewport)", AutoSize = true };
        var clear = new Button { Text = "Clear", AutoSize = true };
        open.Click += (_, _) => OpenFiles();
        addRoot.Click += (_, _) => AddAssetsRoot();
        buildScene.Click += (_, _) => BuildScene();
        clear.Click += (_, _) => { _index.Instances.Clear(); _index.Cells.Clear(); RefreshGrid(); };
        tools.Controls.Add(open);
        tools.Controls.Add(addRoot);
        tools.Controls.Add(buildScene);
        tools.Controls.Add(clear);

        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", DataPropertyName = "Idx", Width = 50 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Entity", DataPropertyName = "EntityName", Width = 240 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Mesh/Ref", DataPropertyName = "Ref", Width = 320 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "File", DataPropertyName = "FileUri", Width = 260 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Sector", DataPropertyName = "SecName", Width = 140 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "X", DataPropertyName = "X", Width = 70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Y", DataPropertyName = "Y", Width = 70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Z", DataPropertyName = "Z", Width = 70 });
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Actor", DataPropertyName = "Actor", Width = 50 });

        Controls.Add(_grid);
        Controls.Add(_status);
        Controls.Add(tools);
    }

    private void AddAssetsRoot()
    {
        using var dlg = new FolderBrowserDialog { Description = "Select folder with extracted meshes/materials/textures" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _resolver.AddRoot(dlg.SelectedPath);
        _status.Text = "Indexing assets folder...";
        _resolver.IndexRoots();
        _status.Text = $"Assets indexed. Instances: {_index.Instances.Count}";
    }

    private void OpenFiles()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "World (*.secdat;*.sec;*.node;*.lrentdat)|*.secdat;*.sec;*.node;*.lrentdat|All files (*.*)|*.*",
            Multiselect = true,
            Title = "Open world files"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        int added = 0;
        var errors = new StringBuilder();
        foreach (string path in dlg.FileNames)
        {
            try { added += LoadOne(path); }
            catch (Exception ex) { errors.AppendLine(path + ": " + ex.Message); }
        }
        RefreshGrid();
        _status.Text = $"Instances: {_index.Instances.Count} (+{added})  Cells: {_index.Cells.Count}";
        if (errors.Length > 0) MessageBox.Show(this, errors.ToString(), "Load warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private int LoadOne(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        byte[] data = File.ReadAllBytes(path);
        int before = _index.Instances.Count;
        if (ext == ".node")
        {
            NodeFile nf = NodeFile.Read(data);
            for (int i = 0; i < nf.MeshRefs.Count; i++)
            {
                var m = nf.MeshRefs[i];
                _index.Add(new WorldIndex.Inst(path, m.MeshFileName, m.WorldMatrix, false, m.EntityName, Path.GetFileName(path)));
            }
            for (int i = 0; i < nf.SptRefs.Count; i++)
            {
                var s = nf.SptRefs[i];
                _index.Add(new WorldIndex.Inst(path, s.SptFileName, s.WorldMatrix, false, true, s.EntityName, Path.GetFileName(path), ""));
            }
        }
        else if (ext == ".lrentdat")
        {
            WorldFile wf = WorldFile.Open(data, path);
            for (int i = 0; i < wf.Ents.Count; i++)
            {
                var e = wf.Ents[i];
                if (string.IsNullOrEmpty(e.Mesh)) continue;
                _index.Add(new WorldIndex.Inst(path, e.Mesh, e.World, false, e.Name ?? "", Path.GetFileName(path)));
            }
        }
        else if (ext == ".secdat" || ext == ".sec")
        {
            SecDat sec = SecDat.Read(data);
            string baseDir = Path.GetDirectoryName(path) ?? "";
            foreach (string nf in sec.NodeFiles)
            {
                string p = ResolveNear(path, baseDir, nf);
                if (p != null) LoadOne(p);
            }
            foreach (string lf in sec.LrentdatFiles)
            {
                string p = ResolveNear(path, baseDir, lf);
                if (p != null) LoadOne(p);
            }
        }
        else
        {
            throw new NotSupportedException("Unsupported extension: " + ext);
        }
        return _index.Instances.Count - before;
    }

    private static string? ResolveNear(string secPath, string baseDir, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string n = name.Replace('\\', '/');
        string leaf = Path.GetFileName(n);
        string p = Path.Combine(baseDir, leaf);
        if (File.Exists(p)) return p;
        p = Path.Combine(baseDir, n);
        if (File.Exists(p)) return p;
        return null;
    }

    private void BuildScene()
    {
        if (_index.Instances.Count == 0)
        {
            MessageBox.Show(this, "No world instances loaded.", "Build Scene", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _status.Text = "Building scene...";
        var scene = new LoadedScene();
        int loaded = 0, missing = 0;
        var meshCache = new Dictionary<string, LoadedMeshData?>(StringComparer.OrdinalIgnoreCase);
        var texCache = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);

        int max = Math.Min(_index.Instances.Count, 500); // safety cap
        for (int i = 0; i < max; i++)
        {
            var inst = _index.Instances[i];
            string key = inst.Ref ?? "";
            if (!meshCache.TryGetValue(key, out var mesh))
            {
                try { mesh = _resolver.LoadMeshByName(inst.Ref); }
                catch { mesh = null; }
                meshCache[key] = mesh;
            }
            if (mesh == null) { missing++; continue; }

            byte[]? tex = null;
            string matName = mesh.SubMeshes.Length > 0 ? mesh.SubMeshes[0].MaterialName : "";
            if (!string.IsNullOrWhiteSpace(matName))
            {
                if (!texCache.TryGetValue(matName, out tex))
                {
                    try { tex = _resolver.TryLoadTextureDdsForMaterial(matName); } catch { tex = null; }
                    texCache[matName] = tex;
                }
            }

            Matrix4x4 transform = Matrix4x4.Identity;
            if (inst.WorldMatrix != null && inst.WorldMatrix.Length >= 16)
                transform = MatrixFromRowMajor(inst.WorldMatrix);

            scene.Items.Add(new LoadedScene.Item { Mesh = mesh, Transform = transform, TextureDds = tex });
            loaded++;
        }

        ComputeSceneBounds(scene);
        MeshViewport.SetScene(scene);
        _status.Text = $"Scene built: {loaded} meshes, {missing} missing, cap {max}/{_index.Instances.Count}.";
    }

    private static Matrix4x4 MatrixFromRowMajor(float[] m)
    {
        // WorldMatrix in our data is stored as 16 floats (row-major like original code used).
        return new Matrix4x4(
            m[0], m[1], m[2], m[3],
            m[4], m[5], m[6], m[7],
            m[8], m[9], m[10], m[11],
            m[12], m[13], m[14], m[15]);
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
            var lo = c - new Vector3(r);
            var hi = c + new Vector3(r);
            min = Vector3.Min(min, lo); max = Vector3.Max(max, hi); has = true;
        }
        if (has)
        {
            scene.Center = (min + max) * 0.5f;
            Vector3 ext = max - min;
            scene.Radius = Math.Max(ext.X, Math.Max(ext.Y, ext.Z)) * 0.5f;
            if (scene.Radius < 0.0001f) scene.Radius = 1f;
        }
    }

    private void RefreshGrid()
    {
        var rows = new List<Row>(_index.Instances.Count);
        for (int i = 0; i < _index.Instances.Count; i++)
        {
            var it = _index.Instances[i];
            rows.Add(new Row
            {
                Idx = i,
                EntityName = it.EntityName,
                Ref = it.Ref,
                FileUri = Path.GetFileName(it.FileUri),
                SecName = it.SecName,
                X = it.Cx,
                Y = it.Cy,
                Z = it.Cz,
                Actor = it.Actor
            });
        }
        _grid.DataSource = null;
        _grid.DataSource = rows;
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
