using System.Text.Json;
using System.Text.Json.Serialization;

namespace Iris.Editor;

/// <summary>
/// A view being designed: the class it generates and its element tree. Saved as JSON in a <c>.iris.json</c> file,
/// next to the generated code.
/// </summary>
internal sealed class ViewDocument
{
    public const string Extension = ".iris.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Name of the generated class.
    /// </summary>
    public string ClassName { get; set; } = "NewView";

    /// <summary>
    /// Namespace of the generated class.
    /// </summary>
    public string Namespace { get; set; } = "MyPlugin.Views";

    /// <summary>
    /// What the generated class is built on. Left out of the file when <see cref="ExportTarget.Iris"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ExportTarget Target { get; set; }

    /// <summary>
    /// The screen: the DisplayKit canvas, parent of every element.
    /// </summary>
    public ViewNode Root { get; set; } = new() { Kind = NodeKind.Screen };

    public static ViewDocument Load(string path)
    {
        return Parse(File.ReadAllText(path));
    }

    public static ViewDocument Parse(string json)
    {
        ViewDocument document = JsonSerializer.Deserialize<ViewDocument>(json, Json) ?? throw new InvalidDataException("The view file is empty");
        if (document.Root.Kind != NodeKind.Screen)
            throw new InvalidDataException("The root of a view must be its screen");

        foreach (ViewNode node in document.Root.Descendants().Prepend(document.Root))
        {
            foreach (string member in StyleCatalog.Removed)
                node.Styles.Remove(member);
        }

        return document;
    }

    public static ViewNode Clone(ViewNode node)
    {
        return JsonSerializer.Deserialize<ViewNode>(JsonSerializer.Serialize(node, Json), Json)!;
    }

    public string ToJson()
    {
        return JsonSerializer.Serialize(this, Json);
    }

    public void Save(string path)
    {
        File.WriteAllText(path, ToJson());
    }

    /// <summary>
    /// Child indices from the root to <paramref name="node"/>, stable across a save and reload.
    /// </summary>
    public int[] PathOf(ViewNode node)
    {
        List<int> path = [];

        for (ViewNode current = node; Root.FindParent(current) is { } parent; current = parent)
            path.Insert(0, parent.Children.IndexOf(current));

        return [.. path];
    }

    public ViewNode? NodeAt(int[] path)
    {
        ViewNode node = Root;

        foreach (int index in path)
        {
            if (index < 0 || index >= node.Children.Count)
                return null;

            node = node.Children[index];
        }

        return node;
    }
}

/// <summary>
/// The base of the generated class.
/// </summary>
internal enum ExportTarget
{
    /// <summary>
    /// An IrisElement that builds its canvas in Build.
    /// </summary>
    Iris = 0,

    /// <summary>
    /// A plain class whose Create returns a DisplayKit canvas, without Iris.
    /// </summary>
    DisplayKit = 1,
}

/// <summary>
/// The kind of a node, which decides the DisplayKit element it becomes.
/// </summary>
internal enum NodeKind
{
    Screen = 0,
    Box = 1,
    Text = 2,
}

/// <summary>
/// One element of a view. <see cref="Styles"/> maps DisplayKit members (<c>Flex.Direction</c>) to raw values, as
/// described by <see cref="StyleCatalog"/>.
/// </summary>
internal sealed class ViewNode
{
    public NodeKind Kind { get; set; } = NodeKind.Box;

    public string Name { get; set; } = "";

    /// <summary>
    /// True to expose the element as a field of the generated class.
    /// </summary>
    public bool IsBound { get; set; }

    public string? Text { get; set; }

    public Dictionary<string, string> Styles { get; set; } = [];

    public List<ViewNode> Children { get; set; } = [];

    [JsonIgnore]
    public bool IsAbsolute => Styles.GetValueOrDefault("Position.Position") == "Absolute";

    /// <summary>
    /// The name shown in the editor and its messages, a default per kind when unnamed.
    /// </summary>
    [JsonIgnore]
    public string DisplayName => Kind switch
    {
        NodeKind.Screen => Strings.NameScreen,
        _ when !string.IsNullOrWhiteSpace(Name) => Name,
        NodeKind.Text => Strings.NameText,
        _ => Strings.NameBox,
    };

    public ViewNode? FindParent(ViewNode child)
    {
        foreach (ViewNode node in Children)
        {
            if (node == child)
                return this;

            if (node.FindParent(child) is { } parent)
                return parent;
        }

        return null;
    }

    public IEnumerable<ViewNode> Descendants()
    {
        foreach (ViewNode child in Children)
        {
            yield return child;

            foreach (ViewNode descendant in child.Descendants())
                yield return descendant;
        }
    }
}
