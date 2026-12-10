using System.Text;
using GenomeWorldEditor.Dx11.Formats.World;

namespace GenomeWorldEditor.Dx11.WinForms.UI;

public sealed class WorldIndexForm : Form
{
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private readonly Label _status = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
    private readonly WorldIndex _index = new();
    private readonly List<WorldIndex.Inst> _view = new();

    public WorldIndexForm()
    {
        Text = "World Index (Vortice)";
        Width = 1200;
        Height = 800;
        StartPosition = FormStartPosition.CenterParent;

        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var open = new Button { Text = "Open .sec/.secdat/.node/.lrentdat...", AutoSize = true };
        var clear = new Button { Text = "Clear", AutoSize = true };
        open.Click += (_, _) => OpenFiles();
        clear.Click += (_, _) => { _index.Instances.Clear(); _index.Cells.Clear(); RefreshGrid(); };
        tools.Controls.Add(open);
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
        // common case: secdat references names without extension quirks
        return null;
    }

    private void RefreshGrid()
    {
        _view.Clear();
        _view.AddRange(_index.Instances);
        // simple projection for grid
        var rows = new List<Row>(_view.Count);
        for (int i = 0; i < _view.Count; i++)
        {
            var it = _view[i];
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
