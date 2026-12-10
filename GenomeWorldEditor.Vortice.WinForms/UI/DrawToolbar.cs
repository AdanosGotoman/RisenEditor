namespace GenomeWorldEditor.Dx11.WinForms.UI;

/// <summary>Shows the available draw commands and wraps them as needed.</summary>
internal sealed class DrawToolbar : FlowLayoutPanel
{
    private readonly Action<string> onClick;

    public DrawToolbar(Action<string> onClick)
    {
        this.onClick = onClick;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        WrapContents = true;
    }

    public void Register(string name, string label)
    {
        var button = new Button
        {
            Name = name,
            Text = label,
            AutoSize = true,
            Margin = new Padding(0, 0, 8, 6),
            Padding = new Padding(12, 4, 12, 4)
        };

        button.Click += (_, _) => onClick(name);
        Controls.Add(button);
    }
}
