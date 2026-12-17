using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Iris.Editor;

/// <summary>
/// The inspector: identity of the selection, then its styles grouped by section, the advanced ones folded.
/// </summary>
internal sealed partial class MainWindow
{
    // Content field of the selected text, focused by a double-click in the preview.
    private TextBox? _textContentBox;

    private void BuildInspector()
    {
        ViewNode node = _selected;
        _inspector.Children.Clear();
        _textContentBox = null;
        _inspector.Children.Add(InspectorHeader(node));
        _inspector.Children.Add(node.Kind == NodeKind.Screen ? CodeSection() : Section(null, IdentityRows(node)));

        Targets target = StyleCatalog.TargetOf(node.Kind);
        List<StyleProperty> advanced = [];

        foreach (IGrouping<string, StyleProperty> section in StyleCatalog.All.Where(p => p.Targets.HasFlag(target)).GroupBy(p => p.Section))
        {
            advanced.AddRange(section.Where(p => p.Advanced));
            StackPanel rows = StyleRows(node, section.Key, [.. section.Where(p => !p.Advanced)]);

            if (rows.Children.Count > 0)
                _inspector.Children.Add(Section(section.Key, rows));
        }

        if (advanced.Count > 0)
            _inspector.Children.Add(AdvancedSection(node, advanced));
    }

    private static StackPanel InspectorHeader(ViewNode node)
    {
        StackPanel header = new() { Spacing = 4, Margin = new Thickness(16, 16, 16, 12) };
        header.Children.Add(new TextBlock
        {
            Text = node.DisplayName,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        header.Children.Add(Muted(KindDescription(node)));
        return header;
    }

    private Border CodeSection()
    {
        StackPanel rows = new() { Spacing = 8 };
        rows.Children.Add(Row(Strings.FieldClass, Strings.FieldClassTip, TextField(_document.ClassName, "", "class", text => _document.ClassName = text)));
        rows.Children.Add(Row(Strings.FieldNamespace, Strings.FieldNamespaceTip, TextField(_document.Namespace, "", "namespace", text => _document.Namespace = text)));
        rows.Children.Add(Row(Strings.LabelTarget, Strings.HintTarget, Segment([Strings.ChoiceIris, Strings.ChoiceDisplayKit], (int)_document.Target, false, index =>
        {
            if ((ExportTarget)index != _document.Target)
                Change(null, () => _document.Target = (ExportTarget)index);
        })));
        return Section("Code", rows);
    }

    // Name, text content and field exposure of an element.
    private StackPanel IdentityRows(ViewNode node)
    {
        StackPanel rows = new() { Spacing = 8 };
        rows.Children.Add(Row(Strings.FieldName, Strings.FieldNameTip, TextField(node.Name, node.Kind == NodeKind.Text ? "text" : "box", $"name@{node.GetHashCode()}", text => node.Name = text, Refresh.Tree)));

        if (node.Kind == NodeKind.Text)
        {
            TextBox content = Field(node.Text ?? "", Strings.TextContentPlaceholder);
            content.AcceptsReturn = true;
            content.TextWrapping = TextWrapping.Wrap;
            content.MinHeight = 64;
            content.TextChanged += (_, _) =>
            {
                string text = content.Text ?? "";
                if (text != (node.Text ?? ""))
                    Change($"text@{node.GetHashCode()}", () => node.Text = text, Refresh.Tree);
            };

            _textContentBox = content;
            rows.Children.Add(Row(Strings.FieldContent, Strings.FieldContentTip, content));
        }

        CheckBox bound = new() { IsChecked = node.IsBound, Content = Strings.TextExposeAsField, Margin = new Thickness(LabelWidth + 8, 0, 0, 0) };
        ToolTip.SetTip(bound, Strings.FieldCodeTip);
        bound.IsCheckedChanged += (_, _) =>
        {
            if (bound.IsChecked == true != node.IsBound)
                Change(null, () => node.IsBound = bound.IsChecked == true, Refresh.Tree);
        };

        rows.Children.Add(bound);
        return rows;
    }

    // The common styles of one section; groups of sides and corners side by side.
    private StackPanel StyleRows(ViewNode node, string section, StyleProperty[] common)
    {
        StackPanel rows = new() { Spacing = 8 };

        switch (section)
        {
            case "Placement":
            {
                bool free = node.IsAbsolute;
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

        return rows;
    }

    // Folded rarely needed styles; the title counts the ones set.
    private Border AdvancedSection(ViewNode node, List<StyleProperty> advanced)
    {
        StackPanel more = new() { Spacing = 8, Margin = new Thickness(0, 4, 0, 0), IsVisible = _showAdvanced };
        foreach (StyleProperty property in advanced)
            more.Children.Add(StyleRow(node, property));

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

        return new Border
        {
            BorderBrush = DividerBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10),
            Child = new StackPanel { Spacing = 8, Children = { toggle, more } },
        };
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
    private TextBox TextField(string text, string placeholder, string key, Action<string> set, Refresh refresh = Refresh.Output)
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
            Background = WindowBrush,
        };

        segment.Resources["ToggleButtonBackground"] = Brushes.Transparent;
        segment.Resources["ToggleButtonBorderBrush"] = Brushes.Transparent;
        segment.Resources["ToggleButtonBackgroundPointerOver"] = Brush("#262A31");
        segment.Resources["ToggleButtonBorderBrushPointerOver"] = Brushes.Transparent;
        segment.Resources["ToggleButtonForeground"] = MutedBrush;
        foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            segment.Resources[$"ToggleButtonBackground{state}"] = RaisedBrush;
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
                Background = RaisedBrush,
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
}
