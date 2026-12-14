using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
/// The editor window: project views and element tree on the left, live preview or generated code in the middle,
/// inspector on the right.
/// </summary>
internal sealed partial class MainWindow : Window
{
    // DisplayKit Panel Settings in the game files: Scale With Screen Size, 1920 x 1080 reference, matching the width.
    private const double ReferenceWidth = 1920;
    private const double LabelWidth = 112;

    private static readonly IBrush WindowBrush = Brush("#16191D");
    private static readonly IBrush PanelBrush = Brush("#1E2227");
    private static readonly IBrush PreviewBrush = Brush("#111316");
    private static readonly IBrush RaisedBrush = Brush("#353B44");
    private static readonly IBrush DividerBrush = Brush("#2B3038");
    private static readonly IBrush SelectionBrush = Brush("#2A4562");
    private static readonly IBrush AccentBrush = Brush("#4FA3FF");
    private static readonly IBrush ErrorBrush = Brush("#F07178");
    private static readonly IBrush MutedBrush = Brush("#9AA4AE");
    private static readonly IBrush IconBrush = Brush("#8A939E");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, monospace");

    private static FilePickerFileType ViewFileType => new(Strings.FileTypeView) { Patterns = [$"*{ViewDocument.Extension}"] };

    // 16 x 16 stroke icons.
    private const string ScreenIcon = "M2,3 H14 V11.5 H2 Z M6,14 H10";
    private const string BoxIcon = "M2.5,2.5 H13.5 V13.5 H2.5 Z";
    private const string TextIcon = "M3.5,3.5 H12.5 M8,3.5 V12.5";
    private const string UndoIcon = "M6,3.5 L3,6.5 L6,9.5 M3,6.5 H9.5 A3.5,3.5 0 0 1 9.5,13.5 H7";
    private const string RedoIcon = "M10,3.5 L13,6.5 L10,9.5 M13,6.5 H6.5 A3.5,3.5 0 0 0 6.5,13.5 H9";
    private const string ChevronDownIcon = "M4,6 L8,10 L12,6";
    private const string ChevronRightIcon = "M6,4 L10,8 L6,12";
    private const string FolderIcon = "M2,4 H6.5 L8,5.5 H14 V12.5 H2 Z";
    private const string HelpIcon = "M8,1.8 A6.2,6.2 0 1 1 7.99,1.8 Z M6.4,6.3 A1.6,1.6 0 1 1 8.7,7.7 C8.2,8 8,8.3 8,8.8 V9.1 M8,11.2 V11.3";

    // Backdrops/<File>.jpg and <File>-hud.jpg, by resource key of their label. An empty file shows the graduated
    // grid. The first one is shown by default.
    private static readonly (string LabelKey, string File)[] Backdrops =
    [
        (nameof(Strings.BackdropGrid), ""),
        (nameof(Strings.BackdropOffice), "office"),
        (nameof(Strings.BackdropSurface), "surface"),
        (nameof(Strings.BackdropHall), "hall"),
        (nameof(Strings.BackdropMachinery), "machinery"),
        (nameof(Strings.BackdropCorridor), "corridor"),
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
    private readonly TreeView _viewTree = new() { MaxHeight = 320, Background = Brushes.Transparent };
    private readonly TextBlock _viewsHeading = Heading("");
    private readonly Border _projectPanel = new() { IsVisible = false, BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 0, 0, 1) };
    private readonly StackPanel _inspector = new() { Margin = new Thickness(0, 0, 0, 16) };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _scale = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = MutedBrush, Margin = new Thickness(16, 0, 0, 0) };
    private readonly TextBox _code = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = MonoFont, FontSize = 13, IsVisible = false };
    // Transparent background: the whole surface is hit-testable, elements are found by geometry.
    private readonly Grid _surface = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Image _backdrop = new() { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    private readonly ReferenceBackdrop _reference = new() { IsVisible = false };
    private readonly Dictionary<string, Bitmap> _backdropCache = [];
    private readonly Canvas _overlay = new();
    private readonly Border _selection = new() { BorderBrush = AccentBrush, BorderThickness = new Thickness(4), IsHitTestVisible = false };
    private readonly Button _exportButton = new() { Content = Strings.ToolExport, Classes = { "accent" }, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _helpButton = ToolButton(StrokeIcon(HelpIcon), null, Strings.ToolHelp);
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
    private List<string> _projectViews = [];
    private List<string> _validationErrors = [];
    private string _statusMessage = Strings.StatusReady;
    private bool _statusIsError;
    private bool _dirty;
    private bool _syncingSelection;
    private bool _closeConfirmed;
    private bool _showAdvanced;
    private string? _lastChangeKey;
    private DateTime _lastChangeTime;
    // Previewed screen in UI Toolkit units, after the panel scale.
    private int _layoutWidth = 1920;
    private int _layoutHeight = 1080;
    private double _pixelsPerPoint = 1;

    public MainWindow(string? path)
    {
        Width = 1480;
        Height = 900;
        MinWidth = 1100;
        MinHeight = 640;
        Background = WindowBrush;
        _selected = _document.Root;
        _overlay.Children.Add(_selection);
        _surface.Children.Add(_reference);
        _surface.Children.Add(_backdrop);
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
        RefreshOutput();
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

        _helpButton.Flyout = new MenuFlyout { Items = { MenuEntry(Strings.ToolTutorial, null, () => ShowTutorial(0)), language } };

        ToolTip.SetTip(_exportButton, $"{Strings.ToolExport} (Ctrl+E)");
        _exportButton.Click += (_, _) => _ = ExportAsync();

        StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        left.Children.Add(file);
        left.Children.Add(ToolSeparator());
        left.Children.Add(ToolButton(Strings.ToolAddBox, () => AddNode(NodeKind.Box), $"{Strings.ToolAddBox} (Ctrl+B)"));
        left.Children.Add(ToolButton(Strings.ToolAddText, () => AddNode(NodeKind.Text), $"{Strings.ToolAddText} (Ctrl+T)"));
        left.Children.Add(ToolSeparator());
        left.Children.Add(ToolButton(StrokeIcon(UndoIcon), Undo, $"{Strings.ToolUndo} (Ctrl+Z)"));
        left.Children.Add(ToolButton(StrokeIcon(RedoIcon), Redo, $"{Strings.ToolRedo} (Ctrl+Y)"));

        StackPanel right = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
        right.Children.Add(_exportButton);
        right.Children.Add(_helpButton);

        DockPanel bar = new() { Margin = new Thickness(8, 6) };
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        bar.Children.Add(left);

        return new Border { Background = PanelBrush, BorderBrush = DividerBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar };
    }

    private Border BuildLeftPanel()
    {
        _tree.ItemTemplate = new FuncTreeDataTemplate<ViewNode>((node, _) => TreeLabel(node), node => node.Children);
        StyleTree(_tree);
        _tree.SelectionChanged += (_, _) =>
        {
            if (!_syncingSelection && _tree.SelectedItem is ViewNode node)
                Select(node);
        };

        TextBlock heading = Heading(Strings.HeadingElements);
        heading.Margin = new Thickness(16, 14, 16, 6);

        _viewTree.ItemTemplate = new FuncTreeDataTemplate<object>((item, _) => ViewLabel(item), item => (item as ViewFolder)?.Items ?? []);
        StyleTree(_viewTree);
        _viewTree.SelectionChanged += (_, _) =>
        {
            if (_syncingSelection)
                return;

            if (_viewTree.SelectedItem is string view)
                _ = OpenViewAsync(view);
            else if (_viewTree.SelectedItem is ViewFolder)
                Dispatcher.UIThread.Post(SelectOpenView);
        };

        _viewsHeading.Margin = new Thickness(16, 14, 16, 6);
        _viewsHeading.TextTrimming = TextTrimming.CharacterEllipsis;
        _projectPanel.Child = new StackPanel { Margin = new Thickness(0, 0, 0, 6), Children = { _viewsHeading, _viewTree } };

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
        // This PC's primary screen is selected by default, added to the list when it lacks it.
        List<(string Label, int Width, int Height)> resolutions = [.. Resolutions];
        int resolutionIndex = 0;

        if (Screens.Primary is { } screen)
        {
            (int width, int height) = (screen.Bounds.Width, screen.Bounds.Height);
            resolutionIndex = resolutions.FindIndex(r => r.Width == width && r.Height == height);
            if (resolutionIndex < 0)
            {
                resolutions.Insert(0, ($"{width} x {height}", width, height));
                resolutionIndex = 0;
            }

            resolutions[resolutionIndex] = resolutions[resolutionIndex] with { Label = L.F(Strings.FormatThisScreen, resolutions[resolutionIndex].Label) };
        }

        ComboBox resolution = new() { ItemsSource = resolutions.Select(r => r.Label).ToArray(), SelectedIndex = resolutionIndex };

        void ShowScale()
        {
            (_, int screenWidth, int screenHeight) = resolutions[Math.Max(0, resolution.SelectedIndex)];
            (_layoutWidth, _layoutHeight, _pixelsPerPoint) = LayoutSize(screenWidth, screenHeight);
            _scale.Text = L.F(Strings.FormatUiScale, _pixelsPerPoint, _layoutWidth, _layoutHeight);
        }

        resolution.SelectionChanged += (_, _) =>
        {
            ShowScale();
            RefreshPreview();
        };
        ShowScale();

        ComboBox backdrop = new() { ItemsSource = Backdrops.Select(b => L.Get(b.LabelKey)).ToArray(), SelectedIndex = 0 };
        CheckBox hud = new() { Content = Strings.TextGameHud, IsChecked = true };

        void ShowSelectedBackdrop()
        {
            ShowBackdrop(Backdrops[Math.Max(0, backdrop.SelectedIndex)].File, hud);
        }

        backdrop.SelectionChanged += (_, _) => ShowSelectedBackdrop();
        hud.IsCheckedChanged += (_, _) => ShowSelectedBackdrop();
        ShowSelectedBackdrop();

        CheckBox snap = new() { Content = Strings.TextSnap, IsChecked = true };
        snap.IsCheckedChanged += (_, _) => _snapEnabled = snap.IsChecked == true;

        CheckBox guides = new() { Content = Strings.TextGuides, IsChecked = false };
        guides.IsCheckedChanged += (_, _) => _guideGrid.IsVisible = guides.IsChecked == true;

        WrapPanel options = new() { ItemSpacing = 14, LineSpacing = 6, ItemsAlignment = WrapPanelItemsAlignment.End, VerticalAlignment = VerticalAlignment.Center };
        options.Children.Add(Labeled(Strings.TextResolution, resolution));
        options.Children.Add(Labeled(Strings.TextBackdrop, backdrop));
        options.Children.Add(hud);
        options.Children.Add(snap);
        options.Children.Add(guides);

        Viewbox zoom = new() { Stretch = Stretch.Uniform, Margin = new Thickness(20), Child = _surface };

        // Rulers and guides are drawn at screen size, so they are redrawn when the zoom changes.
        zoom.SizeChanged += (_, _) =>
        {
            _reference.InvalidateVisual();
            _guideGrid.InvalidateVisual();
        };

        Border preview = new() { Background = PreviewBrush, Child = zoom };

        _code.Background = PreviewBrush;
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
        Output = 0,
        Tree = 1,
        All = 2,
    }

    // Preview, code, status bar and title, after a change of the document.
    private void RefreshOutput()
    {
        _validationErrors = CodeGenerator.Validate(_document);
        RefreshPreview();
        _code.Text = CodeText();
        RefreshStatus();
        Title = $"Iris Editor - {(_project == null ? "" : $"{_project.Name} - ")}{(_path == null ? Strings.Untitled : Path.GetFileName(_path))}{(_dirty ? " *" : "")}";
    }

    // UI Toolkit's Scale With Screen Size, matching the width: the layout is always 1920 units wide, as tall as the
    // aspect ratio gives, and one unit is screenWidth / 1920 screen pixels.
    private static (int Width, int Height, double Scale) LayoutSize(int screenWidth, int screenHeight)
    {
        double scale = screenWidth / ReferenceWidth;
        return ((int)ReferenceWidth, (int)Math.Round(screenHeight / scale), scale);
    }

    private void ShowBackdrop(string file, CheckBox hud)
    {
        _backdrop.IsVisible = !string.IsNullOrEmpty(file);
        _reference.IsVisible = !_backdrop.IsVisible;
        hud.IsEnabled = _backdrop.IsVisible;

        if (string.IsNullOrEmpty(file))
            return;

        string name = hud.IsChecked == true ? $"{file}-hud" : file;
        if (!_backdropCache.TryGetValue(name, out Bitmap? bitmap))
        {
            bitmap = new Bitmap(AssetLoader.Open(new Uri($"avares://iris-editor/Backdrops/{name}.jpg")));
            _backdropCache[name] = bitmap;
        }

        _backdrop.Source = bitmap;
    }

    private void RefreshPreview()
    {
        _surface.Width = _layoutWidth;
        _surface.Height = _layoutHeight;

        // Only the view is rebuilt: the overlay keeps the pointer capture of a drag in progress.
        if (_rootView != null)
            _surface.Children.Remove(_rootView);

        _rootView = new NodeView(_document.Root, _pixelsPerPoint) { FixedWidth = _layoutWidth, FixedHeight = _layoutHeight };
        _surface.Children.Insert(_surface.Children.IndexOf(_backdrop) + 1, _rootView);
        _emptyHint.IsVisible = _document.Root.Children.Count == 0;
    }

    private void RebuildTree()
    {
        _treeLabels.Clear();
        _syncingSelection = true;
        _tree.ItemsSource = new[] { _document.Root };
        _tree.SelectedItem = _selected;
        _syncingSelection = false;
    }

    private string CodeText()
    {
        string code = CodeGenerator.Generate(_document);
        List<string> errors = _validationErrors;

        if (errors.Count == 0)
            return code;

        return $"// {Strings.TextFixBeforeExport}\n// - {string.Join("\n// - ", errors)}\n\n{code}";
    }

    private void RefreshStatus()
    {
        List<string> errors = _validationErrors;

        if (errors.Count > 0)
        {
            _status.Text = errors.Count == 1 ? errors[0] : L.F(Strings.FormatMoreProblems, errors[0], errors.Count - 1);
            _status.Foreground = ErrorBrush;
            return;
        }

        _status.Text = _statusMessage;
        _status.Foreground = _statusIsError ? ErrorBrush : MutedBrush;
    }

    private void Status(string message, bool isError = false)
    {
        _statusMessage = message;
        _statusIsError = isError;
        RefreshStatus();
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
        _treeLabels[node] = label;
        label.ContextRequested += (_, e) =>
        {
            Select(node);
            ShowMenu(label);
            e.Handled = true;
        };

        label.Children.Add(StrokeIcon(node.Kind switch { NodeKind.Screen => ScreenIcon, NodeKind.Text => TextIcon, _ => BoxIcon }, IconBrush));

        string name = node.Kind == NodeKind.Text && string.IsNullOrWhiteSpace(node.Name)
            ? $"\"{Shorten(node.Text ?? "", 24)}\""
            : node.DisplayName;

        label.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });

        if (node.IsBound)
        {
            TextBlock field = new() { Text = "{ }", FontFamily = MonoFont, FontSize = 11, Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(field, CodeGenerator.FieldName(node));
            label.Children.Add(field);
        }

        return label;
    }

    // Every item expanded, the selection tinted rather than in the accent color.
    private static void StyleTree(TreeView tree)
    {
        tree.Styles.Add(new Style(selector => selector.OfType<TreeViewItem>())
        {
            Setters = { new Setter(TreeViewItem.IsExpandedProperty, true) },
        });

        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            tree.Resources[$"TreeViewItemBackgroundSelected{state}"] = SelectionBrush;
            tree.Resources[$"TreeViewItemForegroundSelected{state}"] = Brushes.White;
        }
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
