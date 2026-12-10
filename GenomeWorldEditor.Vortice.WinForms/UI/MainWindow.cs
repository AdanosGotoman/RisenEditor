using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.Rendering;
using GenomeWorldEditor.Dx11.Formats.Pak;
using GenomeWorldEditor.Dx11.Formats.World;
using GenomeWorldEditor.Dx11.Formats.Mesh;
using System.Text;
using Timer = System.Windows.Forms.Timer;

namespace GenomeWorldEditor.Dx11.WinForms.UI;

public partial class MainWindow : Form
{
    private static readonly Color WindowBackground = Color.FromArgb(0xF3, 0xF3, 0xF3);

    private readonly Label deviceInfo = new()
    {
        AutoSize = true,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 2, 0, 10)
    };

    private readonly Control leftViewport = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Control rightViewport = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };

    private readonly Timer timer;
    private readonly IRenderer renderer;

    public MainWindow(IRenderer renderer, IDrawTarget drawTarget, CameraSettings camera)
    {
        this.renderer = renderer;

        InitializeComponent();
        Text = "Direct3D 11 Examples — WinForms";
        BackColor = WindowBackground;
        MinimumSize = new Size(640, 280);
        propertyGrid.SelectedObject = camera;
        propertyGrid.HelpBackColor = WindowBackground;

        InitializeContent(drawTarget);

        components ??= new System.ComponentModel.Container();
        timer = new Timer(components) { Interval = 20 };
        timer.Tick += Timer_Tick;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        var left = new WinFormsSwapChainHost(leftViewport, stretch: true);
        var right = new WinFormsSwapChainHost(rightViewport, stretch: false);
        var info = renderer.OnInit(left, right);
        deviceInfo.Text = $"Device: {info.AdapterName}  |  Feature level: {info.FeatureLevel}  |  Resolution: {info.Resolution}";
        timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        base.OnFormClosed(e);
    }

    private void InitializeContent(IDrawTarget drawTarget)
    {
        var tools = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 6),
            WrapContents = false
        };
        var openPak = new Button { AutoSize = true, Text = "Open PAK..." };
        var openWorld = new Button { AutoSize = true, Text = "Open World..." };
        var worldIndex = new Button { AutoSize = true, Text = "World Index..." };
        var openMesh = new Button { AutoSize = true, Text = "Open XMSH..." };
        var status = new Label { AutoSize = true, Text = "Formats: G3V0 PAK / .node .secdat .lrentdat / .xcmsh", Padding = new Padding(8, 8, 0, 0) };
        openPak.Click += (_, _) => OpenPakDialog();
        openWorld.Click += (_, _) => OpenWorldDialog();
        worldIndex.Click += (_, _) => new WorldIndexForm().Show(this);
        openMesh.Click += (_, _) => OpenMeshDialog();
        tools.Controls.Add(openPak);
        tools.Controls.Add(openWorld);
        tools.Controls.Add(worldIndex);
        tools.Controls.Add(openMesh);
        tools.Controls.Add(status);

        var toolbar = new DrawToolbar(drawTarget.SetDrawObject);
        foreach (var command in drawTarget.Commands)
        {
            toolbar.Register(command.Name, command.Label);
        }

        var viewports = new TableLayoutPanel
        {
            ColumnCount = 3,
            RowCount = 1,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        viewports.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        viewports.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 6));
        viewports.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        viewports.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        viewports.Controls.Add(leftViewport, 0, 0);
        viewports.Controls.Add(rightViewport, 2, 0);

        var content = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 3,
            Dock = DockStyle.Fill,
            Padding = new Padding(12)
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(tools, 0, 0);
        content.Controls.Add(toolbar, 0, 1);
        content.Controls.Add(deviceInfo, 0, 2);
        content.Controls.Add(viewports, 0, 3);
        Controls.Add(content);
        // Reserve the right-docked camera panel before filling the remaining area.
        content.BringToFront();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (WindowState != FormWindowState.Minimized)
        {
            renderer.OnRender();
        }
    }

    private void OpenPakDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "G3 PAK (*.pak;*.p00;*.p01;*.p02;*.p03;*.mod)|*.pak;*.p00;*.p01;*.p02;*.p03;*.mod|All files (*.*)|*.*",
            Title = "Open G3V0 PAK"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            byte[] data = File.ReadAllBytes(dlg.FileName);
            G3PakArchive pak = G3PakArchive.Read(data);
            var sb = new StringBuilder();
            sb.AppendLine($"File: {dlg.FileName}");
            sb.AppendLine($"Entries: {pak.Entries.Count}");
            int show = Math.Min(pak.Entries.Count, 500);
            for (int i = 0; i < show; i++)
            {
                var e = pak.Entries[i];
                sb.AppendLine($"{e.Name}  size={e.Size}  packed={e.PackedSize}  comp={e.Compression}  off=0x{e.Offset:X}");
            }
            if (pak.Entries.Count > show) sb.AppendLine($"... ({pak.Entries.Count - show} more)");
            ShowTextWindow("PAK: " + Path.GetFileName(dlg.FileName), sb.ToString());
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.ToString(), "PAK open error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenWorldDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "World files (*.node;*.secdat;*.lrentdat;*.lrentdat.json)|*.node;*.secdat;*.lrentdat;*.lrentdat.json|All files (*.*)|*.*",
            Title = "Open world file"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string path = dlg.FileName;
            var sb = new StringBuilder();
            sb.AppendLine($"File: {path}");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            byte[] data = File.ReadAllBytes(path);
            if (ext == ".node")
            {
                NodeFile node = NodeFile.Read(data);
                sb.AppendLine($"MeshRefs: {node.MeshRefs.Count}");
                sb.AppendLine($"SptRefs: {node.SptRefs.Count}");
                int show = Math.Min(node.MeshRefs.Count, 200);
                for (int i = 0; i < show; i++)
                {
                    var m = node.MeshRefs[i];
                    sb.AppendLine($"[mesh {i}] {m.EntityName} -> {m.MeshFileName}");
                }
                if (node.MeshRefs.Count > show) sb.AppendLine($"... ({node.MeshRefs.Count - show} more meshes)");
            }
            else if (ext == ".secdat")
            {
                SecDat sec = SecDat.Read(data);
                sb.AppendLine($"Version: {sec.Version}");
                sb.AppendLine($"NodeFiles: {sec.NodeFiles.Count}");
                sb.AppendLine($"LrentdatFiles: {sec.LrentdatFiles.Count}");
                int show = Math.Min(sec.NodeFiles.Count, 200);
                for (int i = 0; i < show; i++) sb.AppendLine($"[node {i}] {sec.NodeFiles[i]}");
                if (sec.NodeFiles.Count > show) sb.AppendLine($"... ({sec.NodeFiles.Count - show} more node files)");
                show = Math.Min(sec.LrentdatFiles.Count, 200);
                for (int i = 0; i < show; i++) sb.AppendLine($"[lrent {i}] {sec.LrentdatFiles[i]}");
                if (sec.LrentdatFiles.Count > show) sb.AppendLine($"... ({sec.LrentdatFiles.Count - show} more lrentdat files)");
            }
            else if (ext == ".lrentdat" || path.EndsWith(".lrentdat.json", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine("LRentdat detected. Parser API (LrentdatExtractor) is ported; dedicated index/preview wiring is next step.");
                sb.AppendLine($"Bytes: {data.Length}");
            }
            else
            {
                sb.AppendLine("Unsupported extension for quick preview. Use .node/.secdat/.lrentdat");
            }
            ShowTextWindow("World: " + Path.GetFileName(path), sb.ToString());
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.ToString(), "World open error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenMeshDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Genome mesh (*.xcmsh;*.xskn;*.xmsh)|*.xcmsh;*.xskn;*.xmsh|All files (*.*)|*.*",
            Title = "Open mesh"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            XmshData mesh = XmshParser.Parse(dlg.FileName);
            var sb = new StringBuilder();
            sb.AppendLine($"File: {dlg.FileName}");
            sb.AppendLine($"SubMeshes: {mesh.SubMeshes.Count}");
            int totalVerts = 0, totalIdx = 0;
            for (int i = 0; i < mesh.SubMeshes.Count; i++)
            {
                var sm = mesh.SubMeshes[i];
                int vc = sm.Positions.Count / 3;
                int ic = sm.Indices.Count;
                totalVerts += vc; totalIdx += ic;
                sb.AppendLine($"[{i}] mat={sm.MaterialName} verts={vc} uvs={sm.Uvws.Count / 3} indices={ic}");
            }
            sb.AppendLine($"Total: verts={totalVerts} indices={totalIdx}");
            var res = MessageBox.Show(this, sb.ToString() + Environment.NewLine + "Export OBJ?", "XMSH loaded", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (res == DialogResult.Yes)
            {
                using var sfd = new SaveFileDialog { Filter = "OBJ (*.obj)|*.obj", FileName = Path.GetFileNameWithoutExtension(dlg.FileName) + ".obj" };
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    XmshObjExporter.WriteObj(mesh, sfd.FileName);
                    MessageBox.Show(this, "Exported: " + sfd.FileName, "OBJ export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.ToString(), "Mesh open error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void ShowTextWindow(string title, string text)
    {
        var form = new Form
        {
            Text = title,
            Width = 1000,
            Height = 700,
            StartPosition = FormStartPosition.CenterParent
        };
        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericMonospace, 9f),
            Text = text,
            WordWrap = false
        };
        form.Controls.Add(box);
        form.Show();
    }
}
