using System.IO.Enumeration;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Iris.Editor;

/// <summary>
/// A plugin project: the folder of its <c>.csproj</c>. Its views are every <c>.iris.json</c> under that folder. As in
/// C#, a view's namespace follows its folder: <c>Views/Hud/Health.iris.json</c> is in
/// <c>&lt;RootNamespace&gt;.Views.Hud</c>.
/// </summary>
internal sealed class IrisProject
{
    private const string ViewsFolder = "Views";

    private IrisProject(string root, string name, string rootNamespace)
    {
        Root = root;
        Name = name;
        RootNamespace = rootNamespace;
    }

    public string Root { get; }

    /// <summary>
    /// The <c>.csproj</c> file name, without extension.
    /// </summary>
    public string Name { get; }

    public string RootNamespace { get; }

    /// <summary>
    /// Namespace of the <c>Views</c> folder, where new views go by default.
    /// </summary>
    public string ViewsNamespace => $"{RootNamespace}.{ViewsFolder}";

    /// <summary>
    /// The project of <paramref name="directory"/> or of its nearest parent with a <c>.csproj</c>, or null.
    /// </summary>
    public static IrisProject? Find(string directory)
    {
        for (DirectoryInfo? current = new(Path.GetFullPath(directory)); current != null; current = current.Parent)
        {
            if (!current.Exists)
                continue;

            FileInfo? csproj = current.EnumerateFiles("*.csproj").OrderBy(file => file.Name, StringComparer.Ordinal).FirstOrDefault();
            if (csproj != null)
                return new IrisProject(current.FullName, Path.GetFileNameWithoutExtension(csproj.Name), ReadRootNamespace(csproj));
        }

        return null;
    }

    /// <summary>
    /// The project of the view saved at <paramref name="path"/>, or null.
    /// </summary>
    public static IrisProject? OfView(string path)
    {
        return Find(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public static bool SamePath(string a, string b)
    {
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every view of the project, build outputs left out, sorted by folder then by name.
    /// </summary>
    public List<string> Views()
    {
        return ViewsUnder(Root);
    }

    /// <summary>
    /// Every view under <paramref name="folder"/>, build outputs left out, sorted by folder then by name.
    /// </summary>
    public static List<string> ViewsUnder(string folder)
    {
        return
        [
            .. new FileSystemEnumerable<string>(folder, (ref FileSystemEntry entry) => entry.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && entry.FileName.EndsWith(ViewDocument.Extension, StringComparison.OrdinalIgnoreCase),
                    ShouldRecursePredicate = (ref FileSystemEntry entry) => !(entry.FileName is "bin" or "obj" or ".git" or "node_modules"),
                }
                .OrderBy(view => Path.GetDirectoryName(view), StringComparer.OrdinalIgnoreCase)
                .ThenBy(view => Path.GetFileName(view), StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// Namespace of the views in <paramref name="directory"/>, or null when the folder is outside the project or its
    /// path does not make a valid namespace.
    /// </summary>
    public string? NamespaceOf(string directory)
    {
        string relative = Path.GetRelativePath(Root, directory);
        string name = relative == "." ? RootNamespace : $"{RootNamespace}.{relative.Replace(Path.DirectorySeparatorChar, '.')}";
        return CodeGenerator.IsNamespace(name) ? name : null;
    }

    /// <summary>
    /// Where <paramref name="document"/> is saved: in the folder of its namespace. Null when its class or namespace is
    /// invalid, or its namespace is outside the project's.
    /// </summary>
    public string? PathFor(ViewDocument document)
    {
        if (!CodeGenerator.IsClassName(document.ClassName)
            || !CodeGenerator.IsNamespace(document.Namespace)
            || !$"{document.Namespace}.".StartsWith($"{RootNamespace}.", StringComparison.Ordinal))
        {
            return null;
        }

        string folder = document.Namespace[RootNamespace.Length..].TrimStart('.').Replace('.', Path.DirectorySeparatorChar);
        return Path.Combine(Root, folder, document.ClassName + ViewDocument.Extension);
    }

    /// <summary>
    /// Exports every view next to its <c>.iris.json</c>. Returns the written paths; a view that cannot be exported
    /// adds a line to <paramref name="problems"/> and the others are still exported.
    /// </summary>
    public List<string> ExportAll(List<string> problems)
    {
        List<string> written = [];

        foreach (string path in Views())
        {
            string name = Path.GetRelativePath(Root, path);

            try
            {
                ViewDocument document = ViewDocument.Load(path);
                List<string> errors = CodeGenerator.Validate(document);

                if (errors.Count > 0)
                    problems.Add($"{name}: {string.Join(" ", errors)}");
                else
                    written.AddRange(CodeGenerator.Export(document, Path.GetDirectoryName(path)!));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                problems.Add($"{name}: {exception.Message}");
            }
        }

        return written;
    }

    // An MSBuild expression such as $(MSBuildProjectName) is not resolved: the file name stands in, as MSBuild's default.
    private static string ReadRootNamespace(FileInfo csproj)
    {
        try
        {
            string? value = XDocument.Load(csproj.FullName).Descendants().FirstOrDefault(element => element.Name.LocalName == "RootNamespace")?.Value.Trim();
            if (!string.IsNullOrEmpty(value) && !value.Contains('$'))
                return value;
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
        }

        return Path.GetFileNameWithoutExtension(csproj.Name).Replace('-', '_').Replace(' ', '_');
    }
}
