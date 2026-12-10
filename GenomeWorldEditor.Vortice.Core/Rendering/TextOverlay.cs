using GenomeWorldEditor.Dx11.Interfaces;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using Size = System.Drawing.Size;

namespace GenomeWorldEditor.Dx11.Rendering;

internal sealed class TextOverlay : ISceneLayer
{
    private const string Text = "drawText";

    // This layer clears the target via Direct2D before the geometry passes.
    internal static SceneLayer Registration { get; } = new(
        [new DrawCommand(Text, "Draw text")], _ => new TextOverlay(), DrawOrder: -1);

    private readonly IDWriteTextFormat format;

    public TextOverlay()
    {
        using var factory = DWrite.DWriteCreateFactory<IDWriteFactory>();
        format = factory.CreateTextFormat("Arial", 20.0f);
        try
        {
            format.TextAlignment = TextAlignment.Center;
            format.ParagraphAlignment = ParagraphAlignment.Center;
        }
        catch
        {
            format.Dispose();
            throw;
        }
    }

    public void Draw(in SceneFrame frame, ISceneVisibility visibility)
    {
        if (visibility.IsVisible(Text))
            DrawText(frame.Target, frame.Size, frame.IsLeftViewport ? Colors.Orange : Colors.YellowGreen);
    }

    private void DrawText(ID2D1RenderTarget target, Size size, Color4 color)
    {
        using var brush = target.CreateSolidColorBrush(color);
        var height = size.Height / 5;
        var bounds = new Rect(0, height * 4, size.Width, height);

        target.BeginDraw();
        target.Clear(Colors.CornflowerBlue);
        target.DrawText("DirectWrite & Direct2D", format, bounds, brush);
        target.EndDraw().CheckError();
    }

    public void Dispose() => format.Dispose();
}
