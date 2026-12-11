using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

internal partial class VfsWindow : Window
{
    private readonly WpfResourceResolver _resolver;
    private readonly PakStore _paks;
    private List<Row> _all = new();

    public VfsWindow(WpfResourceResolver resolver, PakStore paks)
    {
        _resolver = resolver;
        _paks = paks;
        InitializeComponent();
        RefreshList();
    }

    private void Rebuild_Click(object sender, RoutedEventArgs e)
    {
        _resolver.Paks = _paks;
        _resolver.IndexRoots();
        RefreshList();
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select data folder" };
        if (dlg.ShowDialog(this) != true) return;
        _resolver.Paks = _paks;
        _resolver.AddRoot(dlg.FolderName);
        _resolver.IndexRoots();
        RefreshList();
    }

    private void AddPak_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "G3 PAK (*.pak;*.p00;*.p01;*.p02;*.p03;*.mod)|*.pak;*.p00;*.p01;*.p02;*.p03;*.mod|All files (*.*)|*.*", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        foreach (var p in dlg.FileNames) { try { _paks.Add(p); } catch { } }
        _resolver.Paks = _paks;
        _resolver.IndexRoots();
        RefreshList();
    }

    private void RefreshList()
    {
        _all = new List<Row>();
        foreach (var (name, source, location) in _resolver.EnumerateEntries())
        {
            _all.Add(new Row { Name = name, Source = source, Location = location });
            if (_all.Count >= 20000) break; // lazy/limit baseline
        }
        ApplyFilter();
        StatusText.Text = $"Disk: {_resolver.IndexedDiskFiles}  PAK: {_resolver.IndexedPakEntries}  Shown: {((System.Collections.ICollection?)Grid.ItemsSource)?.Count ?? _all.Count} (limit 20000)";
    }

    private void ApplyFilter()
    {
        string f = FilterBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(f)) { Grid.ItemsSource = _all.ToList(); return; }
        Grid.ItemsSource = _all.Where(r => r.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || r.Location.Contains(f, StringComparison.OrdinalIgnoreCase)).Take(20000).ToList();
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string Source { get; set; } = "";
        public string Location { get; set; } = "";
    }
}
