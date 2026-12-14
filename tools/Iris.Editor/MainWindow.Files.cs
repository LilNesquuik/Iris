using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace Iris.Editor;

/// <summary>
/// Projects, views on disk, saving, exporting and the confirmation dialogs.
/// </summary>
internal sealed partial class MainWindow
{
    private sealed record ViewFolder(string Name, List<object> Items);

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;

        Reset(NewDocument(), null);
        Status(Strings.StatusNewView);
    }

    // In a project, a new view takes the namespace of the open view's folder, else the one of the Views folder.
    private ViewDocument NewDocument()
    {
        ViewDocument document = new();

        if (_project != null)
            document.Namespace = (_path == null ? null : _project.NamespaceOf(Path.GetDirectoryName(Path.GetFullPath(_path))!)) ?? _project.ViewsNamespace;

        return document;
    }

    private async Task OpenProjectAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;

        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.DialogOpenProjectTitle,
        });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            OpenProject(path);
    }

    // Opens the first view of the project, or a new view in its namespace when it has none yet.
    private void OpenProject(string directory)
    {
        if (IrisProject.Find(directory) is not { } project)
        {
            Status(L.F(Strings.StatusNoProject, directory), true);
            return;
        }

        _project = project;
        Remember(project);
        List<string> views = RefreshProjectViews();

        if (views.Count > 0)
            Load(views[0]);
        else
            Reset(NewDocument(), null);

        // A view that failed to load keeps its error in the status bar.
        if (views.Count == 0 || _path != null)
            Status(L.F(Strings.StatusProjectOpened, project.Name, views.Count));
    }

    private async Task OpenViewAsync(string path)
    {
        if (_path != null && IrisProject.SamePath(path, _path))
            return;

        if (await ConfirmDiscardAsync())
            Load(path);
        else
            RefreshProjectViews();
    }

    // Lists the project's views by folder and selects the open one. Returns the views.
    private List<string> RefreshProjectViews()
    {
        _projectPanel.IsVisible = _project != null;
        if (_project == null)
            return [];

        List<string> views;
        try
        {
            views = _project.Views();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            views = [];
        }

        _viewsHeading.Text = L.F(Strings.FormatHeadingViews, _project.Name);

        // Replacing an unchanged source recycles the item containers and leaves a stale highlight.
        if (!views.SequenceEqual(_projectViews))
        {
            _projectViews = views;
            _syncingSelection = true;
            _viewTree.ItemsSource = GroupByFolder(views, _project.Root);
            _syncingSelection = false;
        }

        SelectOpenView();
        return views;
    }

    private void SelectOpenView()
    {
        _syncingSelection = true;
        _viewTree.SelectedItem = _projectViews.FirstOrDefault(view => _path != null && IrisProject.SamePath(view, _path));
        _syncingSelection = false;
    }

    // Views as a tree of folders, relative to the project root. A single top folder, such as Views, is unwrapped.
    private static List<object> GroupByFolder(List<string> views, string root)
    {
        Dictionary<string, List<object>> folders = new(StringComparer.OrdinalIgnoreCase);

        List<object> ItemsOf(string folder)
        {
            if (folders.TryGetValue(folder, out List<object>? items))
                return items;

            items = [];
            folders[folder] = items;

            if (folder.Length > 0)
                ItemsOf(Path.GetDirectoryName(folder) ?? "").Add(new ViewFolder(Path.GetFileName(folder), items));

            return items;
        }

        List<object> top = ItemsOf("");

        foreach (string view in views)
        {
            string folder = Path.GetRelativePath(root, Path.GetDirectoryName(view)!);
            ItemsOf(folder == "." ? "" : folder).Add(view);
        }

        while (top is [ViewFolder single])
            top = single.Items;

        return top;
    }

    // A folder folds or unfolds on click. The template is also invoked with null when a container is recycled.
    private Control ViewLabel(object? item)
    {
        if (item is ViewFolder folder)
        {
            StackPanel label = new() { Orientation = Orientation.Horizontal, Spacing = 8, Background = Brushes.Transparent };
            label.Children.Add(StrokeIcon(FolderIcon, IconBrush));
            label.Children.Add(new TextBlock { Text = folder.Name, Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center });
            label.Tapped += (_, _) =>
            {
                if (label.FindAncestorOfType<TreeViewItem>() is { } container)
                    container.IsExpanded = !container.IsExpanded;
            };

            return label;
        }

        string path = item as string ?? "";
        string file = Path.GetFileName(path);
        TextBlock name = new()
        {
            Text = file.EndsWith(ViewDocument.Extension, StringComparison.OrdinalIgnoreCase) ? file[..^ViewDocument.Extension.Length] : file,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        ToolTip.SetTip(name, _project == null ? path : Path.GetRelativePath(_project.Root, path));
        return name;
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.DialogOpenTitle,
            FileTypeFilter = [ViewFileType],
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            Load(path);
    }

    private void Load(string path)
    {
        try
        {
            ViewDocument document = ViewDocument.Load(path);
            _project = IrisProject.OfView(path) ?? _project;

            if (_project != null)
                Remember(_project);

            Reset(document, path);
            Status(L.F(Strings.StatusOpened, path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Reset(NewDocument(), null);
            Status(L.F(Strings.StatusOpenFailed, path, exception.Message), true);
        }
    }

    private void Reset(ViewDocument document, string? path)
    {
        _document = document;
        _path = path;
        _welcome.IsVisible = false;
        _selected = document.Root;
        _dirty = false;
        _lastChangeKey = null;
        _undo.Clear();
        _redo.Clear();

        RebuildTree();
        BuildInspector();
        RefreshOutput();
        RefreshProjectViews();
    }

    // A new view of a project goes to the folder of its namespace without asking, unless that file already exists.
    private async Task<bool> SaveAsync()
    {
        string? path = _path;

        if (path == null && _project?.PathFor(_document) is { } target && !File.Exists(target))
            path = target;

        if (path == null)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.DialogSaveTitle,
                SuggestedFileName = _document.ClassName + ViewDocument.Extension,
                SuggestedStartLocation = _project == null ? null : await StorageProvider.TryGetFolderFromPathAsync(_project.Root),
                FileTypeChoices = [ViewFileType],
            });

            path = file?.TryGetLocalPath();
            if (path == null)
                return false;

            if (!path.EndsWith(ViewDocument.Extension, StringComparison.OrdinalIgnoreCase))
                path = (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? path[..^".json".Length] : path) + ViewDocument.Extension;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            _document.Save(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status(L.F(Strings.StatusSaveFailed, path, exception.Message), true);
            return false;
        }

        _path = path;
        _dirty = false;
        _project = IrisProject.OfView(path) ?? _project;
        RefreshOutput();
        RefreshProjectViews();
        Status(L.F(Strings.StatusSaved, path));
        return true;
    }

    private async Task ExportAsync()
    {
        List<string> errors = CodeGenerator.Validate(_document);
        if (errors.Count > 0)
        {
            await AskAsync($"{Strings.TextFixBeforeExport}\n\n- {string.Join("\n- ", errors)}", Strings.DialogOk);
            return;
        }

        if (!await SaveAsync())
            return;

        string directory = Path.GetDirectoryName(_path)!;

        try
        {
            List<string> written = CodeGenerator.Export(_document, directory);
            Status(L.F(Strings.StatusExported, string.Join(", ", written.Select(Path.GetFileName)), directory));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status(L.F(Strings.StatusExportFailed, directory, exception.Message), true);
        }
    }

    // Convert to % on the whole view, then Save and Export, for the --to-percent option. The console gets what the
    // status bar would show.
    internal bool ConvertViewToPercent()
    {
        _closeConfirmed = true;

        if (_path == null)
        {
            Console.Error.WriteLine($"error: {_statusMessage}");
            return false;
        }

        Select(_document.Root);
        UpdateLayout();
        ConvertToPercent();
        Console.WriteLine(_statusMessage);

        if (!_dirty)
            return true;

        List<string> errors = CodeGenerator.Validate(_document);
        foreach (string error in errors)
            Console.Error.WriteLine($"error: {error}");

        if (errors.Count > 0)
            return false;

        try
        {
            _document.Save(_path);

            foreach (string file in CodeGenerator.Export(_document, Path.GetDirectoryName(Path.GetFullPath(_path))!))
                Console.WriteLine(L.F(Strings.FormatWrote, file));

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return false;
        }
    }

    private async Task ExportAllAsync()
    {
        if (_project == null)
        {
            Status(Strings.StatusNoProjectOpen, true);
            return;
        }

        if (_dirty && !await SaveAsync())
            return;

        IrisProject project = _project;
        List<string> problems = [];
        List<string> written;

        try
        {
            written = project.ExportAll(problems);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status(L.F(Strings.StatusExportFailed, project.Root, exception.Message), true);
            return;
        }

        Status(L.F(Strings.StatusExportedAll, written.Count(file => file.EndsWith(".g.cs", StringComparison.Ordinal)), project.Name), problems.Count > 0);

        if (problems.Count > 0)
            await AskAsync($"{Strings.TextExportAllProblems}\n\n- {string.Join("\n- ", problems)}", Strings.DialogOk);
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!_dirty)
            return true;

        string answer = await AskAsync(L.F(Strings.FormatSaveChanges, _path == null ? Strings.TextThisView : Path.GetFileName(_path)), Strings.DialogSave, Strings.DialogDontSave, Strings.DialogCancel);

        if (answer == Strings.DialogSave)
            return await SaveAsync();

        return answer == Strings.DialogDontSave;
    }

    // The last button is the answer when the dialog is closed.
    private async Task<string> AskAsync(string message, params string[] buttons)
    {
        string answer = buttons[^1];
        Window dialog = new()
        {
            Title = "Iris Editor",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (string label in buttons)
        {
            Button button = new() { Content = label };
            button.Click += (_, _) =>
            {
                answer = label;
                dialog.Close();
            };

            actions.Children.Add(button);
        }

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children = { new TextBlock { Text = message, MaxWidth = 460, TextWrapping = TextWrapping.Wrap }, actions },
        };

        await dialog.ShowDialog(this);
        return answer;
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_dirty)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (await ConfirmDiscardAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }
}
