using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.Rendering;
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
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(toolbar, 0, 0);
        content.Controls.Add(deviceInfo, 0, 1);
        content.Controls.Add(viewports, 0, 2);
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
}
