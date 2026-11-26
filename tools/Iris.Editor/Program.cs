using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Iris.Editor;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        L.Load();

        if (args is ["--export", { } path])
            return Export(path);

        AppBuilder.Configure(() => new App(args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? null))
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);

        return 0;
    }

    // Regenerates the code of a saved view without opening the editor, for scripts and CI.
    private static int Export(string path)
    {
        // Messages are translated: accented letters must survive the console.
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        try
        {
            if (Directory.Exists(path))
                return ExportProject(path);

            ViewDocument document = ViewDocument.Load(path);
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;

            foreach (string file in CodeGenerator.Export(document, directory))
                Console.WriteLine(L.F(Strings.FormatWrote, file));

            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 1;
        }
    }

    private static int ExportProject(string directory)
    {
        if (IrisProject.Find(directory) is not { } project)
        {
            Console.Error.WriteLine($"error: {L.F(Strings.StatusNoProject, directory)}");
            return 1;
        }

        List<string> problems = [];
        foreach (string file in project.ExportAll(problems))
            Console.WriteLine(L.F(Strings.FormatWrote, file));

        foreach (string problem in problems)
            Console.Error.WriteLine($"error: {problem}");

        return problems.Count == 0 ? 0 : 1;
    }
}

internal sealed class App(string? path) : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        // One accent for the whole editor: Fluent's controls take it instead of the system color.
        Styles.Add(new FluentTheme
        {
            Palettes = { [ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#4FA3FF") } },
        });
        Styles.Add(new StyleInclude(new Uri("avares://iris-editor/"))
        {
            Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml"),
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(path);

        base.OnFrameworkInitializationCompleted();
    }
}
