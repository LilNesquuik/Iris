using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Iris.Editor;

/// <summary>
/// The editor window: element tree on the left, live preview or generated code in the middle, inspector on the
/// right; field hints are tooltips. Every edit goes through <see cref="Change"/>, which records the undo step and refreshes the views.
/// </summary>
internal sealed partial class MainWindow : Window
{
    // DisplayKit's panel, read from the game files ("DisplayKit Panel Settings" in resources.assets): Constant Physical
    // Size, 96 reference DPI, scale 1. The UI scale is the screen DPI over the reference, which on Windows is the
    // display scaling (150% is 144 DPI), whatever the resolution. Change here if the game ships other panel settings.
    private const double ReferenceDpi = 96;

    // Windows display scalings, in percent. 100% is 96 DPI.
    private static readonly int[] Scalings = [100, 125, 150, 175, 200];

    private static FilePickerFileType ViewFileType => new(Strings.FileTypeView) { Patterns = ["*.iris.json"] };
    private static readonly IBrush ErrorBrush = Brush("#F07178");
    private static readonly IBrush MutedBrush = Brush("#9AA4AE");
    private static readonly IBrush AccentBrush = Brush("#4FA3FF");
    private static readonly IBrush PanelBrush = Brush("#1E2227");
    private static readonly IBrush DividerBrush = Brush("#2B3038");
    private static readonly IBrush IconBrush = Brush("#8A939E");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, monospace");
    private const double LabelWidth = 112;

    // 16 x 16 stroke icons.
    private const string ScreenIcon = "M2,3 H14 V11.5 H2 Z M6,14 H10";
    private const string BoxIcon = "M2.5,2.5 H13.5 V13.5 H2.5 Z";
    private const string TextIcon = "M3.5,3.5 H12.5 M8,3.5 V12.5";
    private const string UndoIcon = "M6,3.5 L3,6.5 L6,9.5 M3,6.5 H9.5 A3.5,3.5 0 0 1 9.5,13.5 H7";
    private const string RedoIcon = "M10,3.5 L13,6.5 L10,9.5 M13,6.5 H6.5 A3.5,3.5 0 0 0 6.5,13.5 H9";
    private const string ChevronDownIcon = "M4,6 L8,10 L12,6";
    private const string ChevronRightIcon = "M6,4 L10,8 L6,12";
    private const string HelpIcon = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 Z M6.4,6.3 A1.6,1.6 0 1 1 8.7,7.7 C8.2,8 8,8.3 8,8.8 V9.1 M8,11.2 V11.3";

    // In-game screenshots, each with and without the vanilla HUD (Backdrops/<file>.jpg and <file>-hud.jpg), named by
    // resource key. An empty file is no backdrop.
    private static readonly (string LabelKey, string File)[] Backdrops =
    [
        (nameof(Strings.BackdropOffice), "office"),
        (nameof(Strings.BackdropSurface), "surface"),
        (nameof(Strings.BackdropHall), "hall"),
        (nameof(Strings.BackdropMachinery), "machinery"),
        (nameof(Strings.BackdropCorridor), "corridor"),
        (nameof(Strings.BackdropNone), ""),
    ];

    private static readonly (string Label, int Width, int Height)[] Resolutions =
    [
        ("1920 x 1080", 1920, 1080),
        ("2560 x 1440", 2560, 1440),
        ("1280 x 720", 1280, 720),
        ("2560 x 1080 (ultrawide)", 2560, 1080),
        ("1280 x 1024 (5:4)", 1280, 1024),
    ];

    private readonly TreeView _tree = new();
    private readonly ListBox _views = new() { MaxHeight = 240, Background = Brushes.Transparent };
    private readonly TextBlock _viewsHeading = Heading("");
    private readonly Border _projectPanel = new() { IsVisible = false, BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 0, 0, 1) };
    private readonly StackPanel _inspector = new() { Margin = new Thickness(0, 0, 0, 16) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _scale = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush, Margin = new Thickness(16, 0, 0, 0) };
    private readonly TextBox _code = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = MonoFont, FontSize = 13, IsVisible = false };
    // Transparent background: the whole surface receives the pointer, the element under it is found by geometry.
    private readonly Grid _surface = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Image _photo = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly Dictionary<string, Bitmap> _photos = [];
    private readonly Canvas _overlay = new();
    private readonly Border _selection = new() { BorderBrush = AccentBrush, BorderThickness = new Thickness(4), IsHitTestVisible = false };
    private readonly TextBlock _emptyHint = new()
    {
        Text = Strings.TextEmptyScreen,
        FontSize = 40,
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Brush("#B3FFFFFF"),
        IsHitTestVisible = false,
    };

    private readonly Stack<(string Json, int[] Path)> _undo = new();
    private readonly Stack<(string Json, int[] Path)> _redo = new();

    private ViewDocument _document = new();
    private ViewNode _selected;
    private NodeView? _rootView;
    private string? _path;
    // The project of the current view, or the last one opened when the view is outside any project.
    private IrisProject? _project;
    private string _message = Strings.StatusReady;
    private bool _messageIsError;
    private bool _dirty;
    private bool _syncing;
    private bool _closeConfirmed;
    private bool _showAdvanced;
    private string? _lastChangeKey;
    private DateTime _lastChangeTime;
    // Layout size of the previewed screen, in UI Toolkit units after the panel scale (see LayoutSize).
    private int _width = 1920;
    private int _height = 1080;

    public MainWindow(string? path)
    {
        Width = 1480;
        Height = 900;
        MinWidth = 1100;
        MinHeight = 640;
        Background = Brush("#16191D");
        _selected = _document.Root;
        _overlay.Children.Add(_selection);
        _surface.Children.Add(_photo);
        _surface.Children.Add(_overlay);
        _surface.Children.Add(_emptyHint);
        InitializeMouse();

        Grid layout = new()
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            ColumnDefinitions = new ColumnDefinitions("260,*,340"),
        };

        Grid status = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_scale, 1);
        status.Children.Add(_status);
        status.Children.Add(_scale);

        Control toolbar = BuildToolbar();
        Control left = BuildLeftPanel();
        Control center = BuildCenter();
        Control right = BuildRightPanel();
        Place(layout, toolbar, 0, 0, 3);
        Place(layout, left, 1, 0);
        Place(layout, center, 1, 1);
        Place(layout, right, 1, 2);
        Place(layout, BuildWelcome(), 1, 0, 3);
        Place(layout, new Border { Padding = new Thickness(14, 5), Background = PanelBrush, BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 1, 0, 0), Child = status }, 2, 0, 3);

        _tutorialSteps =
        [
            (Strings.TutorialWelcomeTitle, Strings.TutorialWelcomeText, _helpButton),
            (Strings.TutorialToolbarTitle, Strings.TutorialToolbarText, toolbar),
            (Strings.TutorialTreeTitle, Strings.TutorialTreeText, left),
            (Strings.TutorialPreviewTitle, Strings.TutorialPreviewText, center),
            (Strings.TutorialInspectorTitle, Strings.TutorialInspectorText, right),
            (Strings.TutorialExportTitle, Strings.TutorialExportText, _exportButton),
        ];

        Content = new Panel { Children = { layout, BuildTutorial() } };

        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        _surface.LayoutUpdated += (_, _) => UpdateSelectionOverlay();

        RefreshRecent();

        if (path != null && Directory.Exists(path))
        {
            Reset(new ViewDocument(), null);
            OpenProject(path);
        }
        else if (path != null)
        {
            Load(path);
        }
        else
        {
            Reset(new ViewDocument(), null);
            _welcome.IsVisible = L.RecentProjects.Count > 0;
        }
    }

    // Same work in a new window: the whole interface is rebuilt in the new language.
    private MainWindow(MainWindow previous) : this(path: null)
    {
        _document = previous._document;
        _path = previous._path;
        _project = previous._project;
        _dirty = previous._dirty;
        _selected = _document.NodeAt(previous._document.PathOf(previous._selected)) ?? _document.Root;

        foreach ((string Json, int[] Path) step in previous._undo.Reverse())
            _undo.Push(step);

        foreach ((string Json, int[] Path) step in previous._redo.Reverse())
            _redo.Push(step);

        _tutorialStep = previous._tutorialStep;
        _welcome.IsVisible = previous._welcome.IsVisible;
        Position = previous.Position;
        Width = previous.Width;
        Height = previous.Height;
        WindowState = previous.WindowState;
        _showAdvanced = previous._showAdvanced;

        RebuildTree();
        BuildInspector();
        RefreshViews();
        RefreshProjectViews();
    }

    private void SwitchLanguage(Language language)
    {
        if (language == L.Current)
            return;

        L.Current = language;
        L.Save();

        MainWindow next = new(this);
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = next;

        next.Show();
        _closeConfirmed = true;
        Close();
    }

    // --- Layout of the window ---

    private Border BuildToolbar()
    {
        // Element actions (duplicate, delete, reorder, nest, convert) live in the context menu, the shortcuts and
        // the tree's drag and drop: the bar keeps only what has no other entry point.
        DropDownButton file = new()
        {
            Content = Strings.ToolFile,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Flyout = new MenuFlyout
            {
                Items =
                {
                    MenuEntry(Strings.ToolNew, "Ctrl+N", () => _ = NewAsync()),
                    MenuEntry(Strings.ToolOpen, "Ctrl+O", () => _ = OpenAsync()),
                    MenuEntry(Strings.ToolOpenProject, "Ctrl+Shift+O", () => _ = OpenProjectAsync()),
                    _recentMenu,
                    MenuEntry(Strings.DialogSave, "Ctrl+S", () => _ = SaveAsync()),
                    new Separator(),
                    MenuEntry(Strings.ToolExportAll, "Ctrl+Shift+E", () => _ = ExportAllAsync()),
                },
            },
        };

        MenuItem language = new() { Header = Strings.MenuLanguage };
        for (int i = 0; i < L.Names.Length; i++)
        {
            Language value = (Language)i;
            MenuItem item = new() { Header = L.Names[i], ToggleType = MenuItemToggleType.Radio, IsChecked = value == L.Current };
            item.Click += (_, _) => SwitchLanguage(value);
            language.Items.Add(item);
        }

        Button help = ToolButton(StrokeIcon(HelpIcon), null, Strings.ToolHelp);
        help.Flyout = new MenuFlyout { Items = { MenuEntry(Strings.ToolTutorial, null, () => ShowTutorial(0)), language } };
        _helpButton = help;

        Button export = new() { Content = Strings.ToolExport, Classes = { "accent" }, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(export, $"{Strings.ToolExport} (Ctrl+E)");
        export.Click += (_, _) => _ = ExportAsync();
        _exportButton = export;

        StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        left.Children.Add(file);
        left.Children.Add(ToolSeparator());
        left.Children.Add(ToolButton(Strings.ToolAddBox, () => AddNode(NodeKind.Box), $"{Strings.ToolAddBox} (Ctrl+B)"));
        left.Children.Add(ToolButton(Strings.ToolAddText, () => AddNode(NodeKind.Text), $"{Strings.ToolAddText} (Ctrl+T)"));
        left.Children.Add(ToolSeparator());
        left.Children.Add(ToolButton(StrokeIcon(UndoIcon), Undo, $"{Strings.ToolUndo} (Ctrl+Z)"));
        left.Children.Add(ToolButton(StrokeIcon(RedoIcon), Redo, $"{Strings.ToolRedo} (Ctrl+Y)"));

        StackPanel right = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        right.Children.Add(export);
        right.Children.Add(help);

        DockPanel bar = new() { Margin = new Thickness(8, 6) };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(left);

        return new Border { Background = PanelBrush, BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    private Border BuildLeftPanel()
    {
        _tree.ItemTemplate = new FuncTreeDataTemplate<ViewNode>((node, _) => TreeLabel(node), node => node.Children);
        _tree.Styles.Add(new Style(selector => selector.OfType<TreeViewItem>())
        {
            Setters = { new Setter(TreeViewItem.IsExpandedProperty, true) },
        });

        _tree.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _tree.SelectedItem is ViewNode node)
                Select(node);
        };

        // A tint of the accent marks the selection, so the accent itself stays for actions.
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            _tree.Resources[$"TreeViewItemBackgroundSelected{state}"] = Brush("#2A4562");
            _tree.Resources[$"TreeViewItemForegroundSelected{state}"] = Brushes.White;
        }

        TextBlock heading = Heading(Strings.HeadingElements);
        heading.Margin = new Thickness(16, 14, 16, 6);

        _views.ItemTemplate = new FuncDataTemplate<string>((path, _) =>
        {
            // The template is also invoked with null when a container is recycled.
            string file = Path.GetFileName(path) ?? "";
            TextBlock name = new() { Text = file.EndsWith(".iris.json", StringComparison.OrdinalIgnoreCase) ? file[..^".iris.json".Length] : file, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(name, _project == null ? path : Path.GetRelativePath(_project.Root, path));
            return name;
        });

        _views.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _views.SelectedItem is string view)
                _ = OpenViewAsync(view);
        };

        _views.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brush("#2A4562")), new Setter(ContentPresenter.ForegroundProperty, Brushes.White) },
        });

        _viewsHeading.Margin = new Thickness(16, 14, 16, 6);
        _viewsHeading.TextTrimming = TextTrimming.CharacterEllipsis;
        _projectPanel.Child = new StackPanel { Margin = new Thickness(0, 0, 0, 6), Children = { _viewsHeading, _views } };

        DockPanel panel = new() { Background = PanelBrush };
        DockPanel.SetDock(_projectPanel, Dock.Top);
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(_projectPanel);
        panel.Children.Add(heading);
        panel.Children.Add(_tree);
        return new Border { BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 0, 1, 0), Child = panel };
    }

    private DockPanel BuildCenter()
    {
        ComboBox resolution = new() { ItemsSource = Resolutions.Select(r => r.Label).ToArray(), SelectedIndex = 0 };
        ComboBox scaling = new() { ItemsSource = Scalings.Select(s => $"{s}%").ToArray(), SelectedIndex = 0 };

        void ShowScale()
        {
            (_, int screenWidth, int screenHeight) = Resolutions[Math.Max(0, resolution.SelectedIndex)];
            (_width, _height, double factor) = LayoutSize(screenWidth, screenHeight, Scalings[Math.Max(0, scaling.SelectedIndex)] * ReferenceDpi / 100);
            _scale.Text = L.F(Strings.FormatUiScale, factor, _width, _height);
        }

        resolution.SelectionChanged += (_, _) =>
        {
            ShowScale();
            RefreshPreview();
        };
        scaling.SelectionChanged += (_, _) =>
        {
            ShowScale();
            RefreshPreview();
        };
        ShowScale();

        ComboBox backdrop = new() { ItemsSource = Backdrops.Select(b => L.Get(b.LabelKey)).ToArray(), SelectedIndex = 0 };
        CheckBox hud = new() { Content = Strings.TextGameHud, IsChecked = true };
        backdrop.SelectionChanged += (_, _) => ShowBackdrop(Backdrops[Math.Max(0, backdrop.SelectedIndex)].File, hud);
        hud.IsCheckedChanged += (_, _) => ShowBackdrop(Backdrops[Math.Max(0, backdrop.SelectedIndex)].File, hud);
        ShowBackdrop(Backdrops[0].File, hud);

        CheckBox snap = new() { Content = Strings.TextSnap, IsChecked = true };
        snap.IsCheckedChanged += (_, _) => _snapEnabled = snap.IsChecked == true;

        CheckBox guides = new() { Content = Strings.TextGuides, IsChecked = false };
        guides.IsCheckedChanged += (_, _) => _grid.IsVisible = guides.IsChecked == true;

        // Wraps to a second line when the window is too narrow for every option.
        WrapPanel options = new() { ItemSpacing = 14, LineSpacing = 6, ItemsAlignment = WrapPanelItemsAlignment.End, VerticalAlignment = VerticalAlignment.Center };
        options.Children.Add(Labeled(Strings.TextResolution, resolution));
        options.Children.Add(Labeled(Strings.TextScaling, scaling));
        options.Children.Add(Labeled(Strings.TextBackdrop, backdrop));
        options.Children.Add(hud);
        options.Children.Add(snap);
        options.Children.Add(guides);

        Border preview = new()
        {
            Background = Brush("#111316"),
            Child = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(20), Child = _surface },
        };

        _code.Background = Brush("#111316");
        _code.BorderThickness = new Thickness(0);
        _code.Padding = new Thickness(16, 12);

        Border mode = Segment([Strings.TextPreview, Strings.TextCode], 0, false, index =>
        {
            bool code = index == 1;
            preview.IsVisible = !code;
            _code.IsVisible = code;
            options.IsVisible = !code;
        });
        mode.MinWidth = 160;
        mode.VerticalAlignment = VerticalAlignment.Center;

        DockPanel bar = new() { Margin = new Thickness(16, 10) };
        DockPanel.SetDock(mode, Dock.Left);
        bar.Children.Add(mode);
        options.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(options);

        DockPanel center = new();
        DockPanel.SetDock(bar, Dock.Top);
        center.Children.Add(bar);
        center.Children.Add(new Panel { Children = { preview, _code } });
        return center;
    }

    private Border BuildRightPanel()
    {
        return new Border
        {
            Background = PanelBrush,
            BorderBrush = DividerBrush,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new ScrollViewer { Content = _inspector },
        };
    }

    // --- Refresh ---

    private enum Refresh
    {
        Views = 0,
        Tree = 1,
        All = 2,
    }

    private void RefreshViews()
    {
        RefreshPreview();
        _code.Text = CodeText();
        RefreshStatus();
        Title = $"Iris Editor - {(_project == null ? "" : $"{_project.Name} - ")}{(_path == null ? Strings.Untitled : Path.GetFileName(_path))}{(_dirty ? " *" : "")}";
    }

    // UI Toolkit's Constant Physical Size: the panel scale is the screen DPI over the reference DPI, and layout
    // happens in screen pixels divided by it.
    private static (int Width, int Height, double Scale) LayoutSize(int screenWidth, int screenHeight, double screenDpi)
    {
        double scale = screenDpi / ReferenceDpi;
        return ((int)Math.Round(screenWidth / scale), (int)Math.Round(screenHeight / scale), scale);
    }

    private void ShowBackdrop(string file, CheckBox hud)
    {
        _photo.IsVisible = !string.IsNullOrEmpty(file);
        hud.IsEnabled = _photo.IsVisible;

        if (string.IsNullOrEmpty(file))
            return;

        string name = hud.IsChecked == true ? $"{file}-hud" : file;
        if (!_photos.TryGetValue(name, out Bitmap? bitmap))
        {
            bitmap = new Bitmap(AssetLoader.Open(new Uri($"avares://iris-editor/Backdrops/{name}.jpg")));
            _photos[name] = bitmap;
        }

        _photo.Source = bitmap;
    }

    private void RefreshPreview()
    {
        _surface.Width = _width;
        _surface.Height = _height;

        // Only the view is rebuilt: the overlay keeps the pointer capture of a drag in progress.
        if (_rootView != null)
            _surface.Children.Remove(_rootView);

        _rootView = new NodeView(_document.Root) { FixedWidth = _width, FixedHeight = _height };
        _surface.Children.Insert(_surface.Children.IndexOf(_photo) + 1, _rootView);
        _emptyHint.IsVisible = _document.Root.Children.Count == 0;
    }

    private void RebuildTree()
    {
        _labels.Clear();
        _syncing = true;
        _tree.ItemsSource = new[] { _document.Root };
        _tree.SelectedItem = _selected;
        _syncing = false;
    }

    private string CodeText()
    {
        string code = CodeGenerator.Generate(_document);
        List<string> errors = CodeGenerator.Validate(_document);

        if (errors.Count == 0)
            return code;

        return $"// {Strings.TextFixBeforeExport}\n// - {string.Join("\n// - ", errors)}\n\n{code}";
    }

    private void RefreshStatus()
    {
        List<string> errors = CodeGenerator.Validate(_document);

        if (errors.Count > 0)
        {
            _status.Text = errors.Count == 1 ? errors[0] : L.F(Strings.FormatMoreProblems, errors[0], errors.Count - 1);
            _status.Foreground = ErrorBrush;
            return;
        }

        _status.Text = _message;
        _status.Foreground = _messageIsError ? ErrorBrush : MutedBrush;
    }

    private void Status(string message, bool isError = false)
    {
        _message = message;
        _messageIsError = isError;
        RefreshStatus();
    }

    // --- Editing ---

    // A null key always starts a new undo step; typing in the same field within a second is one step.
    private void Change(string? key, Action mutate, Refresh refresh = Refresh.Views)
    {
        DateTime now = DateTime.UtcNow;
        if (key == null || key != _lastChangeKey || now - _lastChangeTime > TimeSpan.FromSeconds(1))
        {
            _undo.Push(Snapshot());
            _redo.Clear();
        }

        _lastChangeKey = key;
        _lastChangeTime = now;

        mutate();
        _dirty = true;

        if (refresh != Refresh.Views)
            RebuildTree();

        if (refresh == Refresh.All)
            BuildInspector();

        RefreshViews();
    }

    private void Select(ViewNode node)
    {
        _selected = node;

        _syncing = true;
        _tree.SelectedItem = node;
        _syncing = false;

        BuildInspector();
        UpdateSelectionOverlay();
    }

    private void AddNode(NodeKind kind)
    {
        ViewNode parent = _selected.Kind == NodeKind.Text ? _document.Root.FindParent(_selected)! : _selected;
        int index = _selected.Kind == NodeKind.Text ? parent.Children.IndexOf(_selected) + 1 : parent.Children.Count;

        // Visible defaults, so the new element shows up right away, relative to the parent when it has a set size.
        bool definiteWidth = HasDefiniteSize(parent, "Position.Left", "Position.Right", "Size.Width");
        bool definiteHeight = HasDefiniteSize(parent, "Position.Top", "Position.Bottom", "Size.Height");
        double parentWidth = _rootView?.Find(parent)?.ContentRect.Width ?? _width;
        double parentHeight = _rootView?.Find(parent)?.ContentRect.Height ?? _height;
        string padding = definiteWidth ? Percent(12, parentWidth, false) : "12";

        ViewNode node = kind == NodeKind.Text
            ? new ViewNode
            {
                Kind = NodeKind.Text,
                Name = UniqueName("text"),
                Text = Strings.TextNewText,
                Styles = { ["Text.FontSize"] = "18", ["Text.Color"] = "#FFF2F2F2" },
            }
            : new ViewNode
            {
                Name = UniqueName("box"),
                Styles =
                {
                    ["Size.Width"] = definiteWidth ? Percent(240, parentWidth, false) : "240",
                    ["Size.Height"] = definiteHeight ? Percent(80, parentHeight, false) : "80",
                    ["Background.Color"] = "#BF0D0D14",
                    ["Border.Radius"] = "8",
                    ["Spacing.PaddingTop"] = padding,
                    ["Spacing.PaddingRight"] = padding,
                    ["Spacing.PaddingBottom"] = padding,
                    ["Spacing.PaddingLeft"] = padding,
                },
            };

        Change(null, () =>
        {
            parent.Children.Insert(index, node);
            _selected = node;
        }, Refresh.All);

        Status(L.F(Strings.StatusAdded, node.Name, CodeGenerator.DisplayName(parent)));
    }

    private void Delete()
    {
        if (_document.Root.FindParent(_selected) is not { } parent)
        {
            Status(Strings.StatusScreenNotDeletable, true);
            return;
        }

        ViewNode node = _selected;
        int index = parent.Children.IndexOf(node);

        Change(null, () =>
        {
            parent.Children.Remove(node);
            _selected = parent.Children.Count > 0 ? parent.Children[Math.Min(index, parent.Children.Count - 1)] : parent;
        }, Refresh.All);

        Status(L.F(Strings.StatusDeleted, CodeGenerator.DisplayName(node)));
    }

    private void Duplicate()
    {
        if (_document.Root.FindParent(_selected) is not { } parent)
        {
            Status(Strings.StatusScreenNotDuplicable, true);
            return;
        }

        ViewNode copy = ViewDocument.Clone(_selected);
        int index = parent.Children.IndexOf(_selected) + 1;

        Change(null, () =>
        {
            // Unique names keep exposed fields from clashing.
            foreach (ViewNode node in copy.Descendants().Prepend(copy))
            {
                if (!string.IsNullOrWhiteSpace(node.Name))
                    node.Name = UniqueName(node.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'));
            }

            parent.Children.Insert(index, copy);
            _selected = copy;
        }, Refresh.All);

        Status(L.F(Strings.StatusDuplicated, copy.Name));
    }

    private void Move(int delta)
    {
        if (_document.Root.FindParent(_selected) is not { } parent)
            return;

        ViewNode node = _selected;
        int index = parent.Children.IndexOf(node);
        int target = index + delta;

        if (target < 0 || target >= parent.Children.Count)
        {
            Status(delta < 0 ? Strings.StatusAlreadyFirst : Strings.StatusAlreadyLast);
            return;
        }

        Change(null, () =>
        {
            parent.Children.RemoveAt(index);
            parent.Children.Insert(target, node);
        }, Refresh.All);
    }

    private void Indent()
    {
        if (_document.Root.FindParent(_selected) is not { } parent)
            return;

        ViewNode node = _selected;
        int index = parent.Children.IndexOf(node);

        if (index == 0 || parent.Children[index - 1].Kind == NodeKind.Text)
        {
            Status(Strings.StatusIndentNeedsBox, true);
            return;
        }

        ViewNode box = parent.Children[index - 1];
        Change(null, () =>
        {
            parent.Children.RemoveAt(index);
            box.Children.Add(node);
        }, Refresh.All);

        Status(L.F(Strings.StatusIndented, CodeGenerator.DisplayName(node), CodeGenerator.DisplayName(box)));
    }

    private void Outdent()
    {
        if (_document.Root.FindParent(_selected) is not { } parent || _document.Root.FindParent(parent) is not { } grandparent)
        {
            Status(Strings.StatusAlreadyOnScreen);
            return;
        }

        ViewNode node = _selected;
        Change(null, () =>
        {
            parent.Children.Remove(node);
            grandparent.Children.Insert(grandparent.Children.IndexOf(parent) + 1, node);
        }, Refresh.All);

        Status(L.F(Strings.StatusOutdented, CodeGenerator.DisplayName(node), CodeGenerator.DisplayName(parent)));
    }

    private string UniqueName(string name)
    {
        if (name.Length == 0)
            name = "box";

        HashSet<string> names = [.. _document.Root.Descendants().Select(node => node.Name)];
        string unique = name;

        for (int i = 2; names.Contains(unique); i++)
            unique = name + i;

        return unique;
    }

    // --- Undo ---

    private (string Json, int[] Path) Snapshot()
    {
        return (_document.ToJson(), _document.PathOf(_selected));
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            Status(Strings.StatusNothingToUndo);
            return;
        }

        _redo.Push(Snapshot());
        Restore(_undo.Pop());
        Status(Strings.StatusUndone);
    }

    private void Redo()
    {
        if (_redo.Count == 0)
        {
            Status(Strings.StatusNothingToRedo);
            return;
        }

        _undo.Push(Snapshot());
        Restore(_redo.Pop());
        Status(Strings.StatusRedone);
    }

    private void Restore((string Json, int[] Path) snapshot)
    {
        _document = ViewDocument.Parse(snapshot.Json);
        _selected = _document.NodeAt(snapshot.Path) ?? _document.Root;
        _lastChangeKey = null;
        _dirty = true;
        RebuildTree();
        BuildInspector();
        RefreshViews();
    }

    // --- Inspector ---

    private void BuildInspector()
    {
        ViewNode node = _selected;
        _inspector.Children.Clear();
        _contentBox = null;

        StackPanel header = new() { Spacing = 4, Margin = new Thickness(16, 16, 16, 12) };
        header.Children.Add(new TextBlock
        {
            Text = node.Kind == NodeKind.Screen ? Strings.NameScreen : CodeGenerator.DisplayName(node),
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        header.Children.Add(Muted(KindDescription(node)));
        _inspector.Children.Add(header);

        if (node.Kind == NodeKind.Screen)
        {
            StackPanel code = new() { Spacing = 8 };
            code.Children.Add(Row(Strings.FieldClass, Strings.FieldClassTip, TextField(_document.ClassName, "", "class", text => _document.ClassName = text)));
            code.Children.Add(Row(Strings.FieldNamespace, Strings.FieldNamespaceTip, TextField(_document.Namespace, "", "namespace", text => _document.Namespace = text)));
            _inspector.Children.Add(Section("Code", code));
        }
        else
        {
            StackPanel element = new() { Spacing = 8 };

            string nameKey = $"name@{node.GetHashCode()}";
            element.Children.Add(Row(Strings.FieldName, Strings.FieldNameTip, TextField(node.Name, node.Kind == NodeKind.Text ? "text" : "box", nameKey, text => node.Name = text, Refresh.Tree)));

            if (node.Kind == NodeKind.Text)
            {
                TextBox content = Field(node.Text ?? "", Strings.TextContentPlaceholder);
                _contentBox = content;
                content.AcceptsReturn = true;
                content.TextWrapping = TextWrapping.Wrap;
                content.MinHeight = 64;
                content.TextChanged += (_, _) =>
                {
                    string text = content.Text ?? "";
                    if (text != (node.Text ?? ""))
                        Change($"text@{node.GetHashCode()}", () => node.Text = text, Refresh.Tree);
                };
                element.Children.Add(Row(Strings.FieldContent, Strings.FieldContentTip, content));
            }

            CheckBox bound = new() { IsChecked = node.IsBound, Content = Strings.TextExposeAsField, Margin = new Thickness(LabelWidth + 8, 0, 0, 0) };
            ToolTip.SetTip(bound, Strings.FieldCodeTip);
            bound.IsCheckedChanged += (_, _) =>
            {
                if (bound.IsChecked == true != node.IsBound)
                    Change(null, () => node.IsBound = bound.IsChecked == true, Refresh.Tree);
            };
            element.Children.Add(bound);

            _inspector.Children.Add(Section(null, element));
        }

        Targets target = StyleCatalog.TargetOf(node.Kind);
        List<StyleProperty> advanced = [];

        foreach (IGrouping<string, StyleProperty> section in StyleCatalog.All.Where(p => p.Targets.HasFlag(target)).GroupBy(p => p.Section))
        {
            StackPanel rows = new() { Spacing = 8 };
            advanced.AddRange(section.Where(p => p.Advanced));
            StyleProperty[] common = [.. section.Where(p => !p.Advanced)];

            switch (section.Key)
            {
                case "Placement":
                {
                    // Switching goes through ToggleAbsolute, which keeps the element where it is on screen.
                    bool free = node.Styles.GetValueOrDefault("Position.Position") == "Absolute";
                    rows.Children.Add(Segment([Strings.PlacementLayout, Strings.PlacementFree], free ? 1 : 0, false, index =>
                    {
                        if (index == 1 != free)
                            Dispatcher.UIThread.Post(ToggleAbsolute);
                    }));

                    if (free)
                        rows.Children.Add(Sides(node, ["Position.Top", "Position.Right", "Position.Bottom", "Position.Left"]));

                    break;
                }
                case "Size" or "Margin" or "Padding":
                    rows.Children.Add(Sides(node, [.. common.Select(p => p.Member)]));
                    break;
                case "Border":
                    foreach (StyleProperty property in common.Where(p => !StyleCatalog.BorderSides.Contains(p.Member) && !StyleCatalog.BorderCorners.Contains(p.Member)))
                        rows.Children.Add(StyleRow(node, property));

                    rows.Children.Add(Sides(node, StyleCatalog.BorderSides));
                    rows.Children.Add(Sides(node, StyleCatalog.BorderCorners));
                    break;
                default:
                    foreach (StyleProperty property in common)
                        rows.Children.Add(StyleRow(node, property));

                    break;
            }

            if (rows.Children.Count > 0)
                _inspector.Children.Add(Section(section.Key, rows));
        }

        if (advanced.Count == 0)
            return;

        StackPanel more = new() { Spacing = 8, Margin = new Thickness(0, 4, 0, 0), IsVisible = _showAdvanced };
        foreach (StyleProperty property in advanced)
            more.Children.Add(StyleRow(node, property));

        // The count tells that something is set in there while it is folded.
        int set = advanced.Count(p => node.Styles.ContainsKey(p.Member));
        Avalonia.Controls.Shapes.Path chevron = StrokeIcon(_showAdvanced ? ChevronDownIcon : ChevronRightIcon, MutedBrush);
        TextBlock title = Heading(set > 0 ? $"{Strings.SectionMore} ({set})" : Strings.SectionMore);
        title.VerticalAlignment = VerticalAlignment.Center;

        Button toggle = new()
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { chevron, title } },
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 2),
        };

        toggle.Click += (_, _) =>
        {
            _showAdvanced = !_showAdvanced;
            more.IsVisible = _showAdvanced;
            chevron.Data = Geometry.Parse(_showAdvanced ? ChevronDownIcon : ChevronRightIcon);
        };

        _inspector.Children.Add(new Border
        {
            BorderBrush = DividerBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10),
            Child = new StackPanel { Spacing = 8, Children = { toggle, more } },
        });
    }

    private Grid StyleRow(ViewNode node, StyleProperty property)
    {
        return Row(property.Label, property.Hint, Editor(node, property), property.Kind is StyleKind.Length or StyleKind.Number ? property : null);
    }

    // Values of one group (sides of a margin, width and height) side by side, each labelled above its field.
    private Grid Sides(ViewNode node, string[] members)
    {
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", members.Select(_ => "*"))),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 6,
            RowSpacing = 3,
        };

        for (int i = 0; i < members.Length; i++)
        {
            StyleProperty property = StyleCatalog.Find(members[i])!;
            TextBox box = (TextBox)Editor(node, property);
            TextBlock label = new() { Text = property.Label, FontSize = 11, Foreground = MutedBrush };
            EnableScrub(label, box, property);

            string tip = $"{property.Hint} {Strings.HintScrub}";
            ToolTip.SetTip(label, tip);
            ToolTip.SetTip(box, tip);

            Grid.SetColumn(label, i);
            Grid.SetColumn(box, i);
            Grid.SetRow(box, 1);
            grid.Children.Add(label);
            grid.Children.Add(box);
        }

        return grid;
    }

    private Control Editor(ViewNode node, StyleProperty property)
    {
        string? value = node.Styles.GetValueOrDefault(property.Member);
        string key = $"{property.Member}@{node.GetHashCode()}";

        void Set(string? raw)
        {
            if (raw == value)
                return;

            value = raw;
            Change(key, () =>
            {
                if (raw == null)
                    node.Styles.Remove(property.Member);
                else
                    node.Styles[property.Member] = raw;
            });
        }

        return property.Kind switch
        {
            StyleKind.Choice when property.Member == "Text.Align" => AnchorEditor(property, value, Set),
            StyleKind.Choice when property.Choices!.Length == 2 => Segment([.. property.Choices.Select(StyleCatalog.ChoiceName)], Array.IndexOf(property.Choices, value), true,
                index => Set(index < 0 ? null : property.Choices[index])),
            StyleKind.Choice => ChoiceEditor(property, value, Set),
            StyleKind.Color => ColorEditor(property, value, Set),
            _ => ValueEditor(property, value, (node.Kind == NodeKind.Text ? StyleCatalog.TextDefault(property.Member) : null) ?? property.Placeholder ?? "", Set),
        };
    }

    private TextBox ValueEditor(StyleProperty property, string? value, string placeholder, Action<string?> set)
    {
        TextBox box = Field(value ?? "", placeholder);
        box.TextChanged += (_, _) =>
        {
            string text = box.Text?.Trim() ?? "";

            if (text.Length > 0 && StyleCatalog.ToCode(property, text) == null)
            {
                box.BorderBrush = ErrorBrush;
                Status(L.F(Strings.StatusInvalidValue, property.Label, text, StyleCatalog.Expected(property)), true);
                return;
            }

            box.ClearValue(BorderBrushProperty);
            set(text.Length == 0 ? null : text);
        };

        return box;
    }

    private static ComboBox ChoiceEditor(StyleProperty property, string? value, Action<string?> set)
    {
        string[] choices = property.Choices!;
        ComboBox combo = new()
        {
            ItemsSource = choices.Select(StyleCatalog.ChoiceName).Prepend(Strings.ChoiceUnset).ToArray(),
            SelectedIndex = value == null ? 0 : Array.IndexOf(choices, value) + 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        combo.SelectionChanged += (_, _) => set(combo.SelectedIndex <= 0 ? null : choices[combo.SelectedIndex - 1]);
        return combo;
    }

    private Grid ColorEditor(StyleProperty property, string? value, Action<string?> set)
    {
        bool syncing = false;
        _ = Color.TryParse(value ?? "", out Color color);

        ColorPicker picker = new() { Color = color, IsAlphaEnabled = true };
        TextBox hex = Field(value ?? "", "none");

        picker.ColorChanged += (_, e) =>
        {
            if (syncing)
                return;

            syncing = true;
            hex.Text = StyleCatalog.ToHex(e.NewColor);
            hex.ClearValue(BorderBrushProperty);
            syncing = false;
            set(StyleCatalog.ToHex(e.NewColor));
        };

        hex.TextChanged += (_, _) =>
        {
            if (syncing)
                return;

            string text = hex.Text?.Trim() ?? "";
            if (text.Length == 0)
            {
                hex.ClearValue(BorderBrushProperty);
                set(null);
                return;
            }

            if (!Color.TryParse(text, out Color parsed))
            {
                hex.BorderBrush = ErrorBrush;
                Status(L.F(Strings.StatusNotAColor, property.Label, text, StyleCatalog.Expected(property)), true);
                return;
            }

            hex.ClearValue(BorderBrushProperty);
            syncing = true;
            picker.Color = parsed;
            syncing = false;
            set(StyleCatalog.ToHex(parsed));
        };

        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
        Grid.SetColumn(hex, 1);
        grid.Children.Add(picker);
        grid.Children.Add(hex);
        return grid;
    }

    // A flat block under a thin divider, titled by the Section{title} resource; no title for the element's identity.
    private static Border Section(string? title, Control content)
    {
        StackPanel panel = new() { Spacing = 8 };

        if (title != null)
            panel.Children.Add(Heading(L.Get("Section" + title)));

        panel.Children.Add(content);
        return new Border { BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 12), Child = panel };
    }

    // The hint shows as the row's tooltip.
    private Grid Row(string label, string hint, Control editor, StyleProperty? scrub = null)
    {
        TextBlock text = new() { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap };

        if (scrub != null && editor is TextBox box)
        {
            hint += " " + Strings.HintScrub;
            EnableScrub(text, box, scrub);
        }

        Grid row = new() { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*"), ColumnSpacing = 8, Background = Brushes.Transparent };
        Grid.SetColumn(editor, 1);
        row.Children.Add(text);
        row.Children.Add(editor);
        ToolTip.SetTip(row, hint);
        return row;
    }

    // TextChanged is raised late, also for text set from code: only real edits count.
    private TextBox TextField(string text, string placeholder, string key, Action<string> set, Refresh refresh = Refresh.Views)
    {
        TextBox box = Field(text, placeholder);
        string current = text;

        box.TextChanged += (_, _) =>
        {
            string value = box.Text?.Trim() ?? "";
            if (value == current)
                return;

            current = value;
            Change(key, () => set(value), refresh);
        };

        return box;
    }

    // Toggle buttons side by side, at most one pressed. Pressing the pressed one again unsets it when allowNone.
    private static Border Segment(string[] labels, int selected, bool allowNone, Action<int> pick)
    {
        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions(string.Join(",", labels.Select(_ => "*"))), ColumnSpacing = 2 };
        ToggleButton[] buttons = new ToggleButton[labels.Length];

        for (int i = 0; i < labels.Length; i++)
        {
            buttons[i] = new ToggleButton
            {
                Content = labels[i],
                FontSize = 12,
                MinHeight = 0,
                Padding = new Thickness(8, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };

            Grid.SetColumn(buttons[i], i);
            grid.Children.Add(buttons[i]);
        }

        WireToggles(buttons, selected, allowNone, pick);

        Border segment = new()
        {
            Child = grid,
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = DividerBrush,
            Background = Brush("#16191D"),
        };

        // Quiet pressed state: a raised gray, not the accent fill.
        segment.Resources["ToggleButtonBackground"] = Brushes.Transparent;
        segment.Resources["ToggleButtonBorderBrush"] = Brushes.Transparent;
        segment.Resources["ToggleButtonBackgroundPointerOver"] = Brush("#262A31");
        segment.Resources["ToggleButtonBorderBrushPointerOver"] = Brushes.Transparent;
        segment.Resources["ToggleButtonForeground"] = MutedBrush;
        foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            segment.Resources[$"ToggleButtonBackground{state}"] = Brush("#353B44");
            segment.Resources[$"ToggleButtonBorderBrush{state}"] = Brushes.Transparent;
            segment.Resources[$"ToggleButtonForeground{state}"] = Brushes.White;
        }

        return segment;
    }

    private static void WireToggles(ToggleButton[] buttons, int selected, bool allowNone, Action<int> pick)
    {
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            buttons[i].IsChecked = i == selected;
            buttons[i].Click += (_, _) =>
            {
                bool pressed = buttons[index].IsChecked == true || !allowNone;

                for (int j = 0; j < buttons.Length; j++)
                    buttons[j].IsChecked = pressed && j == index;

                pick(pressed ? index : -1);
            };
        }
    }

    // UI Toolkit's nine text anchors as a 3 x 3 grid, in reading order.
    private static Grid AnchorEditor(StyleProperty property, string? value, Action<string?> set)
    {
        string[] choices = property.Choices!;
        Grid grid = new()
        {
            ColumnDefinitions = new ColumnDefinitions("24,24,24"),
            RowDefinitions = new RowDefinitions("24,24,24"),
            ColumnSpacing = 3,
            RowSpacing = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        ToggleButton[] buttons = new ToggleButton[choices.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            buttons[i] = new ToggleButton
            {
                Width = 24,
                Height = 24,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                Background = Brush("#353B44"),
            };
            ToolTip.SetTip(buttons[i], StyleCatalog.ChoiceName(choices[i]));
            AutomationProperties.SetName(buttons[i], StyleCatalog.ChoiceName(choices[i]));
            Grid.SetColumn(buttons[i], i % 3);
            Grid.SetRow(buttons[i], i / 3);
            grid.Children.Add(buttons[i]);
        }

        WireToggles(buttons, Array.IndexOf(choices, value), true, index => set(index < 0 ? null : choices[index]));
        return grid;
    }

    private static string KindDescription(ViewNode node)
    {
        return node.Kind switch
        {
            NodeKind.Screen => Strings.DescriptionScreen,
            NodeKind.Text => Strings.DescriptionText,
            _ => Strings.DescriptionBox,
        };
    }

    // --- Files ---

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;

        Reset(NewDocument(), null);
        Status(Strings.StatusNewView);
    }

    private ViewDocument NewDocument()
    {
        ViewDocument document = new();

        if (_project != null)
            document.Namespace = _project.Namespace;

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
        if (_path != null && SamePath(path, _path))
            return;

        if (await ConfirmDiscardAsync())
            Load(path);
        else
            RefreshProjectViews();
    }

    // Lists the project's views and selects the current one. Returns the list.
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
        _syncing = true;
        try
        {
            // Replacing an unchanged source recycles the item containers and leaves a stale highlight.
            if (_views.ItemsSource is not List<string> shown || !shown.SequenceEqual(views))
                _views.ItemsSource = views;

            _views.SelectedItem = views.FirstOrDefault(view => _path != null && SamePath(view, _path));
        }
        finally
        {
            _syncing = false;
        }

        return views;
    }

    private static bool SamePath(string a, string b)
    {
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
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
            _project = IrisProject.Find(Path.GetDirectoryName(Path.GetFullPath(path))!) ?? _project;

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
        RefreshViews();
        RefreshProjectViews();
    }

    // A new view of a project goes to its Views folder without asking, unless that file already exists.
    private async Task<bool> SaveAsync()
    {
        string? path = _path;

        if (path == null && _project != null && CodeGenerator.IsClassName(_document.ClassName) && !File.Exists(_project.PathFor(_document.ClassName)))
            path = _project.PathFor(_document.ClassName);

        if (path == null)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.DialogSaveTitle,
                SuggestedFileName = $"{_document.ClassName}.iris.json",
                SuggestedStartLocation = _project == null ? null : await StorageProvider.TryGetFolderFromPathAsync(_project.Root),
                FileTypeChoices = [ViewFileType],
            });

            path = file?.TryGetLocalPath();
            if (path == null)
                return false;

            if (!path.EndsWith(".iris.json", StringComparison.OrdinalIgnoreCase))
                path = (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? path[..^5] : path) + ".iris.json";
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
        _project = IrisProject.Find(Path.GetDirectoryName(Path.GetFullPath(path))!) ?? _project;
        RefreshViews();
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
            Console.Error.WriteLine($"error: {_message}");
            return false;
        }

        Select(_document.Root);
        UpdateLayout();
        ConvertToPercent();
        Console.WriteLine(_message);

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
                Console.WriteLine($"Wrote {file}");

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

    // --- Shortcuts ---

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers == KeyModifiers.Control;
        bool alt = e.KeyModifiers == KeyModifiers.Alt;
        bool ctrlShift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        bool typing = FocusManager.GetFocusedElement() is TextBox;

        if (_tutorial.IsVisible && !typing && TutorialKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        Action? action = e.Key switch
        {
            Key.N when ctrl => () => _ = NewAsync(),
            Key.O when ctrl => () => _ = OpenAsync(),
            Key.S when ctrl => () => _ = SaveAsync(),
            Key.E when ctrl => () => _ = ExportAsync(),
            Key.O when ctrlShift => () => _ = OpenProjectAsync(),
            Key.E when ctrlShift => () => _ = ExportAllAsync(),
            Key.B when ctrl => () => AddNode(NodeKind.Box),
            Key.T when ctrl => () => AddNode(NodeKind.Text),
            Key.D when ctrl => Duplicate,
            Key.Z when ctrl && !typing => Undo,
            Key.Y when ctrl && !typing => Redo,
            Key.Delete when e.KeyModifiers == KeyModifiers.None && !typing => Delete,
            Key.Escape when _drag != null => CancelDrag,
            Key.Up when alt => () => Move(-1),
            Key.Down when alt => () => Move(1),
            Key.Right when alt => Indent,
            Key.Left when alt => Outdent,
            _ => null,
        };

        if (action == null)
            return;

        action();
        e.Handled = true;
    }

    // --- Small builders ---

    private StackPanel TreeLabel(ViewNode node)
    {
        StackPanel label = new() { Orientation = Orientation.Horizontal, Spacing = 8, Background = Brushes.Transparent };
        _labels[node] = label;
        label.ContextRequested += (_, e) =>
        {
            Select(node);
            ShowMenu(label);
            e.Handled = true;
        };

        label.Children.Add(StrokeIcon(node.Kind switch { NodeKind.Screen => ScreenIcon, NodeKind.Text => TextIcon, _ => BoxIcon }, IconBrush));

        string name = node.Kind == NodeKind.Text && string.IsNullOrWhiteSpace(node.Name)
            ? $"\"{Shorten(node.Text ?? "", 24)}\""
            : CodeGenerator.DisplayName(node);

        label.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });

        if (node.IsBound)
        {
            TextBlock field = new() { Text = "{ }", FontFamily = MonoFont, FontSize = 11, Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(field, CodeGenerator.FieldName(node));
            label.Children.Add(field);
        }

        return label;
    }

    // A flat button; the tip doubles as the accessible name of icon-only buttons.
    private static Button ToolButton(object content, Action? action, string? tip = null)
    {
        Button button = new()
        {
            Content = content,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (tip != null)
        {
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, tip);
        }

        if (action != null)
            button.Click += (_, _) => action();

        return button;
    }

    private static Border ToolSeparator()
    {
        return new Border { Width = 1, Margin = new Thickness(6, 8), Background = DividerBrush };
    }

    private static Avalonia.Controls.Shapes.Path StrokeIcon(string data, IBrush? brush = null)
    {
        return new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Stroke = brush ?? Brush("#C9CFD6"),
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private static StackPanel Labeled(string label, Control control)
    {
        TextBlock text = Muted(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { text, control } };
    }

    private static TextBox Field(string text, string placeholder)
    {
        return new TextBox { Text = text, PlaceholderText = placeholder, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    private static TextBlock Heading(string text)
    {
        return new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = MutedBrush };
    }

    private static TextBlock Muted(string text)
    {
        return new TextBlock { Text = text, Foreground = MutedBrush, TextWrapping = TextWrapping.Wrap };
    }

    private static void Place(Grid grid, Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
        grid.Children.Add(control);
    }

    private static string Shorten(string text, int length)
    {
        string line = text.ReplaceLineEndings(" ");
        return line.Length <= length ? line : line[..length] + "...";
    }

    private static SolidColorBrush Brush(string color)
    {
        return new SolidColorBrush(Color.Parse(color));
    }
}
