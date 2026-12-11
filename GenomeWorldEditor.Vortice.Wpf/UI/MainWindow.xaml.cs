using GenomeWorldEditor.Dx11.Formats.Mesh;
using GenomeWorldEditor.Dx11.Formats.World;
using GenomeWorldEditor.Dx11.Geometry;
using GenomeWorldEditor.Dx11.Interfaces;
using GenomeWorldEditor.Dx11.Rendering;
using Microsoft.Win32;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

public partial class MainWindow : Window
{
    private readonly IDrawTarget drawTarget;
    private readonly IRenderer renderer;
    private readonly CameraSettings _camera;
    private readonly DispatcherTimer frameTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private bool initialized;
    private readonly PakStore _paks = new();
    private readonly WpfResourceResolver _resolver = new();
    private readonly string _logFile = ResolveLogFilePath();
    private string? _dataCurrentDir;
    private string SettingsFilePath => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_logFile) ?? AppDomain.CurrentDomain.BaseDirectory, "gwe_settings.txt");

    private void LoadSettings()
    {
        try
        {
            if (!System.IO.File.Exists(SettingsFilePath)) return;
            foreach (var line in System.IO.File.ReadAllLines(SettingsFilePath))
            {
                if (line.StartsWith("root=", StringComparison.OrdinalIgnoreCase))
                {
                    var p = line.Substring(5).Trim();
                    if (Directory.Exists(p)) _resolver.AddRoot(p);
                }
            }
        }
        catch { }
    }

    private void SaveSettings()
    {
        try
        {
            var lines = new System.Collections.Generic.List<string>();
            foreach (var r in _resolver.Roots.Distinct(StringComparer.OrdinalIgnoreCase))
                lines.Add("root=" + r);
            System.IO.File.WriteAllLines(SettingsFilePath, lines);
        }
        catch { }
    }

    private static string ResolveLogFilePath()
    {
        // prefer repo root (so user can push log to git), fallback to exe dir
        try
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(System.IO.Path.Combine(dir, "GenomeWorldEditor.Vortice.sln")) ||
                    Directory.Exists(System.IO.Path.Combine(dir, ".git")))
                    return System.IO.Path.Combine(dir, "gwe_runtime.log");
                var parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
        }
        catch { }
        return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gwe_runtime.log");
    }

    private bool IsOverViewport(System.Windows.Input.MouseEventArgs e)
    {
        try
        {
            var pos = e.GetPosition(ViewportHost);
            return pos.X >= 0 && pos.Y >= 0 && pos.X <= ViewportHost.ActualWidth && pos.Y <= ViewportHost.ActualHeight;
        }
        catch { return false; }
    }

    private static bool IsMenuSource(System.Windows.RoutedEventArgs e)
    {
        DependencyObject? obj = e.OriginalSource as DependencyObject;
        while (obj != null)
        {
            if (obj is System.Windows.Controls.Primitives.MenuBase || obj is System.Windows.Controls.MenuItem) return true;
            obj = System.Windows.Media.VisualTreeHelper.GetParent(obj);
        }
        return false;
    }

    private void Log(string msg)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        try
        {
            LogList.Items.Insert(0, line);
            while (LogList.Items.Count > 500) LogList.Items.RemoveAt(LogList.Items.Count - 1);
        }
        catch { }
        try { System.IO.File.AppendAllText(_logFile, line + Environment.NewLine); } catch { }
    }
    private System.Windows.Point _lastMouse;
    private bool _mouseDown;
    private System.Windows.Point _mouseDownPos;
    private bool _lmbDown;
    private bool _dragged;
    private int _dragAxis = -1;

    public MainWindow()
    {
        InitializeComponent();
        try { System.IO.File.WriteAllText(_logFile, ""); } catch { }
        Log($"GWE started. Log file: {_logFile}");
        LoadSettings();
        try { BtnGizmoMove.Content = new System.Windows.Controls.Image { Source = MakeAxisIcon(MeshViewport.GizmoModeKind.Move), Width=22, Height=22 }; } catch { }
        try { BtnGizmoRot.Content  = new System.Windows.Controls.Image { Source = MakeAxisIcon(MeshViewport.GizmoModeKind.Rotate), Width=22, Height=22 }; } catch { }
        try { BtnGizmoScale.Content= new System.Windows.Controls.Image { Source = MakeAxisIcon(MeshViewport.GizmoModeKind.Scale), Width=22, Height=22 }; } catch { }
        try { if (_resolver.Roots.Count > 0) DataBrowserRefresh_Click(this, new RoutedEventArgs()); } catch { }
        var scene = new DemoScene();
        _camera = scene.Camera;
        drawTarget = scene.DrawTarget;
        renderer = scene.CreateRenderer(waitForVBlank: false);
        frameTimer.Tick += RenderFrame;
        this.KeyDown += (_, e) => {
            if (e.Key == System.Windows.Input.Key.F) MeshViewport.FocusSelected(_camera);
            float step = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0 ? 10f : 1f;
            if (e.Key == System.Windows.Input.Key.Left) MeshViewport.MoveSelected(new System.Numerics.Vector3(-step,0,0));
            if (e.Key == System.Windows.Input.Key.Right) MeshViewport.MoveSelected(new System.Numerics.Vector3(step,0,0));
            if (e.Key == System.Windows.Input.Key.Up) MeshViewport.MoveSelected(new System.Numerics.Vector3(0,0,-step));
            if (e.Key == System.Windows.Input.Key.Down) MeshViewport.MoveSelected(new System.Numerics.Vector3(0,0,step));
            if (e.Key == System.Windows.Input.Key.PageUp) MeshViewport.MoveSelected(new System.Numerics.Vector3(0,step,0));
            if (e.Key == System.Windows.Input.Key.PageDown) MeshViewport.MoveSelected(new System.Numerics.Vector3(0,-step,0));
        };

        ViewportHost.MouseWheel += Viewport_MouseWheel;
        ViewportHost.MouseDown += Viewport_MouseDown;
        ViewportHost.MouseUp += Viewport_MouseUp;
        ViewportHost.MouseMove += Viewport_MouseMove;
        // also window-level previews (HwndHost can swallow events)
        this.PreviewMouseWheel += (s, e) => { if (IsOverViewport(e) && !IsMenuSource(e)) { Viewport_MouseWheel(ViewportHost, e); } };
        this.PreviewMouseDown += (s, e) => { if (IsOverViewport(e) && !IsMenuSource(e)) { Viewport_MouseDown(ViewportHost, e); } };
        this.PreviewMouseUp += (s, e) => { if (IsOverViewport(e) && !IsMenuSource(e)) { Viewport_MouseUp(ViewportHost, e); } };
        this.PreviewMouseMove += (s, e) => { if (IsOverViewport(e) && !IsMenuSource(e)) { Viewport_MouseMove(ViewportHost, e); } };

        var cm = new ContextMenu();
        var focusSel = new MenuItem { Header = "Focus Selected" };
        focusSel.Click += (_, _) => MeshViewport.FocusSelected(_camera);
        var focus = new MenuItem { Header = "Focus / Reset Camera" };
        focus.Click += (_, _) => { _camera.Target = System.Numerics.Vector3.Zero; _camera.Distance = 25f; _camera.Yaw = 0.6f; _camera.Pitch = 0.4f; };
        var reset = new MenuItem { Header = "Reset Camera Distance" };
        reset.Click += (_, _) => { _camera.Distance = 25f; };
        var status = new MenuItem { Header = "Viewport Status" };
        status.Click += (_, _) => MessageBox.Show(this, $"Target={_camera.Target}\nDistance={_camera.Distance}\nYaw={_camera.Yaw}\nPitch={_camera.Pitch}", "Viewport");
        var gm = new MenuItem { Header = "Gizmo: Move" }; gm.Click += (_,_) => { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Move; Log("Gizmo mode: Move"); };
        var gr = new MenuItem { Header = "Gizmo: Rotate" }; gr.Click += (_,_) => { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Rotate; Log("Gizmo mode: Rotate"); };
        var gs = new MenuItem { Header = "Gizmo: Scale" }; gs.Click += (_,_) => { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Scale; Log("Gizmo mode: Scale"); };
        cm.Items.Add(focusSel); cm.Items.Add(focus); cm.Items.Add(reset); cm.Items.Add(status);
        cm.Items.Add(new Separator()); cm.Items.Add(gm); cm.Items.Add(gr); cm.Items.Add(gs);
        ViewportHost.ContextMenu = cm;
        ViewportHost.SizeChanged += (_, _) => PositionOverlay();
        this.LocationChanged += (_, _) => PositionOverlay();
        this.SizeChanged += (_, _) => PositionOverlay();
        this.StateChanged += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(PositionOverlay));
        ViewportHost.LayoutUpdated += (_, _) => PositionOverlay();
    }

    private void PositionOverlay()
    {
        try
        {
            if (ViewportHost == null) return;
            double w = ViewportHost.ActualWidth;
            if (w <= 0) return;
            if (ViewportOverlay != null)
            {
                ViewportOverlay.PlacementTarget = ViewportHost;
                ViewportOverlay.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
                ViewportOverlay.HorizontalOffset = Math.Max(0, w - 160);
                ViewportOverlay.VerticalOffset = 8;
                if (ViewportOverlay.IsOpen)
                {
                    var ho = ViewportOverlay.HorizontalOffset;
                    ViewportOverlay.HorizontalOffset = ho + 0.1;
                    ViewportOverlay.HorizontalOffset = ho;
                }
            }
            if (ViewportOverlayLeft != null)
            {
                ViewportOverlayLeft.PlacementTarget = ViewportHost;
                ViewportOverlayLeft.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
                ViewportOverlayLeft.HorizontalOffset = 8;
                ViewportOverlayLeft.VerticalOffset = 8;
                if (ViewportOverlayLeft.IsOpen)
                {
                    var ho = ViewportOverlayLeft.HorizontalOffset;
                    ViewportOverlayLeft.HorizontalOffset = ho + 0.1;
                    ViewportOverlayLeft.HorizontalOffset = ho;
                }
            }
            if (ViewportOverlayBottomLeft != null)
            {
                ViewportOverlayBottomLeft.PlacementTarget = ViewportHost;
                ViewportOverlayBottomLeft.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
                ViewportOverlayBottomLeft.HorizontalOffset = 8;
                ViewportOverlayBottomLeft.VerticalOffset = Math.Max(0, ViewportHost.ActualHeight - 28);
                if (ViewportOverlayBottomLeft.IsOpen)
                {
                    var ho = ViewportOverlayBottomLeft.HorizontalOffset;
                    ViewportOverlayBottomLeft.HorizontalOffset = ho + 0.1;
                    ViewportOverlayBottomLeft.HorizontalOffset = ho;
                }
            }
        }
        catch { }
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (initialized) return;
        try
        {
            var info = renderer.OnInit(ViewportHost, ViewportHost);
            DeviceInfo.Text = $"Device: {info.AdapterName}  |  Feature level: {info.FeatureLevel}  |  Resolution: {info.Resolution}";
            initialized = true;
            frameTimer.Start();
        }
        catch
        {
            renderer.Dispose();
            throw;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        frameTimer.Stop();
        frameTimer.Tick -= RenderFrame;
        renderer.Dispose();
        ViewportHost.Dispose();
        base.OnClosed(e);
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) renderer.OnRender();
        try { SceneStatsText.Text = $"V: {MeshViewport.SceneVertexCount:N0}  T: {MeshViewport.SceneTriangleCount:N0}"; } catch { }
    }

    private void DrawCommand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string command }) drawTarget.SetDrawObject(command);
    }

    private void Viewport_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try { ViewportHost.Focus(); } catch { }
        if (e.ChangedButton == System.Windows.Input.MouseButton.Middle)
        {
            _mouseDown = true;
            _lastMouse = e.GetPosition(this);
            ((System.Windows.UIElement)sender).CaptureMouse();
            e.Handled = true;
        }
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left)
        {
            _lmbDown = true;
            _dragged = false;
            _dragAxis = -1;
            _mouseDownPos = e.GetPosition((IInputElement)sender);
            if (sender is FrameworkElement vp)
            {
                var p = e.GetPosition(vp);
                _dragAxis = MeshViewport.PickGizmoAxis((float)p.X, (float)p.Y, (float)vp.ActualWidth, (float)vp.ActualHeight, _camera);
            }
        }
        // RMB reserved for context menu in future
    }
    private void Viewport_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Middle)
        {
            _mouseDown = false;
            ((System.Windows.UIElement)sender).ReleaseMouseCapture();
            e.Handled = true;
        }
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left && _lmbDown)
        {
            _lmbDown = false;
            var p = e.GetPosition((IInputElement)sender);
            if (!_dragged && Math.Abs(p.X - _mouseDownPos.X) < 3 && Math.Abs(p.Y - _mouseDownPos.Y) < 3)
                TryPick(sender as FrameworkElement, p);
        }
    }
    private void Viewport_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_mouseDown && e.MiddleButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            var p = e.GetPosition(this);
            var dx = (float)(p.X - _lastMouse.X);
            var dy = (float)(p.Y - _lastMouse.Y);
            _lastMouse = p;
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0)
                _camera.Pan(dx, dy);
            else
                _camera.Orbit(-dx * 0.01f, dy * 0.01f);
            return;
        }
        // LMB drag: gizmo axis drag or XZ move
        if (_lmbDown && e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            var scene = MeshViewport.CurrentScene;
            if (scene != null && scene.SelectedIndex >= 0)
            {
                var p = e.GetPosition(this);
                var dx = (float)(p.X - _mouseDownPos.X);
                var dy = (float)(p.Y - _mouseDownPos.Y);
                if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2)
                {
                    _dragged = true;
                    _mouseDownPos = p;
                    float s = _camera.Distance * 0.002f;
                    if (_dragAxis >= 0)
                    {
                        var axis = MeshViewport.AxisVector(_dragAxis);
                        var scene2 = MeshViewport.CurrentScene;
                        if (scene2 != null && scene2.SelectedIndex >= 0 && sender is FrameworkElement vp2)
                        {
                            var it = scene2.Items[scene2.SelectedIndex];
                            var p0 = MeshViewport.ProjectWorld(it.WorldCenter, (float)vp2.ActualWidth, (float)vp2.ActualHeight, _camera);
                            var p1 = MeshViewport.ProjectWorld(it.WorldCenter + axis, (float)vp2.ActualWidth, (float)vp2.ActualHeight, _camera);
                            if (p0 != null && p1 != null)
                            {
                                var scr = p1.Value - p0.Value;
                                if (scr.LengthSquared() > 0.0001f)
                                {
                                    scr = System.Numerics.Vector2.Normalize(scr);
                                    float amount = (dx * scr.X + dy * scr.Y) * s;
                                    float screenAmount = dx * scr.X + dy * scr.Y;
                                    switch (MeshViewport.GizmoMode)
                                    {
                                        case MeshViewport.GizmoModeKind.Move:
                                            MeshViewport.MoveSelected(axis * amount);
                                            break;
                                        case MeshViewport.GizmoModeKind.Rotate:
                                            MeshViewport.RotateSelected(_dragAxis, screenAmount * 0.01f);
                                            break;
                                        case MeshViewport.GizmoModeKind.Scale:
                                            {
                                                float factor = 1.0f + screenAmount * 0.01f;
                                                if (factor < 0.1f) factor = 0.1f;
                                                if (factor > 10f) factor = 10f;
                                                MeshViewport.ScaleSelected(_dragAxis, factor);
                                            }
                                            break;
                                    }
                                }
                            }
                        }
                    }
                    // no free-move on LMB (only gizmo axis)
                }
            }
        }
    }
    private void Viewport_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        _camera.Zoom(e.Delta);
    }

    private void TryPick(FrameworkElement? viewport, System.Windows.Point p)
    {
        if (viewport == null) return;
        int idx = MeshViewport.Pick((float)p.X, (float)p.Y, (float)viewport.ActualWidth, (float)viewport.ActualHeight, _camera);
        MeshViewport.Select(idx);
        var scene = MeshViewport.CurrentScene;
        if (scene != null && idx >= 0 && idx < scene.Items.Count)
        {
            var it = scene.Items[idx];
            DeviceInfo.Text = $"Selected [{idx}] {it.Name} center={it.WorldCenter} r={it.WorldRadius:0.##}";
        }
        else if (idx >= 0)
        {
            DeviceInfo.Text = "Mesh picked";
            Log("Pick: mesh hit");
        }
        else
        {
            Log("Pick: no selection");
        }
    }

    private void OpenPak_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "G3 PAK (*.pak;*.p00;*.p01;*.p02;*.p03;*.mod)|*.pak;*.p00;*.p01;*.p02;*.p03;*.mod|All files (*.*)|*.*", Title = "Open G3V0 PAK" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _paks.Add(dlg.FileName);
            var pak = _paks.Paks[_paks.Paks.Count - 1].Archive;
            var sb = new StringBuilder();
            sb.AppendLine($"File: {dlg.FileName}");
            sb.AppendLine($"Entries: {pak.Entries.Count}");
            int show = Math.Min(pak.Entries.Count, 200);
            for (int i = 0; i < show; i++) { var en = pak.Entries[i]; sb.AppendLine($"{en.Name}  size={en.Size}  packed={en.PackedSize}  comp={en.Compression}"); }
            if (pak.Entries.Count > show) sb.AppendLine($"... ({pak.Entries.Count - show} more)");
            ShowTextWindow("PAK: " + Path.GetFileName(dlg.FileName) ?? string.Empty, sb.ToString());
        }
        catch (Exception ex) { Log("PAK open error: " + ex); MessageBox.Show(this, ex.ToString(), "PAK open error"); }
    }

    private void OpenWorld_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "World files (*.node;*.secdat;*.lrentdat)|*.node;*.secdat;*.lrentdat|All files (*.*)|*.*", Title = "Open world file" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            string path = dlg.FileName;
            Log($"Open world: {path}");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            byte[] data = File.ReadAllBytes(path);
            _resolver.Paks = _paks;
            _resolver.IndexRoots();

            // build index and load into viewport
            var index = new GenomeWorldEditor.Dx11.Formats.World.WorldIndex();
            int added = LoadWorldIndexFromBytes(index, path, data);
            // if secdat, resolve siblings on disk too
            if (ext == ".secdat" || ext == ".sec")
            {
                var sec = GenomeWorldEditor.Dx11.Formats.World.SecDat.Read(data);
                string dir = Path.GetDirectoryName(path) ?? "";
                foreach (var nf in sec.NodeFiles) { string p2 = Path.Combine(dir, Path.GetFileName(nf) ?? nf); if (File.Exists(p2)) { added += LoadWorldIndexFromBytes(index, p2, File.ReadAllBytes(p2)); Log($"  loaded sibling: {p2}"); } }
                foreach (var lf in sec.LrentdatFiles) { string p2 = Path.Combine(dir, Path.GetFileName(lf) ?? lf); if (File.Exists(p2)) { added += LoadWorldIndexFromBytes(index, p2, File.ReadAllBytes(p2)); Log($"  loaded sibling: {p2}"); } }
            }

            Log($"World parsed: {Path.GetFileName(path) ?? path} instances={index.Instances.Count} (+{added})");
            if (index.Instances.Count > 0)
            {
                var scene = BuildSceneFromIndex(index);
                MeshViewport.SetScene(scene);
                _camera.Target = scene.Center;
                _camera.Distance = Math.Max(2f, scene.Radius * 2.2f);
                Log($"World scene built: items={scene.Items.Count} center={scene.Center} radius={scene.Radius:0.##}");
            }
            else
            {
                // show summary for debugging
                var sb = new StringBuilder();
                sb.AppendLine($"File: {path}");
                if (ext == ".node")
                {
                    NodeFile node = NodeFile.Read(data);
                    sb.AppendLine($"MeshRefs: {node.MeshRefs.Count}");
                    sb.AppendLine($"SptRefs: {node.SptRefs.Count}");
                }
                else if (ext == ".secdat")
                {
                    SecDat sec = SecDat.Read(data);
                    sb.AppendLine($"NodeFiles: {sec.NodeFiles.Count}");
                    sb.AppendLine($"LrentdatFiles: {sec.LrentdatFiles.Count}");
                }
                Log("World has no renderable instances. " + sb.ToString().Replace("\n", " "));
                ShowTextWindow("World: " + (Path.GetFileName(path) ?? string.Empty), sb.ToString());
            }
        }
        catch (Exception ex) { Log("World open error: " + ex); MessageBox.Show(this, ex.ToString(), "World open error"); }
    }

    private void ImportMesh_Click(object sender, RoutedEventArgs e)
    {
        Log("Import Mesh: open dialog");
        var dlg = new OpenFileDialog { Filter = "Mesh (*.xcmsh;*.xmsh;*.xnvmsh)|*.xcmsh;*.xmsh;*.xnvmsh|All files (*.*)|*.*", Title = "Import Mesh" };
        if (dlg.ShowDialog(this) != true) { Log("Import Mesh: canceled"); return; }
        LoadMeshFile(dlg.FileName);
    }

    private void ImportActor_Click(object sender, RoutedEventArgs e)
    {
        Log("Import Actor: open dialog");
        var dlg = new OpenFileDialog { Filter = "Actor (*.xact;*.xmac;*._xmac)|*.xact;*.xmac;*._xmac|All files (*.*)|*.*", Title = "Import Actor" };
        if (dlg.ShowDialog(this) != true) { Log("Import Actor: canceled"); return; }
        LoadMeshFile(dlg.FileName);
    }

    private void ImportAni_Click(object sender, RoutedEventArgs e)
    {
        Log("Import ANI: open dialog");
        var dlg = new OpenFileDialog { Filter = "Animation (*.xmot;*._xmot)|*.xmot;*._xmot|All files (*.*)|*.*", Title = "Import ANI" };
        if (dlg.ShowDialog(this) != true) { Log("Import ANI: canceled"); return; }
        try
        {
            Log($"Import ANI: {dlg.FileName}");
            var mot = XmotParser.Parse(dlg.FileName);
            Log($"ANI loaded: {Path.GetFileName(dlg.FileName) ?? dlg.FileName} class={mot.MotionClass} joints={mot.Joints.Count}");
            var sb = new StringBuilder();
            sb.AppendLine($"File: {dlg.FileName}");
            sb.AppendLine($"MotionClass: {mot.MotionClass}");
            sb.AppendLine($"Joints: {mot.Joints.Count}");
            foreach (var j in mot.Joints.Take(60)) sb.AppendLine($"  {j.Name} p={j.ParentKeys.Count} c={j.ChildKeys.Count}");
            ShowTextWindow("ANI: " + (Path.GetFileName(dlg.FileName) ?? string.Empty), sb.ToString());
        }
        catch (Exception ex) { Log("ANI import error: " + ex); MessageBox.Show(this, ex.ToString(), "ANI import error"); }
    }

    private void LoadMeshFile(string path)
    {
        try
        {
            Log($"Import mesh: {path}");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            byte[] raw = File.ReadAllBytes(path);
            Log($"  size={raw.Length} header={BitConverter.ToString(raw.Take(Math.Min(16, raw.Length)).ToArray())}");

            XmshData mesh = new XmshData();
            if (ext == ".xact" || ext == "._xmac" || ext == ".xmac")
            {
                try { mesh = XactParser.Parse(path); Log($"  XactParser(FXA): subs={mesh.SubMeshes.Count}"); }
                catch (Exception ex0) { Log("  XactParser(FXA): " + ex0.Message); mesh = new XmshData(); }
                if (mesh.SubMeshes.Count == 0)
                {
                    try { mesh = XmshParser.Parse(path); Log($"  XmshParser: subs={mesh.SubMeshes.Count}"); }
                    catch (Exception ex1) { Log("  XmshParser(xact): " + ex1.Message); mesh = new XmshData(); }
                }
                if (mesh.SubMeshes.Count == 0)
                {
                    Log("  trying XactGeometryParser...");
                    try { mesh = ToXmshData(XactGeometryParser.Parse(path)); Log($"  XactGeometryParser: subs={mesh.SubMeshes.Count}"); }
                    catch (Exception ex2) { Log("  XactGeometryParser failed: " + ex2.Message); mesh = new XmshData(); }
                }
            }
            else
            {
                try { mesh = XmshParser.Parse(path); }
                catch (Exception ex1)
                {
                    Log("  XmshParser failed: " + ex1.Message);
                    mesh = new XmshData();
                }
                if (mesh.SubMeshes.Count == 0)
                {
                    Log("  XmshParser returned 0 submeshes, trying XactGeometryParser fallback...");
                    try
                    {
                        var act = XactGeometryParser.Parse(path);
                        var m2 = ToXmshData(act);
                        if (m2.SubMeshes.Count > 0) { mesh = m2; Log($"  fallback XactGeometryParser: subs={mesh.SubMeshes.Count}"); }
                    }
                    catch (Exception ex2) { Log("  fallback failed: " + ex2.Message); }
                }
            }
            Log($"  parsed: subs={mesh.SubMeshes.Count}");
            if (mesh.SubMeshes.Count == 0)
            {
                Log("  WARNING: no submeshes parsed. File format may not be supported by current parser.");
                MessageBox.Show(this, $"Mesh parsed but no submeshes found.\nFile: {path}\nSize: {raw.Length}\nHeader: {BitConverter.ToString(raw.Take(Math.Min(16, raw.Length)).ToArray())}", "Mesh import");
                return;
            }
            var loaded = BuildLoadedMesh(mesh);
            BindTextures(path, loaded);
            var scene = new LoadedScene();
            scene.Items.Add(new LoadedScene.Item { Mesh = loaded, Transform = System.Numerics.Matrix4x4.Identity, WorldCenter = loaded.Center, WorldRadius = loaded.Radius, Name = Path.GetFileName(path) ?? path });
            scene.Center = loaded.Center;
            scene.Radius = loaded.Radius;
            MeshViewport.SetScene(scene);
            MeshViewport.Select(0);
            _camera.Target = loaded.Center;
            _camera.Distance = Math.Max(2f, loaded.Radius * 2.5f);
            if (ext == ".xact" || ext == ".xmac" || ext == "._xmac")
            {
                try { MenuImportAni.IsEnabled = true; } catch { }
                Log("Actor loaded - Import ANI enabled.");
            }
            Log($"Mesh loaded: {Path.GetFileName(path) ?? path} subs={mesh.SubMeshes.Count} center={loaded.Center} radius={loaded.Radius:0.##}");
        }
        catch (Exception ex) { Log("Mesh import error: " + ex); MessageBox.Show(this, ex.ToString(), "Mesh import error"); }
    }

    private void PakBrowser_Click(object sender, RoutedEventArgs e)
    {
        var w = new PakBrowserWindow(_paks) { Owner = this };
        w.BuildWorldAction = (name, data) =>
        {
            try
            {
                _resolver.Paks = _paks;
                _resolver.IndexRoots();
                var index = new GenomeWorldEditor.Dx11.Formats.World.WorldIndex();
                int added = LoadWorldIndexFromBytes(index, name, data);
                Log($"World indexed (PAK): {name} instances={index.Instances.Count} (+{added})");
                var scene = BuildSceneFromIndex(index);
                MeshViewport.SetScene(scene);
                _camera.Target = scene.Center;
                _camera.Distance = Math.Max(2f, scene.Radius * 2.2f);
                Log($"Scene built: items={scene.Items.Count} center={scene.Center} radius={scene.Radius:0.##}");
            }
            catch (Exception ex) { Log("Build world from PAK error: " + ex.Message); MessageBox.Show(this, ex.ToString(), "Build World error"); }
        };
        w.Show();
    }

    private void AddDataFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select data folder (loose files)" };
        if (dlg.ShowDialog(this) != true) return;
        Log($"Indexing data folder: {dlg.FolderName}");
        _resolver.Paks = _paks;
        _resolver.AddRoot(dlg.FolderName);
        _resolver.IndexRoots();
        SaveSettings();
        Log($"Data folder indexed: {dlg.FolderName} (disk={_resolver.IndexedDiskFiles}, pak={_resolver.IndexedPakEntries})");
        try { DataBrowserRefresh_Click(sender, e); } catch { }
        MessageBox.Show(this, "Data folder indexed: " + dlg.FolderName, "Data folder");
    }

    private void Vfs_Click(object sender, RoutedEventArgs e)
    {
        _resolver.Paks = _paks;
        _resolver.IndexRoots();
        Log($"VFS open (disk={_resolver.IndexedDiskFiles}, pak={_resolver.IndexedPakEntries})");
        var w = new VfsWindow(_resolver, _paks) { Owner = this };
        w.Show();
    }

    private void BuildWorld_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Log("Build World: start");
            _resolver.Paks = _paks;
            _resolver.IndexRoots();
            var index = new GenomeWorldEditor.Dx11.Formats.World.WorldIndex();
            int added = 0;
            int files = 0;
            var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Android-like: index world from loaded PAKs
            if (_paks.Paks.Count > 0)
            {
                var entries = new List<(PakStore.PakItem pak, GenomeWorldEditor.Dx11.Formats.Pak.G3PakArchive.Entry entry, string name, string ext)>();
                foreach (var pak in _paks.Paks)
                    foreach (var entry in pak.Archive.Entries)
                    {
                        string name = (entry.Name ?? "").Replace('\\','/');
                        string ext = Path.GetExtension(name).ToLowerInvariant();
                        if (ext == ".secdat" || ext == ".sec" || ext == ".node" || ext == ".lrentdat")
                            entries.Add((pak, entry, name, ext));
                    }
                foreach (var it in entries.Where(x => x.ext == ".secdat" || x.ext == ".sec"))
                {
                    string key = Path.GetFileName(it.name) ?? it.name;
                    if (!loaded.Add(key)) continue;
                    try { byte[] data = it.pak.VolumePaths.Length > 1 ? it.pak.Archive.ReadEntry(it.entry, it.pak.VolumePaths) : it.pak.Archive.ReadEntry(it.entry, it.pak.PakPath); added += LoadWorldIndexFromBytes(index, it.name, data); files++; Log($"  indexed {it.name}"); }
                    catch (Exception ex) { Log($"World index skip {it.name}: {ex.Message}"); }
                }
                foreach (var it in entries.Where(x => x.ext == ".node" || x.ext == ".lrentdat"))
                {
                    string key = Path.GetFileName(it.name) ?? it.name;
                    if (!loaded.Add(key)) continue;
                    try { byte[] data = it.pak.VolumePaths.Length > 1 ? it.pak.Archive.ReadEntry(it.entry, it.pak.VolumePaths) : it.pak.Archive.ReadEntry(it.entry, it.pak.PakPath); added += LoadWorldIndexFromBytes(index, it.name, data); files++; Log($"  indexed {it.name}"); }
                    catch (Exception ex) { Log($"World index skip {it.name}: {ex.Message}"); }
                }
                Log($"World indexed from PAKs: files={files} instances={index.Instances.Count} (+{added})");
            }

            // also scan data roots for world files
            foreach (var root in _resolver.Roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (var path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext != ".secdat" && ext != ".sec" && ext != ".node" && ext != ".lrentdat") continue;
                    string key = Path.GetFileName(path) ?? path;
                    if (!loaded.Add(key)) continue;
                    try { byte[] data = File.ReadAllBytes(path); added += LoadWorldIndexFromBytes(index, path, data); files++; Log($"  indexed {path}"); }
                    catch (Exception ex) { Log($"World index skip {path}: {ex.Message}"); }
                }
            }

            if (index.Instances.Count == 0)
            {
                Log("Build World: no world instances found. Load PAK or add data folder first.");
                MessageBox.Show(this, "No world instances found. Load PAK or add data folder first.", "Build World");
                return;
            }

            Log($"Build World: building scene from {index.Instances.Count} instances...");
            var scene = BuildSceneFromIndex(index);
            MeshViewport.SetScene(scene);
            _camera.Target = scene.Center;
            _camera.Distance = Math.Max(2f, scene.Radius * 2.2f);
            Log($"Scene built: items={scene.Items.Count} center={scene.Center} radius={scene.Radius:0.##}");
        }
        catch (Exception ex) { Log("BuildWorld error: " + ex); MessageBox.Show(this, ex.ToString(), "Build World error"); }
    }

    private int LoadWorldIndexFromBytes(GenomeWorldEditor.Dx11.Formats.World.WorldIndex index, string name, byte[] data)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        int before = index.Instances.Count;
        if (ext == ".node")
        {
            var nf = GenomeWorldEditor.Dx11.Formats.World.NodeFile.Read(data);
            foreach (var m in nf.MeshRefs) index.Add(new GenomeWorldEditor.Dx11.Formats.World.WorldIndex.Inst(name, m.MeshFileName, m.WorldMatrix, false, m.EntityName, Path.GetFileName(name) ?? ""));
            foreach (var s in nf.SptRefs) index.Add(new GenomeWorldEditor.Dx11.Formats.World.WorldIndex.Inst(name, s.SptFileName, s.WorldMatrix, false, true, s.EntityName, Path.GetFileName(name) ?? "", ""));
        }
        else if (ext == ".lrentdat")
        {
            var wf = GenomeWorldEditor.Dx11.Formats.World.WorldFile.Open(data, name);
            foreach (var ent in wf.Ents) { if (!string.IsNullOrEmpty(ent.Mesh)) index.Add(new GenomeWorldEditor.Dx11.Formats.World.WorldIndex.Inst(name, ent.Mesh, ent.World, false, ent.Name ?? "", Path.GetFileName(name) ?? "")); }
        }
        else if (ext == ".secdat" || ext == ".sec")
        {
            var sec = GenomeWorldEditor.Dx11.Formats.World.SecDat.Read(data);
            if (_paks != null)
            {
                foreach (string nf in sec.NodeFiles) { var b = _paks.ReadByName(nf); if (b != null) LoadWorldIndexFromBytes(index, nf, b); }
                foreach (string lf in sec.LrentdatFiles) { var b = _paks.ReadByName(lf); if (b != null) LoadWorldIndexFromBytes(index, lf, b); }
            }
        }
        return index.Instances.Count - before;
    }

    private LoadedScene BuildSceneFromIndex(GenomeWorldEditor.Dx11.Formats.World.WorldIndex index)
    {
        var scene = new LoadedScene();
        var meshCache = new Dictionary<string, LoadedMeshData?>(StringComparer.OrdinalIgnoreCase);
        var texCache = new Dictionary<string, WpfResourceResolver.MaterialTexInfo?>(StringComparer.OrdinalIgnoreCase);
        int max = Math.Min(index.Instances.Count, 5000);
        for (int i = 0; i < max; i++)
        {
            var inst = index.Instances[i];
            string key = inst.Ref ?? "";
            if (!meshCache.TryGetValue(key, out var mesh)) { try { mesh = _resolver.LoadMeshByName(inst.Ref); } catch { mesh = null; } meshCache[key] = mesh; }
            if (mesh == null) continue;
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
        }
        if (scene.Items.Count > 0)
        {
            var min = new System.Numerics.Vector3(float.MaxValue); var maxv = new System.Numerics.Vector3(float.MinValue);
            foreach (var it in scene.Items) { min = System.Numerics.Vector3.Min(min, it.WorldCenter - new System.Numerics.Vector3(it.WorldRadius)); maxv = System.Numerics.Vector3.Max(maxv, it.WorldCenter + new System.Numerics.Vector3(it.WorldRadius)); }
            scene.Center = (min + maxv) * 0.5f;
            scene.Radius = (maxv - min).Length() * 0.5f;
            if (scene.Radius < 1f) scene.Radius = 1f;
        }
        return scene;
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void ClearScene_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ClearScene();
        try { MenuImportAni.IsEnabled = false; } catch { }
        Log("Scene cleared.");
    }

    private void ClearWorld_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ClearScene();
        _camera.Target = System.Numerics.Vector3.Zero;
        _camera.Distance = 25f;
        _camera.Yaw = 0.6f;
        _camera.Pitch = 0.4f;
        try { MenuImportAni.IsEnabled = false; } catch { }
        Log("World cleared.");
    }

    private void GizmoMove_Click(object sender, RoutedEventArgs e) { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Move; Log("Gizmo mode: Move"); }
    private void GizmoRotate_Click(object sender, RoutedEventArgs e) { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Rotate; Log("Gizmo mode: Rotate"); }
    private void GizmoScale_Click(object sender, RoutedEventArgs e) { MeshViewport.GizmoMode = MeshViewport.GizmoModeKind.Scale; Log("Gizmo mode: Scale"); }

    private void ResetView_Click(object sender, RoutedEventArgs e)
    {
        Log("Reset view");
        var scene = MeshViewport.CurrentScene;
        if (scene != null)
        {
            _camera.Target = scene.Center;
            _camera.Distance = Math.Max(2f, scene.Radius * 2.2f);
        }
        else
        {
            _camera.Target = System.Numerics.Vector3.Zero;
            _camera.Distance = 25f;
        }
        _camera.Yaw = 0.6f;
        _camera.Pitch = 0.4f;
        Log($"  camera: target={_camera.Target} dist={_camera.Distance:0.##}");
    }

    private void ShowLog_Click(object sender, RoutedEventArgs e) { LogPanel.Visibility = Visibility.Visible; DataPanel.Visibility = Visibility.Collapsed; }
    private void ShowData_Click(object sender, RoutedEventArgs e) { LogPanel.Visibility = Visibility.Collapsed; DataPanel.Visibility = Visibility.Visible; if (DataList.Items.Count == 0) DataBrowserRefresh_Click(sender, e); }

    private string? DataRootBoundary => _resolver.Roots.FirstOrDefault();

    private bool IsAtOrAboveDataRoot(string? path)
    {
        var root = DataRootBoundary;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return true;
        string p = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        string r = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar);
        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase);
    }

    private void DataUp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(_dataCurrentDir)) return;
            if (IsAtOrAboveDataRoot(_dataCurrentDir)) return; // do not go above configured Data root
            var parent = System.IO.Directory.GetParent(_dataCurrentDir);
            if (parent == null) return;
            string parentPath = parent.FullName;
            var root = DataRootBoundary;
            if (!string.IsNullOrEmpty(root))
            {
                string p = System.IO.Path.GetFullPath(parentPath).TrimEnd(System.IO.Path.DirectorySeparatorChar);
                string r = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar);
                // block going above root
                if (!p.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return;
            }
            _dataCurrentDir = parentPath;
            DataBrowserRefresh_Click(sender, e);
        }
        catch (Exception ex) { Log("Data up error: " + ex.Message); }
    }

    private void DataBrowserRefresh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _resolver.Paks = _paks;
            _resolver.IndexRoots();
            string filter = (DataFilterBox.Text ?? "").Trim();
            DataList.Items.Clear();

            if (string.IsNullOrEmpty(_dataCurrentDir))
            {
                // start at configured data root(s)
                string? root = _resolver.Roots.FirstOrDefault();
                if (root != null && System.IO.Directory.Exists(root)) _dataCurrentDir = root;
            }

            if (string.IsNullOrEmpty(_dataCurrentDir) || !System.IO.Directory.Exists(_dataCurrentDir))
            {
                // fallback: show roots
                foreach (var r in _resolver.Roots)
                    DataList.Items.Add(new DataListItem { Name = System.IO.Path.GetFileName(r.TrimEnd(System.IO.Path.DirectorySeparatorChar)), Location = r, FullPath = r, IsFolder = true, Thumbnail = MakeTypeThumb("DIR") });
                DataPathText.Text = "(no data root)";
                Log("Data browser: no data root. Use Settings -> Add Data Folder...");
                return;
            }

            DataPathText.Text = _dataCurrentDir;
            int n = 0;
            // folders
            foreach (var dir in System.IO.Directory.EnumerateDirectories(_dataCurrentDir).OrderBy(x => System.IO.Path.GetFileName(x), StringComparer.OrdinalIgnoreCase))
            {
                string name = System.IO.Path.GetFileName(dir);
                if (filter.Length > 0 && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                DataList.Items.Add(new DataListItem { Name = name, Location = "DIR", FullPath = dir, IsFolder = true, Thumbnail = MakeTypeThumb("DIR") });
                n++; if (n > 2000) break;
            }
            // files
            foreach (var file in System.IO.Directory.EnumerateFiles(_dataCurrentDir).OrderBy(x => System.IO.Path.GetFileName(x), StringComparer.OrdinalIgnoreCase))
            {
                string name = System.IO.Path.GetFileName(file);
                if (filter.Length > 0 && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var item = new DataListItem { Name = name, Location = System.IO.Path.GetExtension(name), FullPath = file, IsFolder = false };
                item.Thumbnail = TryMakeThumbnail(name);
                DataList.Items.Add(item);
                n++; if (n > 2000) break;
            }
            Log($"Data browser: {n} items in {_dataCurrentDir} (filter='{filter}')");
        }
        catch (Exception ex) { Log("Data browser error: " + ex.Message); }
    }

    private void DataList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataList.SelectedItem is not DataListItem it) return;
        try
        {
            if (it.IsFolder && !string.IsNullOrEmpty(it.FullPath))
            {
                _dataCurrentDir = it.FullPath;
                DataBrowserRefresh_Click(sender, e);
                return;
            }
            string? path = it.FullPath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                path = _resolver.ResolveByName(it.Name);
            if (string.IsNullOrEmpty(path))
            {
                Log($"Data: cannot resolve path for {it.Name} ({it.Location})");
                return;
            }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            Log($"Data open: {path}");
            if (ext == ".xcmsh" || ext == ".xact" || ext == ".xmac" || ext == "._xmac" || ext == ".xnvmsh")
                LoadMeshFile(path);
            else if (ext == ".xmot" || ext == "._xmot")
                ImportAniPath(path);
            else
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { Log("Data open error: " + ex.Message); }
    }

    private void ImportAniPath(string path)
    {
        try
        {
            Log($"Import ANI: {path}");
            var mot = XmotParser.Parse(path);
            Log($"ANI loaded: {System.IO.Path.GetFileName(path) ?? path} class={mot.MotionClass} joints={mot.Joints.Count}");
            var sb = new StringBuilder();
            sb.AppendLine($"File: {path}");
            sb.AppendLine($"MotionClass: {mot.MotionClass}");
            sb.AppendLine($"Joints: {mot.Joints.Count}");
            foreach (var j in mot.Joints.Take(60)) sb.AppendLine($"  {j.Name} p={j.ParentKeys.Count} c={j.ChildKeys.Count}");
            ShowTextWindow("ANI: " + (System.IO.Path.GetFileName(path) ?? string.Empty), sb.ToString());
        }
        catch (Exception ex) { Log("ANI import error: " + ex); MessageBox.Show(this, ex.ToString(), "ANI import error"); }
    }

    private sealed class DataListItem
    {
        public string Name { get; set; } = "";
        public string Location { get; set; } = "";
        public string? FullPath { get; set; }
        public bool IsFolder { get; set; }
        public ImageSource? Thumbnail { get; set; }
        public override string ToString() => $"{Name}  [{Location}]";
    }

    private ImageSource? TryMakeThumbnail(string name)
    {
        try
        {
            string ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
            // texture/image preview (real)
            if (ext == ".ximg" || ext == "._ximg" || ext == ".dds")
            {
                byte[]? data = _resolver.ReadBytesByName(name);
                if (data == null) return MakeTypeThumb("IMG");
                byte[] dds = (ext == ".dds") ? data : XimgParser.Parse(data).Payload;
                return TryDecodeDdsThumb(dds) ?? MakeTypeThumb("IMG");
            }
            if (ext == ".tga" || ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
            {
                byte[]? data = _resolver.ReadBytesByName(name);
                if (data == null) return MakeTypeThumb("IMG");
                using var ms = new System.IO.MemoryStream(data);
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.DecodePixelWidth = 96; bmp.EndInit(); bmp.Freeze();
                return bmp;
            }
            // materials - try to show diffuse texture thumbnail
            if (ext == ".xshmat" || ext == "._xmat" || ext == ".xmat")
            {
                var mat = _resolver.TryLoadMaterialTextures(name);
                if (mat?.DiffuseDds != null) return TryDecodeDdsThumb(mat.DiffuseDds) ?? MakeTypeThumb("MAT");
                return MakeTypeThumb("MAT");
            }
            if (ext == ".xcmsh" || ext == ".xnvmsh") return TryMakeMeshThumb(name) ?? MakeTypeThumb("MSH");
            if (ext == ".xact" || ext == ".xmac" || ext == "._xmac") return TryMakeMeshThumb(name) ?? MakeTypeThumb("ACT");
            if (ext == ".xmot" || ext == "._xmot") return MakeTypeThumb("ANI");
            if (ext == ".pak") return MakeTypeThumb("PAK");
            return null;
        }
        catch { return MakeTypeThumb(extLabel(name)); }
    }

    private static string extLabel(string name)
    {
        var e = System.IO.Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
        return e.Length == 0 ? "?" : (e.Length > 3 ? e.Substring(0,3) : e);
    }

    private ImageSource? TryMakeMeshThumb(string name)
    {
        try
        {
            byte[]? bytes = _resolver.ReadBytesByName(name);
            if (bytes == null) return null;
            string ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
            XmshData? mesh = null;
            if (ext == ".xact" || ext == ".xmac" || ext == "._xmac")
            {
                try { mesh = XactParser.Parse(bytes, name); } catch { }
            }
            if (mesh == null || mesh.SubMeshes.Count == 0)
            {
                try { mesh = XmshParser.Parse(bytes); } catch { }
            }
            if ((mesh == null || mesh.SubMeshes.Count == 0) && (ext == ".xact" || ext == ".xmac" || ext == "._xmac"))
            {
                try { mesh = ToXmshData(XactGeometryParser.Parse(bytes, name)); } catch { }
            }
            if (mesh == null || mesh.SubMeshes.Count == 0) return null;

            var verts = new System.Collections.Generic.List<System.Numerics.Vector3>(4096);
            var tris = new System.Collections.Generic.List<int>(8192);
            foreach (var sm in mesh.SubMeshes)
            {
                int baseV = verts.Count;
                for (int i=0; i+2 < sm.Positions.Count; i+=3)
                    verts.Add(new System.Numerics.Vector3(sm.Positions[i], sm.Positions[i+1], sm.Positions[i+2]));
                for (int i=0; i+2 < sm.Indices.Count; i+=3)
                {
                    int a=(int)sm.Indices[i]+baseV, b=(int)sm.Indices[i+1]+baseV, c=(int)sm.Indices[i+2]+baseV;
                    if (a>=0&&b>=0&&c>=0&&a<verts.Count&&b<verts.Count&&c<verts.Count) { tris.Add(a); tris.Add(b); tris.Add(c); }
                }
                if (tris.Count > 60000) break;
            }
            if (verts.Count == 0 || tris.Count == 0) return null;

            // bounds
            var min = new System.Numerics.Vector3(float.MaxValue); var max = new System.Numerics.Vector3(float.MinValue);
            foreach (var v in verts) { min = System.Numerics.Vector3.Min(min, v); max = System.Numerics.Vector3.Max(max, v); }
            var center = (min+max)*0.5f; float radius = Math.Max(0.001f, (max-min).Length()*0.5f);

            // camera: same as initial viewport (Z-up, yaw=0.6 pitch=0.4)
            float yaw = 0.6f, pitch = 0.4f, dist = radius * 2.5f;
            float cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
            float cy = (float)Math.Cos(yaw), sy = (float)Math.Sin(yaw);
            var eye = center + new System.Numerics.Vector3(cp*cy, cp*sy, sp) * dist;
            var forward = System.Numerics.Vector3.Normalize(center - eye);
            var right = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(forward, new System.Numerics.Vector3(0,0,1)));
            var up = System.Numerics.Vector3.Cross(right, forward);

            int W=96,H=96;
            var buf = new byte[W*H*4];
            var zbuf = new float[W*H];
            for(int i=0;i<zbuf.Length;i++) zbuf[i]=float.MaxValue;
            // background
            for(int y=0;y<H;y++) for(int x=0;x<W;x++){ int o=(y*W+x)*4; buf[o]=45; buf[o+1]=45; buf[o+2]=48; buf[o+3]=255; }

            System.Numerics.Vector2 Project(System.Numerics.Vector3 p, out float z)
            {
                var d = p - eye;
                float x = System.Numerics.Vector3.Dot(d,right);
                float y = System.Numerics.Vector3.Dot(d,up);
                z = System.Numerics.Vector3.Dot(d,forward);
                if (z <= 0.001f) z = 0.001f;
                float f = (W * 0.45f) * (dist / z);
                return new System.Numerics.Vector2(W*0.5f + x*f, H*0.5f - y*f);
            }

            for (int i=0; i+2 < tris.Count; i+=3)
            {
                var a = verts[tris[i]]; var b = verts[tris[i+1]]; var c = verts[tris[i+2]];
                // normal
                var n = System.Numerics.Vector3.Cross(b-a, c-a);
                float nl = n.Length(); if (nl < 1e-6f) continue; n/=nl;
                float shade = Math.Abs(System.Numerics.Vector3.Dot(n, System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(0.4f,0.3f,1f))));
                shade = 0.25f + 0.75f*shade;
                byte rr=(byte)(140*shade); byte gg=(byte)(155*shade); byte bb=(byte)(170*shade);
                var p0 = Project(a, out float z0);
                var p1 = Project(b, out float z1);
                var p2 = Project(c, out float z2);
                if (z0<=0.01f||z1<=0.01f||z2<=0.01f) continue;
                int minx = Math.Max(0, (int)MathF.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
                int maxx = Math.Min(W-1, (int)MathF.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
                int miny = Math.Max(0, (int)MathF.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
                int maxy = Math.Min(H-1, (int)MathF.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
                float denom = (p1.Y-p2.Y)*(p0.X-p2.X) + (p2.X-p1.X)*(p0.Y-p2.Y);
                if (Math.Abs(denom) < 1e-5f) continue;
                for (int y=miny;y<=maxy;y++)
                for (int x=minx;x<=maxx;x++)
                {
                    float px=x+0.5f, py=y+0.5f;
                    float w0=((p1.Y-p2.Y)*(px-p2.X) + (p2.X-p1.X)*(py-p2.Y))/denom;
                    float w1=((p2.Y-p0.Y)*(px-p2.X) + (p0.X-p2.X)*(py-p2.Y))/denom;
                    float w2=1f-w0-w1;
                    if (w0<0||w1<0||w2<0) continue;
                    float z = 1f/(w0/Math.Max(0.01f,z0)+w1/Math.Max(0.01f,z1)+w2/Math.Max(0.01f,z2));
                    int idx=y*W+x;
                    if (z >= zbuf[idx]) continue;
                    zbuf[idx]=z;
                    int o=idx*4; buf[o]=bb; buf[o+1]=gg; buf[o+2]=rr; buf[o+3]=255;
                }
            }
            var bmp = BitmapSource.Create(W,H,96,96, PixelFormats.Bgra32, null, buf, W*4);
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static ImageSource? TryDecodeDdsThumb(byte[] dds)
    {
        try
        {
            if (dds == null || dds.Length < 128) return null;
            if (dds[0] != 'D' || dds[1] != 'D' || dds[2] != 'S' || dds[3] != ' ') return null;
            int height = BitConverter.ToInt32(dds, 12);
            int width = BitConverter.ToInt32(dds, 16);
            int mipMapCount = BitConverter.ToInt32(dds, 28);
            int pfFlags = BitConverter.ToInt32(dds, 80);
            int fourCC = BitConverter.ToInt32(dds, 84);
            int rgbBitCount = BitConverter.ToInt32(dds, 88);
            int rMask = BitConverter.ToInt32(dds, 92);
            int gMask = BitConverter.ToInt32(dds, 96);
            int bMask = BitConverter.ToInt32(dds, 100);
            int aMask = BitConverter.ToInt32(dds, 104);
            int caps2 = BitConverter.ToInt32(dds, 112);
            int headerSize = 128; // DDS_HEADER + magic
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096) return null;
            // support uncompressed BGRA32/RGBA32 (what our XimgParser emits)
            bool isUncompressed = (pfFlags & 0x40) != 0; // DDPF_RGB
            if (!isUncompressed || rgbBitCount != 32) return null;
            int stride = width * 4;
            int needed = headerSize + stride * height;
            if (dds.Length < needed) return null;
            // copy pixels and swizzle if masks indicate BGRA (common)
            byte[] pixels = new byte[stride * height];
            System.Buffer.BlockCopy(dds, headerSize, pixels, 0, pixels.Length);
            // If masks are BGRA (B=0xFF,G=0xFF00,R=0xFF0000,A=0xFF000000) it's already BGRA for WPF
            bool isBgra = (bMask == 0x000000FF && gMask == 0x0000FF00 && rMask == 0x00FF0000);
            bool isRgba = (rMask == 0x000000FF && gMask == 0x0000FF00 && bMask == 0x00FF0000);
            if (isRgba)
            {
                for (int i = 0; i < pixels.Length; i += 4) { byte r = pixels[i]; pixels[i] = pixels[i+2]; pixels[i+2] = r; }
                isBgra = true;
            }
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            bmp.Freeze();
            // scale down for thumbnail
            var scaled = new TransformedBitmap(bmp, new ScaleTransform(96.0 / Math.Max(width,height), 96.0 / Math.Max(width,height)));
            scaled.Freeze();
            return scaled;
        }
        catch { return null; }
    }

    private static ImageSource MakeAxisIcon(MeshViewport.GizmoModeKind mode)
    {
        int w=24,h=24;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(35,35,35)), null, new Rect(0,0,w,h), 3,3);
            var p0 = new Point(5,18);
            var px = new Point(20,18);
            var py = new Point(5,4);
            var pz = new Point(13,12);
            Pen rx = new Pen(Brushes.IndianRed, 2.0);
            Pen gy = new Pen(Brushes.MediumSeaGreen, 2.0);
            Pen bz = new Pen(Brushes.CornflowerBlue, 2.0);
            dc.DrawLine(rx, p0, px); dc.DrawLine(gy, p0, py); dc.DrawLine(bz, p0, pz);
            void Arrow(Point tip, Vector dir, Brush b)
            {
                double len=Math.Sqrt(dir.X*dir.X+dir.Y*dir.Y); if(len<0.001) return;
                dir/=len; var n=new System.Windows.Vector(-dir.Y,dir.X);
                var a=tip-dir*4+n*2.2; var c=tip-dir*4-n*2.2;
                var geo=new StreamGeometry(); using(var gc=geo.Open()){ gc.BeginFigure(tip,true,true); gc.LineTo(a,true,false); gc.LineTo(c,true,false);} geo.Freeze(); dc.DrawGeometry(b,null,geo);
            }
            if (mode == MeshViewport.GizmoModeKind.Move)
            {
                Arrow(px, new System.Windows.Vector(1,0), Brushes.IndianRed);
                Arrow(py, new System.Windows.Vector(0,-1), Brushes.MediumSeaGreen);
                Arrow(pz, new System.Windows.Vector(1,-1), Brushes.CornflowerBlue);
            }
            else if (mode == MeshViewport.GizmoModeKind.Scale)
            {
                dc.DrawRectangle(Brushes.IndianRed,null,new Rect(px.X-2,px.Y-2,4,4));
                dc.DrawRectangle(Brushes.MediumSeaGreen,null,new Rect(py.X-2,py.Y-2,4,4));
                dc.DrawRectangle(Brushes.CornflowerBlue,null,new Rect(pz.X-2,pz.Y-2,4,4));
            }
            else
            {
                dc.DrawEllipse(null, new Pen(Brushes.IndianRed,1.6), new Point(12,12), 7,4);
                dc.DrawEllipse(null, new Pen(Brushes.MediumSeaGreen,1.2), new Point(12,12), 4,7);
            }
        }
        var rtb = new RenderTargetBitmap(w,h,96,96, PixelFormats.Pbgra32);
        rtb.Render(dv); rtb.Freeze(); return rtb;
    }

    private static ImageSource MakeTypeThumb(string label)
    {
        try
        {
            int w=64,h=64;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(55,55,60)), new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(90,90,95)),1), new Rect(0,0,w,h), 6, 6);
                var ft = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 14, Brushes.White, 1.0);
                dc.DrawText(ft, new Point((w-ft.Width)/2, (h-ft.Height)/2));
            }
            var rtb = new RenderTargetBitmap(w,h,96,96, PixelFormats.Pbgra32);
            rtb.Render(dv); rtb.Freeze(); return rtb;
        }
        catch { return null; }
    }

    private void DataViewMode_Click(object sender, RoutedEventArgs e)
    {
        bool icons = BtnDataIcons.IsChecked == true;
        if (icons)
        {
            DataList.ItemsPanel = CreateItemsPanelTemplate("WrapPanel");
            DataList.ItemTemplate = CreateIconTemplate();
        }
        else
        {
            DataList.ItemsPanel = null;
            DataList.ItemTemplate = CreateListTemplate();
        }
    }

    private static ItemsPanelTemplate CreateItemsPanelTemplate(string type)
    {
        var t = new ItemsPanelTemplate();
        if (type == "WrapPanel")
        {
            var f = new FrameworkElementFactory(typeof(WrapPanel));
            f.SetValue(WrapPanel.IsItemsHostProperty, true);
            t.VisualTree = f;
        }
        return t;
    }

    private static DataTemplate CreateListTemplate()
    {
        var sp = new FrameworkElementFactory(typeof(StackPanel));
        sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        sp.SetValue(StackPanel.MarginProperty, new Thickness(2));
        var img = new FrameworkElementFactory(typeof(System.Windows.Controls.Image));
        img.SetBinding(System.Windows.Controls.Image.SourceProperty, new System.Windows.Data.Binding("Thumbnail"));
        img.SetValue(System.Windows.Controls.Image.WidthProperty, 32.0);
        img.SetValue(System.Windows.Controls.Image.HeightProperty, 32.0);
        img.SetValue(System.Windows.Controls.Image.MarginProperty, new Thickness(0,0,6,0));
        img.SetValue(System.Windows.Controls.Image.StretchProperty, Stretch.Uniform);
        sp.AppendChild(img);
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        tb.SetValue(TextBlock.ForegroundProperty, Brushes.LightGray);
        sp.AppendChild(tb);
        return new DataTemplate { VisualTree = sp };
    }

    private static DataTemplate CreateIconTemplate()
    {
        var sp = new FrameworkElementFactory(typeof(StackPanel));
        sp.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
        sp.SetValue(StackPanel.MarginProperty, new Thickness(4));
        sp.SetValue(StackPanel.WidthProperty, 96.0);
        var img = new FrameworkElementFactory(typeof(System.Windows.Controls.Image));
        img.SetBinding(System.Windows.Controls.Image.SourceProperty, new System.Windows.Data.Binding("Thumbnail"));
        img.SetValue(System.Windows.Controls.Image.WidthProperty, 80.0);
        img.SetValue(System.Windows.Controls.Image.HeightProperty, 80.0);
        img.SetValue(System.Windows.Controls.Image.StretchProperty, Stretch.Uniform);
        sp.AppendChild(img);
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        tb.SetValue(TextBlock.ForegroundProperty, Brushes.LightGray);
        tb.SetValue(TextBlock.FontSizeProperty, 10.0);
        tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        tb.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        sp.AppendChild(tb);
        return new DataTemplate { VisualTree = sp };
    }

    private void ToggleTextures_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ShowTextures = BtnTex.IsChecked == true;
        Log("Textures: " + (MeshViewport.ShowTextures ? "ON" : "OFF"));
    }
    private void ToggleBBox_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ShowBBox = BtnBBox.IsChecked == true;
        Log("BBox: " + (MeshViewport.ShowBBox ? "ON" : "OFF"));
    }
    private void ToggleWireframe_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ShowWireframe = BtnWire.IsChecked == true;
        Log("Wireframe: " + (MeshViewport.ShowWireframe ? "ON" : "OFF"));
    }
    private void ToggleGizmo_Click(object sender, RoutedEventArgs e)
    {
        MeshViewport.ShowGizmo = BtnGizmo.IsChecked == true;
        try { GizmoModePanel.Visibility = MeshViewport.ShowGizmo ? Visibility.Visible : Visibility.Collapsed; } catch { }
        Log("Gizmo: " + (MeshViewport.ShowGizmo ? "ON" : "OFF"));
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
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        bool hasPos = false;
        foreach (var sm in mesh.SubMeshes)
        {
            int vcount = sm.Positions.Count / 3;
            if (vcount == 0 || sm.Indices.Count == 0) continue;
            var verts = new VertexPositionNormalTexture[vcount];
            for (int i = 0; i < vcount; i++)
            {
                int o = i * 3;
                var p = new Vector3(sm.Positions[o], sm.Positions[o + 1], sm.Positions[o + 2]);
                var uv = i * 3 < sm.Uvws.Count ? new Vector2(sm.Uvws[i * 3], sm.Uvws[i * 3 + 1]) : Vector2.Zero;
                verts[i] = new VertexPositionNormalTexture(p, Vector3.UnitY, uv);
                min = Vector3.Min(min, p); max = Vector3.Max(max, p); hasPos = true;
            }
            var normals = new Vector3[vcount];
            for (int i = 0; i + 2 < sm.Indices.Count; i += 3)
            {
                int ia = (int)sm.Indices[i]; int ib = (int)sm.Indices[i + 1]; int ic = (int)sm.Indices[i + 2];
                if ((uint)ia >= (uint)vcount || (uint)ib >= (uint)vcount || (uint)ic >= (uint)vcount) continue;
                Vector3 a = verts[ia].Position; Vector3 b = verts[ib].Position; Vector3 c = verts[ic].Position;
                Vector3 n = Vector3.Cross(b - a, c - a); float len = n.Length(); if (len > 1e-8f) n /= len; else n = Vector3.UnitY;
                normals[ia] += n; normals[ib] += n; normals[ic] += n;
            }
            for (int i = 0; i < vcount; i++) { var n = normals[i]; float len = n.Length(); n = len > 1e-8f ? n / len : Vector3.UnitY; verts[i] = new VertexPositionNormalTexture(verts[i].Position, n, verts[i].TextureCoordinate); }
            subs.Add(new LoadedMeshData.Sub { Vertices = verts, Indices = sm.Indices.ToArray(), MaterialName = sm.MaterialName });
        }
        data.SubMeshes = subs.ToArray();
        if (hasPos) { data.Center = (min + max) * 0.5f; var extv = max - min; data.Radius = Math.Max(extv.X, Math.Max(extv.Y, extv.Z)) * 0.5f; if (data.Radius < 0.0001f) data.Radius = 1f; }
        return data;
    }

    private void BindTextures(string meshPath, LoadedMeshData mesh)
    {
        try
        {
            _resolver.Paks = _paks;
            string? dir = Path.GetDirectoryName(meshPath);
            if (dir != null)
            {
                _resolver.AddRoot(dir);
                var cur = new DirectoryInfo(dir);
                for (int i = 0; i < 6 && cur != null; i++)
                {
                    bool isDriveRoot = cur.Parent == null;
                    if (!isDriveRoot) _resolver.AddRoot(cur.FullName);
                    try
                    {
                        foreach (var sib in cur.GetDirectories())
                        {
                            string n = sib.Name.ToLowerInvariant();
                            if (n.Contains("material") || n.Contains("image") || n.Contains("texture") || n.Contains("mesh") || n.Contains("compiled") || n.Equals("data", StringComparison.OrdinalIgnoreCase))
                                _resolver.AddRoot(sib.FullName);
                        }
                    }
                    catch { /* access denied etc */ }
                    cur = isDriveRoot ? null : cur.Parent;
                }
            }
            _resolver.IndexRoots();
            int bound = 0;
            foreach (var sm in mesh.SubMeshes)
            {
                var tex = _resolver.TryLoadTextureDdsForMaterial(sm.MaterialName);
                if (tex == null || tex.Length == 0)
                {
                    string baseName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(sm.MaterialName ?? ""));
                    if (string.IsNullOrWhiteSpace(baseName)) baseName = Path.GetFileNameWithoutExtension(sm.MaterialName ?? "");
                    tex = _resolver.TryLoadTextureByBaseName(baseName);
                    if (tex != null && tex.Length > 0) Log($"  texture fallback by basename: {baseName}");
                }
                if (tex != null && tex.Length > 0) { sm.TextureDds = tex; bound++; Log($"  texture bound: {sm.MaterialName}"); }
                else
                {
                    string? matPath = _resolver.ResolveByName(sm.MaterialName);
                    string hints = "";
                    try
                    {
                        var matBytes = _resolver.ReadBytesByName(sm.MaterialName);
                        if (matBytes != null)
                        {
                            var md = GenomeWorldEditor.Dx11.Formats.Mesh.XshmatParser.Parse(matBytes);
                            hints = $" diff='{md.DiffuseTexture}' hints={md.TextureHints.Count} strings={md.Strings.Count}";
                            if (md.TextureHints.Count > 0) hints += " first='" + md.TextureHints[0] + "'";
                        }
                    }
                    catch { }
                    Log($"  texture not found for material: {sm.MaterialName} (matResolved={(matPath ?? "null")}){hints}");
                }
            }
            Log($"Textures bound: {bound}/{mesh.SubMeshes.Length} (roots={_resolver.Roots.Count} paks={_paks.Paks.Count})");
        }
        catch (Exception ex) { Log("BindTextures error: " + ex.Message); }
    }

    private static void ShowTextWindow(string title, string text)
    {
        var w = new Window { Title = title, Width = 1000, Height = 700, Owner = Application.Current?.MainWindow };
        w.Content = new TextBox { Text = text, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(8) };
        w.Show();
    }
}
