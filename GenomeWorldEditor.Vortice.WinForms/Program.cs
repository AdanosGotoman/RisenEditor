using GenomeWorldEditor.Dx11.Rendering;
using GenomeWorldEditor.Dx11.WinForms.UI;

namespace GenomeWorldEditor.Dx11.WinForms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var scene = new DemoScene();
        using var renderer = scene.CreateRenderer();
        using var window = new MainWindow(renderer, scene.DrawTarget, scene.Camera);
        Application.Run(window);
    }
}
