using System.Windows;

namespace GenomeWorldEditor.Dx11.Wpf.UI;

public partial class VfsWindow : Window
{
    private readonly WpfResourceResolver _resolver;
    public VfsWindow(WpfResourceResolver resolver)
    {
        _resolver = resolver;
        InitializeComponent();
        RefreshList();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) { _resolver.IndexRoots(); RefreshList(); }
    private void FilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RefreshList();

    private void RefreshList()
    {
        var f = string.IsNullOrWhiteSpace(FilterBox.Text) ? null : FilterBox.Text.Trim();
        var rows = _resolver.EnumerateVfs(f, 5000).Select(x => new Row { Name = x.name, Source = x.source }).ToList();
        Grid.ItemsSource = rows;
        StatusText.Text = $"disk={_resolver.IndexedDiskFiles} pak={_resolver.IndexedPakEntries} shown={rows.Count}";
    }

    private sealed class Row { public string Name { get; set; } = ""; public string Source { get; set; } = ""; }
}
