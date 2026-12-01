using System.IO.Enumeration;
using System.Xml.Linq;

namespace Iris.Editor;

/// <summary>
/// A plugin project: the folder of its <c>.csproj</c>. Its views are every <c>.iris.json</c> under that folder, and
/// new ones go to <c>Views/</c> in the <c>&lt;RootNamespace&gt;.Views</c> namespace, next to their generated code.
/// </summary>
internal sealed class IrisProject
{
    public const string ViewsFolder = "Views";

    private IrisProject(string root, string name, string rootNamespace)
    {
        Root = root;
        Name = name;
        Namespace = $"{rootNamespace}.{ViewsFolder}";
    }

    public string Root { get; }

    /// <summary>
    /// The <c>.csproj</c> file name, without extension.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Namespace of new views.
    /// </summary>
    public string Namespace { get; }

    public string ViewsDirectory => Path.Combine(Root, ViewsFolder);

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
                return new IrisProject(current.FullName, Path.GetFileNameWithoutExtension(csproj.Name), RootNamespace(csproj));
        }

        return null;
    }

    /// <summary>
    /// Every view of the project, build outputs left out, sorted by path.
    /// </summary>
    public List<string> Views()
    {
        return
        [
            .. new FileSystemEnumerable<string>(Root, (ref FileSystemEntry entry) => entry.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && entry.FileName.EndsWith(".iris.json", StringComparison.OrdinalIgnoreCase),
                    ShouldRecursePredicate = (ref FileSystemEntry entry) => !(entry.FileName is "bin" or "obj" or ".git" or "node_modules"),
                }
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// Where a new view of class <paramref name="className"/> is saved.
    /// </summary>
    public string PathFor(string className)
    {
        return Path.Combine(ViewsDirectory, $"{className}.iris.json");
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
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
            {
                problems.Add($"{name}: {exception.Message}");
            }
        }

        return written;
    }

    // An MSBuild expression such as $(MSBuildProjectName) is not resolved: the file name stands in, as MSBuild's default.
    private static string RootNamespace(FileInfo csproj)
    {
        try
        {
            string? value = XDocument.Load(csproj.FullName).Descendants().FirstOrDefault(element => element.Name.LocalName == "RootNamespace")?.Value.Trim();
            if (!string.IsNullOrEmpty(value) && !value.Contains('$'))
                return value;
        }
        catch (Exception exception) when (exception is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
        }

        return Path.GetFileNameWithoutExtension(csproj.Name).Replace('-', '_').Replace(' ', '_');
    }
}
