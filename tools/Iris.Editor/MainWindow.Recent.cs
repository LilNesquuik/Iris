using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// The recent projects: a welcome page listing them while nothing is open, and the File > Open recent menu.
/// </summary>
internal sealed partial class MainWindow
{
    private readonly MenuItem _recentMenu = new() { Header = Strings.ToolOpenRecent };
    private readonly ListBox _recentList = new() { MaxHeight = 360, Background = Brushes.Transparent };
    private readonly Panel _welcome = new() { Background = Brush("#16191D"), IsVisible = false };

    private Control BuildWelcome()
    {
        _recentList.ItemTemplate = new FuncDataTemplate<string>((path, _) => RecentRow(path ?? ""));
        _recentList.SelectionChanged += (_, _) =>
        {
            if (_recentList.SelectedItem is not string path)
                return;

            _recentList.SelectedItem = null;
            _ = OpenRecentAsync(path);
        };

        Button open = new() { Content = Strings.ToolOpenProject };
        open.Click += (_, _) => _ = OpenProjectAsync();

        Button create = new() { Content = Strings.ToolNew };
        create.Click += (_, _) => _welcome.IsVisible = false;

        _welcome.Children.Add(new StackPanel
        {
            Width = 560,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Iris Editor", FontSize = 28, FontWeight = FontWeight.SemiBold },
                Heading(Strings.HeadingRecentProjects),
                new Border
                {
                    Background = PanelBrush,
                    BorderBrush = DividerBrush,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Child = _recentList,
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, create } },
            },
        });

        return _welcome;
    }

    private Control RecentRow(string path)
    {
        return new StackPanel
        {
            Margin = new Thickness(6, 4),
            Background = Brushes.Transparent,
            ContextMenu = new ContextMenu { Items = { MenuEntry(Strings.ToolRemoveRecent, null, () => RemoveRecent(path)) } },
            Children =
            {
                new TextBlock { Text = Path.GetFileName(path), FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = path, FontSize = 12, Foreground = MutedBrush, TextTrimming = TextTrimming.CharacterEllipsis },
            },
        };
    }

    // Rebuilds the welcome list and the menu from the saved list.
    private void RefreshRecent()
    {
        IReadOnlyList<string> recent = L.RecentProjects;
        _recentList.ItemsSource = recent.ToArray();
        _recentMenu.IsEnabled = recent.Count > 0;
        _recentMenu.Items.Clear();

        foreach (string path in recent)
        {
            _recentMenu.Items.Add(MenuEntry(path, null, () => _ = OpenRecentAsync(path)));
        }

        _recentMenu.Items.Add(new Separator());
        _recentMenu.Items.Add(MenuEntry(Strings.ToolClearRecent, null, () =>
        {
            L.ClearRecent();
            RefreshRecent();
        }));

        if (recent.Count == 0)
            _welcome.IsVisible = false;
    }

    private void Remember(IrisProject project)
    {
        if (L.AddRecent(project.Root))
            RefreshRecent();
    }

    private void RemoveRecent(string directory)
    {
        L.RemoveRecent(directory);
        RefreshRecent();
    }

    private async Task OpenRecentAsync(string directory)
    {
        if (!await ConfirmDiscardAsync())
            return;

        if (!Directory.Exists(directory))
        {
            RemoveRecent(directory);
            Status(L.F(Strings.StatusNoProject, directory), true);
            return;
        }

        OpenProject(directory);
    }
}
