using GenomeWorldEditor.Dx11.Interfaces;

namespace GenomeWorldEditor.Dx11.Rendering;

internal interface ISceneVisibility
{
    bool IsVisible(string name);
}

internal sealed class SceneState : IDrawTarget, ISceneVisibility
{
    private const string All = "drawAll";
    private readonly HashSet<string> elementNames;
    private string? selectedName;

    public SceneState(IEnumerable<DrawCommand> elements)
    {
        var commands = elements.ToArray();
        elementNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in commands)
        {
            if (string.Equals(command.Name, All, StringComparison.OrdinalIgnoreCase) || !elementNames.Add(command.Name))
                throw new ArgumentException($"Duplicate or reserved draw command: '{command.Name}'.", nameof(elements));
        }

        Commands = Array.AsReadOnly([.. commands, new DrawCommand(All, "Draw all")]);
        selectedName = All; // default: draw everything
    }

    public IReadOnlyList<DrawCommand> Commands { get; }

    public bool IsVisible(string name)
        => selectedName == All || StringComparer.OrdinalIgnoreCase.Equals(selectedName, name);

    public void SetDrawObject(string name)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(name, All))
            selectedName = All;
        else if (elementNames.Contains(name))
            selectedName = name;
        else
            throw new ArgumentException($"Unknown draw command: '{name}'.", nameof(name));
    }
}
