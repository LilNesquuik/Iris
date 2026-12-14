using System.Globalization;
using Avalonia;

namespace Iris.Editor;

/// <summary>
/// Edits of the view: every change goes through <see cref="Change"/>, which records the undo step and refreshes the
/// window.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] PlacementKeys = ["Position.Position", "Position.Left", "Position.Top", "Position.Right", "Position.Bottom"];
    private static readonly string[] MarginKeys = ["Spacing.MarginTop", "Spacing.MarginRight", "Spacing.MarginBottom", "Spacing.MarginLeft"];
    private static readonly string[] PaddingKeys = ["Spacing.PaddingTop", "Spacing.PaddingRight", "Spacing.PaddingBottom", "Spacing.PaddingLeft"];

    // A null key always starts a new undo step; typing in the same field within a second is one step.
    private void Change(string? key, Action mutate, Refresh refresh = Refresh.Output)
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

        if (refresh != Refresh.Output)
            RebuildTree();

        if (refresh == Refresh.All)
            BuildInspector();

        RefreshOutput();
    }

    private void Select(ViewNode node)
    {
        _selected = node;

        _syncingSelection = true;
        _tree.SelectedItem = node;
        _syncingSelection = false;

        BuildInspector();
        UpdateSelectionOverlay();
    }

    private void AddNode(NodeKind kind)
    {
        ViewNode parent = _selected.Kind == NodeKind.Text ? _document.Root.FindParent(_selected)! : _selected;
        int index = _selected.Kind == NodeKind.Text ? parent.Children.IndexOf(_selected) + 1 : parent.Children.Count;

        // Visible defaults, in percent of the parent when it has a set size.
        bool definiteWidth = HasDefiniteSize(parent, "Position.Left", "Position.Right", "Size.Width");
        bool definiteHeight = HasDefiniteSize(parent, "Position.Top", "Position.Bottom", "Size.Height");
        Rect parentContent = _rootView?.Find(parent)?.ContentRect ?? new Rect(0, 0, _layoutWidth, _layoutHeight);
        double parentWidth = parentContent.Width;
        double parentHeight = parentContent.Height;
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

        Status(L.F(Strings.StatusAdded, node.Name, parent.DisplayName));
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

        Status(L.F(Strings.StatusDeleted, node.DisplayName));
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
            foreach (ViewNode node in copy.Descendants().Prepend(copy))
            {
                if (!string.IsNullOrWhiteSpace(node.Name))
                    node.Name = UniqueName(node.Name.TrimEnd("0123456789".ToCharArray()));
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

        Status(L.F(Strings.StatusIndented, node.DisplayName, box.DisplayName));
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

        Status(L.F(Strings.StatusOutdented, node.DisplayName, parent.DisplayName));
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
        RefreshOutput();
    }

    // --- Placement and units ---

    // Switching to absolute keeps the element where it is and at its current size.
    private void ToggleAbsolute()
    {
        ViewNode node = _selected;
        string name = node.DisplayName;

        if (node.IsAbsolute)
        {
            Change(null, () =>
            {
                foreach (string key in PlacementKeys)
                    node.Styles.Remove(key);
            }, Refresh.All);

            Status(L.F(Strings.StatusBackInLayout, name));
            return;
        }

        if (_rootView?.Find(node) is not { } view
            || _document.Root.FindParent(node) is not { } parent
            || _rootView.Find(parent) is not { } parentView)
        {
            return;
        }

        // In the parent's own coordinates: the transforms of the element and its ancestors do not count.
        Rect rect = view.Bounds;
        Rect box = parentView.PaddingRect;
        Thickness margin = view.MarginOf(box.Width);

        // A free element ignores grow, shrink and stretching: its size is written, in percent of the parent's padding
        // box, unless the current value already gives it.
        void KeepSize(string key, double size, double basis)
        {
            if (Pixels(node.Styles.GetValueOrDefault(key), basis) is not double current || Math.Abs(current - size) > 0.5)
                node.Styles[key] = Percent(size, basis, false);
        }

        Change(null, () =>
        {
            node.Styles["Position.Position"] = "Absolute";
            KeepSize("Size.Width", rect.Width, box.Width);
            KeepSize("Size.Height", rect.Height, box.Height);
            Pin(node.Styles, Axis.Horizontal(rect, box, box, margin), false);
            Pin(node.Styles, Axis.Vertical(rect, box, box, margin), false);
        }, Refresh.All);

        Status(L.F(Strings.StatusPlacedFreely, name, parent.DisplayName));
    }

    // Rewrites the pixel values of the selection and its children in percent of what UI Toolkit resolves them
    // against: offsets and sizes against the parent, margins and paddings against the parent's width. Parents go
    // first, so their new sizes count for their children. Values inside a parent sized by its content stay in pixels.
    private void ConvertToPercent()
    {
        if (_rootView == null)
            return;

        List<(ViewNode Node, Dictionary<string, string> Styles)> updates = [];
        int converted = 0;
        int kept = 0;

        void Visit(ViewNode node, ViewNode? parent)
        {
            if (_rootView.Find(node) is not { } view)
                return;

            Dictionary<string, string> styles = new(node.Styles);

            if (parent != null && _rootView.Find(parent) is { } parentView)
            {
                Rect padding = parentView.PaddingRect;
                Rect content = parentView.ContentRect;
                bool absolute = view.IsAbsolute;
                double widthBasis = absolute ? padding.Width : content.Width;

                Convert(styles, "Position.Left", padding.Width);
                Convert(styles, "Position.Right", padding.Width);
                Convert(styles, "Position.Top", padding.Height);
                Convert(styles, "Position.Bottom", padding.Height);

                ViewNode parentState = new() { Kind = parent.Kind, Styles = updates.FirstOrDefault(u => u.Node == parent).Styles ?? parent.Styles };
                bool definiteWidth = absolute || HasDefiniteSize(parentState, "Position.Left", "Position.Right", "Size.Width");
                bool definiteHeight = absolute || HasDefiniteSize(parentState, "Position.Top", "Position.Bottom", "Size.Height");

                Rect sizeBox = absolute ? padding : content;
                ConvertIf(definiteWidth, styles, "Size.Width", sizeBox.Width);
                ConvertIf(definiteHeight, styles, "Size.Height", sizeBox.Height);

                foreach (string key in MarginKeys)
                    ConvertIf(definiteWidth, styles, key, widthBasis);

                foreach (string key in PaddingKeys)
                    ConvertIf(definiteWidth, styles, key, widthBasis);
            }
            else
            {
                foreach (string key in PaddingKeys)
                    Convert(styles, key, _layoutWidth);
            }

            updates.Add((node, styles));

            foreach (ViewNode child in node.Children)
                Visit(child, node);
        }

        void ConvertIf(bool definite, Dictionary<string, string> styles, string key, double basis)
        {
            if (definite)
                Convert(styles, key, basis);
            else if (IsPixels(styles.GetValueOrDefault(key)))
                kept++;
        }

        void Convert(Dictionary<string, string> styles, string key, double basis)
        {
            if (!IsPixels(styles.GetValueOrDefault(key)) || basis <= 0)
                return;

            styles[key] = Percent(Pixels(styles[key], basis) ?? 0, basis, false);
            converted++;
        }

        Visit(_selected, _document.Root.FindParent(_selected));

        if (converted == 0)
        {
            Status(kept > 0
                ? L.F(Strings.FormatNothingToConvertKept, kept)
                : Strings.StatusNothingToConvert);
            return;
        }

        Change(null, () =>
        {
            foreach ((ViewNode node, Dictionary<string, string> styles) in updates)
                node.Styles = styles;
        }, Refresh.All);

        Status(kept > 0
            ? L.F(Strings.FormatConvertedKept, converted, kept)
            : L.F(Strings.FormatConverted, converted));
    }

    private static bool IsPixels(string? raw)
    {
        return raw != null && StyleCatalog.TryParseLength(raw, out LengthValue length) && length is { IsAuto: false, IsPercent: false } && length.Value != 0;
    }

    private void ToggleBound()
    {
        ViewNode node = _selected;
        Change(null, () => node.IsBound = !node.IsBound, Refresh.All);
    }

    // Pins a free element to its nearest edge, in percent of its parent; a stretched one keeps both edges.
    private static void Pin(Dictionary<string, string> styles, Axis axis, bool snap)
    {
        Pin(styles, axis, axis.Offset, axis.Size, snap);
    }

    private static void Pin(Dictionary<string, string> styles, Axis axis, double offset, double size, bool snap)
    {
        bool stretched = styles.ContainsKey(axis.StartKey) && styles.ContainsKey(axis.EndKey) && !styles.ContainsKey(axis.SizeKey);
        double end = axis.Basis - offset - size - axis.MarginStart - axis.MarginEnd;

        if (stretched)
        {
            styles[axis.StartKey] = Percent(offset, axis.Basis, snap);
            styles[axis.EndKey] = Percent(end, axis.Basis, snap);
            return;
        }

        bool nearStart = offset + axis.MarginStart + size / 2 <= axis.Basis / 2;
        styles.Remove(nearStart ? axis.EndKey : axis.StartKey);
        styles[nearStart ? axis.StartKey : axis.EndKey] = Percent(nearStart ? offset : end, axis.Basis, snap);
    }

    // True when the parent's size does not depend on its children: UI Toolkit resolves a percent size of a layout
    // child to auto otherwise.
    private static bool HasDefiniteSize(ViewNode parent, string startKey, string endKey, string sizeKey)
    {
        return parent.Kind == NodeKind.Screen
            || parent.Styles.ContainsKey(sizeKey)
            || (parent.IsAbsolute && parent.Styles.ContainsKey(startKey) && parent.Styles.ContainsKey(endKey));
    }

    private static string Percent(double pixels, double basis, bool snap)
    {
        double percent = basis > 0 ? pixels / basis * 100 : 0;
        percent = snap ? Math.Round(percent) : Math.Round(percent, 1);
        return (percent == 0 ? 0 : percent).ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    private static double? Pixels(string? raw, double basis)
    {
        if (raw == null || !StyleCatalog.TryParseLength(raw, out LengthValue length) || length.IsAuto)
            return null;

        return length.IsPercent ? basis * length.Value / 100 : length.Value;
    }
}
