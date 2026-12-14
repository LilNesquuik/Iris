using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Iris.Editor;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        L.Load();
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args is ["--export", { } path])
            return Export(path);

        if (args is ["--to-percent", string view])
            return ToPercent(view);

        if (args is ["--scale-px", string factor, string target])
            return ScalePixels(factor, target);

        return Run(args.FirstOrDefault(arg => !arg.StartsWith("--")), toPercent: false, args);
    }

    // Multiplies every pixel value of a saved view, or of every view under a folder, then saves and regenerates it.
    // Running it twice scales twice.
    private static int ScalePixels(string factorText, string target)
    {
        if (!StyleCatalog.TryParseNumber(factorText, out float factor) || factor <= 0 || factor == 1)
        {
            Console.Error.WriteLine($"error: the factor must be a number above 0 and other than 1, got '{factorText}'");
            return 1;
        }

        List<string> files = Directory.Exists(target) ? IrisProject.ViewsUnder(target) : [target];
        int failed = 0;

        foreach (string file in files)
        {
            try
            {
                ViewDocument document = ViewDocument.Load(file);
                int count = PixelScaler.Scale(document, factor);
                List<string> errors = CodeGenerator.Validate(document);

                if (errors.Count > 0)
                {
                    foreach (string error in errors)
                        Console.Error.WriteLine($"error: {file}: {error}");

                    failed++;
                    continue;
                }

                document.Save(file);

                foreach (string written in CodeGenerator.Export(document, Path.GetDirectoryName(Path.GetFullPath(file))!))
                    Console.WriteLine(L.F(Strings.FormatWrote, written));

                Console.WriteLine($"{file}: {count} values scaled by {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
            {
                Console.Error.WriteLine($"error: {file}: {exception.Message}");
                failed++;
            }
        }

        return failed == 0 ? 0 : 1;
    }

    private static int Run(string? path, bool toPercent, string[] args)
    {
        return AppBuilder.Configure(() => new App(path, toPercent))
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }

    // Convert to % on a whole saved view, then saves it and regenerates its code. The conversion reads the layout
    // of the preview, so the editor window opens for the time it takes.
    private static int ToPercent(string path)
    {
        try
        {
            ViewDocument.Load(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 1;
        }

        return Run(path, toPercent: true, []);
    }

    // Regenerates the code of a saved view without opening the editor, for scripts and CI.
    private static int Export(string path)
    {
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

internal sealed class App(string? path, bool toPercent) : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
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
        {
            MainWindow window = new(path);
            desktop.MainWindow = window;

            // Posted, so the preview is laid out before the conversion reads it.
            if (toPercent)
                window.Opened += (_, _) => Dispatcher.UIThread.Post(() => desktop.Shutdown(window.ConvertViewToPercent() ? 0 : 1), DispatcherPriority.Background);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
