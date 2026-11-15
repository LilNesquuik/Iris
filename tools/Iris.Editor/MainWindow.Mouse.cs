using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Iris.Editor;

/// <summary>
/// Mouse editing: select, move and resize in the preview, reorder and nest in the tree, context menus, and value
/// scrubbing on inspector labels.
/// </summary>
internal sealed partial class MainWindow
{
    private const double SnapStep = 8;

    // Handles in clockwise order from the top-left corner: side on X and Y (-1 start, 1 end, 0 none).
    private static readonly (int X, int Y, StandardCursorType Cursor)[] HandleKinds =
    [
        (-1, -1, StandardCursorType.TopLeftCorner),
        (0, -1, StandardCursorType.TopSide),
        (1, -1, StandardCursorType.TopRightCorner),
        (1, 0, StandardCursorType.RightSide),
        (1, 1, StandardCursorType.BottomRightCorner),
        (0, 1, StandardCursorType.BottomSide),
        (-1, 1, StandardCursorType.BottomLeftCorner),
        (-1, 0, StandardCursorType.LeftSide),
    ];

    private static readonly IBrush GuideBrush = Brush("#FF4FD1");

    private static readonly string[] PlacementKeys = ["Position.Position", "Position.Left", "Position.Top", "Position.Right", "Position.Bottom"];

    private readonly Border _hover = new() { BorderBrush = Brush("#B34FA3FF"), IsHitTestVisible = false, IsVisible = false };
    private readonly Border _dropLine = new() { Background = AccentBrush, IsHitTestVisible = false, IsVisible = false };
    private readonly Border _snapX = new() { Background = GuideBrush, IsHitTestVisible = false, IsVisible = false };
    private readonly Border _snapY = new() { Background = GuideBrush, IsHitTestVisible = false, IsVisible = false };
    private readonly GuideGrid _grid = new() { IsVisible = false };
    private readonly Border[] _handles = new Border[HandleKinds.Length];
    private readonly Dictionary<ViewNode, Control> _labels = [];

    private (Rect Rect, double Scale, bool IsAbsolute)? _overlayState;
    private DragSession? _drag;
    private int _dragCount;
    private bool _snapEnabled = true;
    private TreeDrag? _treeDrag;
    private Control? _dropAdorned;
    private TextBox? _contentBox;

    private double PreviewScale => _surface.TransformToVisual(this) is Matrix matrix && matrix.M11 > 0 ? matrix.M11 : 1;

    private void InitializeMouse()
    {
        _selection.IsHitTestVisible = false;
        _overlay.Children.Add(_hover);
        _overlay.Children.Add(_dropLine);
        _overlay.Children.Add(_snapX);
        _overlay.Children.Add(_snapY);
        _surface.Children.Insert(_surface.Children.IndexOf(_overlay), _grid);

        for (int i = 0; i < HandleKinds.Length; i++)
        {
            (int x, int y, StandardCursorType cursor) = HandleKinds[i];
            Border handle = new() { Background = Brushes.White, BorderBrush = AccentBrush, Cursor = new Cursor(cursor), IsVisible = false };
            handle.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(_surface).Properties.IsLeftButtonPressed)
                    StartDrag(_selected, x, y, e);
            };

            _handles[i] = handle;
            _overlay.Children.Add(handle);
        }

        _surface.PointerPressed += OnSurfacePressed;
        _surface.PointerMoved += OnSurfaceMoved;
        _surface.PointerReleased += OnSurfaceReleased;
        _surface.PointerExited += (_, _) => _hover.IsVisible = false;
        _surface.PointerCaptureLost += (_, _) =>
        {
            _drag = null;
            HideDragMarks();
        };

        _tree.AddHandler(PointerPressedEvent, OnTreePressed, RoutingStrategies.Tunnel);
        _tree.AddHandler(PointerMovedEvent, OnTreeMoved, RoutingStrategies.Tunnel);
        _tree.AddHandler(PointerReleasedEvent, OnTreeReleased, RoutingStrategies.Tunnel);
        _tree.PointerCaptureLost += (_, _) => EndTreeDrag();
    }

    // --- Selection overlay ---

    // Runs after every layout pass: it must only write when something changed, and write each property once,
    // or the overlay invalidates the layout it reacts to.
    private void UpdateSelectionOverlay()
    {
        NodeView? view = _rootView?.Find(_selected);
        bool visible = view != null && view != _rootView;
        (Rect Rect, double Scale, bool IsAbsolute)? state = visible ? (SurfaceRect(view!), PreviewScale, view!.IsAbsolute) : null;

        if (state == _overlayState)
            return;

        _overlayState = state;
        _selection.IsVisible = visible;

        if (state is not (Rect rect, double scale, bool isAbsolute))
        {
            foreach (Border handle in _handles)
                handle.IsVisible = false;

            return;
        }

        PlaceOnOverlay(_selection, rect);
        _selection.BorderThickness = new Thickness(2 / scale);

        double size = 10 / scale;
        for (int i = 0; i < HandleKinds.Length; i++)
        {
            (int x, int y, _) = HandleKinds[i];
            Border handle = _handles[i];

            // A layout child grows from its start edge: only the end handles mean something for it.
            handle.IsVisible = isAbsolute || (x >= 0 && y >= 0);
            handle.BorderThickness = new Thickness(1.5 / scale);
            PlaceOnOverlay(handle, new Rect(
                rect.X + (x + 1) / 2.0 * rect.Width - size / 2,
                rect.Y + (y + 1) / 2.0 * rect.Height - size / 2,
                size,
                size));
        }
    }

    private void ShowHover(NodeView? view)
    {
        if (view == null || view == _rootView || view.Node == _selected)
        {
            _hover.IsVisible = false;
            return;
        }

        PlaceOnOverlay(_hover, SurfaceRect(view));
        _hover.BorderThickness = new Thickness(1.5 / PreviewScale);
        _hover.IsVisible = true;
    }

    // The layout box, without the element's own shift, rotation and scale: every style is computed from it.
    private Rect SurfaceRect(NodeView view)
    {
        Point origin = view.GetVisualParent() is Visual parent
            ? parent.TranslatePoint(view.Bounds.Position, _surface) ?? default
            : view.TranslatePoint(default, _surface) ?? default;

        return new Rect(origin, view.Bounds.Size);
    }

    private static void PlaceOnOverlay(Control control, Rect rect)
    {
        Canvas.SetLeft(control, rect.X);
        Canvas.SetTop(control, rect.Y);
        control.Width = Math.Max(0, rect.Width);
        control.Height = Math.Max(0, rect.Height);
    }

    // Deepest element under the pointer, by geometry: later siblings are drawn on top, clipped boxes hide what
    // overflows them.
    private NodeView? ViewAt(Point position)
    {
        NodeView? Deepest(NodeView view)
        {
            bool inside = SurfaceRect(view).Contains(position);
            if (!inside && view.ClipToBounds)
                return null;

            for (int i = view.ChildViews.Count - 1; i >= 0; i--)
            {
                if (Deepest(view.ChildViews[i]) is NodeView hit)
                    return hit;
            }

            return inside ? view : null;
        }

        return _rootView == null ? null : Deepest(_rootView);
    }

    // --- Preview drag ---

    private void OnSurfacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewAt(e.GetPosition(_surface)) is not NodeView view)
            return;

        PointerPointProperties buttons = e.GetCurrentPoint(_surface).Properties;
        Select(view.Node);
        e.Handled = true;

        if (buttons.IsRightButtonPressed)
        {
            ShowMenu(_surface);
            return;
        }

        if (!buttons.IsLeftButtonPressed || view.Node.Kind == NodeKind.Screen)
            return;

        if (e.ClickCount == 2 && view.Node.Kind == NodeKind.Text)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _contentBox?.Focus();
                _contentBox?.SelectAll();
            });

            return;
        }

        StartDrag(view.Node, 0, 0, e);
    }

    private void StartDrag(ViewNode node, int handleX, int handleY, PointerPressedEventArgs e)
    {
        if (_rootView?.Find(node) is not NodeView view
            || _document.Root.FindParent(node) is not ViewNode parent
            || _rootView.Find(parent) is not NodeView parentView)
        {
            return;
        }

        Rect parentRect = SurfaceRect(parentView);
        Vector parentOrigin = new(parentRect.X, parentRect.Y);

        _drag = new DragSession(
            node,
            parent,
            $"drag{++_dragCount}",
            handleX,
            handleY,
            e.GetPosition(_surface),
            SurfaceRect(view),
            parentView.PaddingRect.Translate(parentOrigin),
            parentView.ContentRect.Translate(parentOrigin),
            view.ResolvedMargin,
            view.IsAbsolute,
            parentView.IsRow,
            new Dictionary<string, string>(node.Styles),
            CollectGuides(view, parentView));

        e.Pointer.Capture(_surface);
        e.Handled = true;
    }

    private void OnSurfaceMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is not DragSession drag)
        {
            ShowHover(ViewAt(e.GetPosition(_surface)));
            return;
        }

        Point position = e.GetPosition(_surface);
        Vector delta = new(position.X - drag.Start.X, position.Y - drag.Start.Y);

        if (!drag.Moved && Math.Abs(delta.X) + Math.Abs(delta.Y) < 4 / PreviewScale)
            return;

        drag.Moved = true;
        _hover.IsVisible = false;

        if (drag.IsMove && !drag.IsAbsolute)
        {
            ShowDropLine(drag, position);
            return;
        }

        bool snap = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        delta = SnapToGuides(drag, delta, _snapEnabled && !snap && !e.KeyModifiers.HasFlag(KeyModifiers.Control));
        Dictionary<string, string> styles = new(drag.Styles);

        // Offsets refer to the parent's padding box, percent sizes to its content box, free or not, like the preview.
        Axis horizontal = new("Position.Left", "Position.Right", "Size.Width", drag.Bounds.X - drag.ParentPadding.X - drag.Margin.Left,
            drag.Bounds.Width, drag.ParentPadding.Width, drag.ParentContent.Width, drag.Margin.Left, drag.Margin.Right);
        Axis vertical = new("Position.Top", "Position.Bottom", "Size.Height", drag.Bounds.Y - drag.ParentPadding.Y - drag.Margin.Top,
            drag.Bounds.Height, drag.ParentPadding.Height, drag.ParentContent.Height, drag.Margin.Top, drag.Margin.Bottom);

        if (drag.IsMove)
        {
            Pin(styles, horizontal, horizontal.Offset + delta.X, horizontal.Size, snap);
            Pin(styles, vertical, vertical.Offset + delta.Y, vertical.Size, snap);
        }
        else
        {
            if (drag.HandleX != 0)
                Resize(drag, styles, horizontal, drag.HandleX, delta.X, snap);

            if (drag.HandleY != 0)
                Resize(drag, styles, vertical, drag.HandleY, delta.Y, snap);
        }

        ViewNode node = drag.Node;
        Change(drag.Key, () => node.Styles = styles);

        IEnumerable<string> changes = styles
            .Where(pair => drag.Styles.GetValueOrDefault(pair.Key) != pair.Value)
            .Select(pair => $"{StyleCatalog.Find(pair.Key)?.Label ?? pair.Key} {pair.Value}");
        Status(L.F(Strings.StatusDragging, CodeGenerator.DisplayName(node), string.Join(", ", changes)));
    }

    private void OnSurfaceReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is not DragSession drag)
            return;

        _drag = null;
        HideDragMarks();
        e.Pointer.Capture(null);

        if (!drag.Moved)
            return;

        if (drag.IsMove && !drag.IsAbsolute)
        {
            Reorder(drag);
            return;
        }

        BuildInspector();
        Status(L.F(Strings.StatusUpdated, CodeGenerator.DisplayName(drag.Node)));
    }

    private void CancelDrag()
    {
        DragSession drag = _drag!;
        _drag = null;
        HideDragMarks();

        if (drag.Moved && !(drag.IsMove && !drag.IsAbsolute))
        {
            drag.Node.Styles = drag.Styles;
            RefreshViews();
        }

        Status(Strings.StatusCancelled);
    }

    // --- Snapping ---

    // Edges and centers of the parent, of the screen and of every other element, plus the visible grid.
    private (double[] X, double[] Y) CollectGuides(NodeView view, NodeView parentView)
    {
        List<double> x = [];
        List<double> y = [];

        void Add(Rect rect)
        {
            x.AddRange([rect.X, rect.Center.X, rect.Right]);
            y.AddRange([rect.Y, rect.Center.Y, rect.Bottom]);
        }

        void AddViews(NodeView current)
        {
            if (current == view)
                return;

            if (current != _rootView)
                Add(SurfaceRect(current));

            foreach (NodeView child in current.ChildViews)
                AddViews(child);
        }

        Rect parentRect = SurfaceRect(parentView);
        Add(parentView.PaddingRect.Translate(new Vector(parentRect.X, parentRect.Y)));
        Add(new Rect(0, 0, _width, _height));

        if (_rootView != null)
            AddViews(_rootView);

        if (_grid.IsVisible)
        {
            for (int i = 1; i < GuideGrid.Divisions; i++)
            {
                x.Add(_width * i / (double)GuideGrid.Divisions);
                y.Add(_height * i / (double)GuideGrid.Divisions);
            }
        }

        return ([.. x], [.. y]);
    }

    // Moves the dragged edges (or the start, center and end when moving) onto the nearest guide within a few screen
    // pixels, and shows the guide that caught them.
    private Vector SnapToGuides(DragSession drag, Vector delta, bool enabled)
    {
        double? guideX = null;
        double? guideY = null;

        if (enabled)
        {
            double threshold = 6 / PreviewScale;
            Rect bounds = drag.Bounds;

            double[] edgesX = drag.IsMove ? [bounds.X, bounds.Center.X, bounds.Right]
                : drag.HandleX > 0 ? [bounds.Right] : drag.HandleX < 0 ? [bounds.X] : [];
            double[] edgesY = drag.IsMove ? [bounds.Y, bounds.Center.Y, bounds.Bottom]
                : drag.HandleY > 0 ? [bounds.Bottom] : drag.HandleY < 0 ? [bounds.Y] : [];

            (double correctionX, guideX) = Nearest(drag.Guides.X, edgesX, delta.X, threshold);
            (double correctionY, guideY) = Nearest(drag.Guides.Y, edgesY, delta.Y, threshold);
            delta = new Vector(delta.X + correctionX, delta.Y + correctionY);
        }

        double thickness = 1.5 / PreviewScale;
        _snapX.IsVisible = guideX != null;
        _snapY.IsVisible = guideY != null;

        if (guideX is double lineX)
            PlaceOnOverlay(_snapX, new Rect(lineX - thickness / 2, 0, thickness, _height));

        if (guideY is double lineY)
            PlaceOnOverlay(_snapY, new Rect(0, lineY - thickness / 2, _width, thickness));

        return delta;
    }

    private static (double Correction, double? Guide) Nearest(double[] guides, double[] edges, double delta, double threshold)
    {
        double best = threshold;
        double? guide = null;
        double correction = 0;

        foreach (double edge in edges)
        {
            foreach (double candidate in guides)
            {
                double distance = candidate - (edge + delta);
                if (Math.Abs(distance) > best)
                    continue;

                best = Math.Abs(distance);
                guide = candidate;
                correction = distance;
            }
        }

        return (correction, guide);
    }

    private void HideDragMarks()
    {
        _dropLine.IsVisible = false;
        _snapX.IsVisible = false;
        _snapY.IsVisible = false;
    }

    // A free element is pinned to its nearest edge, in percent of its parent: it keeps its place on every
    // resolution and never drifts off a narrower screen. Stretched elements keep both edges.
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

    // The size is written in percent of the parent so it scales with the screen; a free element is then pinned
    // again so the opposite edge stays in place.
    private static void Resize(DragSession drag, Dictionary<string, string> styles, Axis axis, int side, double delta, bool snap)
    {
        bool stretched = styles.ContainsKey(axis.StartKey) && styles.ContainsKey(axis.EndKey) && !styles.ContainsKey(axis.SizeKey);
        double size = Math.Max(1, axis.Size + side * delta);

        if (!(drag.IsAbsolute && stretched))
        {
            styles[axis.SizeKey] = drag.IsAbsolute || HasDefiniteSize(drag.Parent, axis.StartKey, axis.EndKey, axis.SizeKey)
                ? Percent(size, axis.SizeBasis, snap)
                : FormatLike(null, size, axis.SizeBasis, snap);

            size = Pixels(styles[axis.SizeKey], axis.SizeBasis) ?? size;
        }

        if (drag.IsAbsolute)
            Pin(styles, axis, side < 0 ? axis.Offset + axis.Size - size : axis.Offset, size, snap);
    }

    // A percent size of a layout child needs a parent whose size does not depend on its children: UI Toolkit
    // resolves it to auto otherwise. Such children stay in pixels.
    private static bool HasDefiniteSize(ViewNode parent, string startKey, string endKey, string sizeKey)
    {
        return parent.Kind == NodeKind.Screen
            || parent.Styles.ContainsKey(sizeKey)
            || (parent.Styles.GetValueOrDefault("Position.Position") == "Absolute" && parent.Styles.ContainsKey(startKey) && parent.Styles.ContainsKey(endKey));
    }

    private static string Percent(double pixels, double basis, bool snap)
    {
        double percent = basis > 0 ? pixels / basis * 100 : 0;
        percent = snap ? Math.Round(percent) : Math.Round(percent, 1);
        return (percent == 0 ? 0 : percent).ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    private void ShowDropLine(DragSession drag, Point position)
    {
        if (_rootView?.Find(drag.Parent) is not NodeView parentView)
            return;

        List<Rect> siblings = [.. parentView.ChildViews.Where(view => !view.IsAbsolute && view.Node != drag.Node).Select(SurfaceRect)];
        bool row = drag.ParentIsRow;
        double pointer = row ? position.X : position.Y;
        int insert = siblings.Count(rect => (row ? rect.Center.X : rect.Center.Y) < pointer);

        double Start(Rect rect) => row ? rect.X : rect.Y;
        double End(Rect rect) => row ? rect.Right : rect.Bottom;

        double at = siblings.Count == 0 ? Start(drag.ParentContent)
            : insert == 0 ? Start(siblings[0])
            : insert == siblings.Count ? End(siblings[^1])
            : (End(siblings[insert - 1]) + Start(siblings[insert])) / 2;

        double thickness = 3 / PreviewScale;
        Rect content = drag.ParentContent;
        PlaceOnOverlay(_dropLine, row
            ? new Rect(at - thickness / 2, content.Y, thickness, Math.Max(content.Height, drag.Bounds.Height))
            : new Rect(content.X, at - thickness / 2, Math.Max(content.Width, drag.Bounds.Width), thickness));

        _dropLine.IsVisible = true;
        drag.Insert = insert;
        Status(L.F(Strings.StatusDropAtPosition, CodeGenerator.DisplayName(drag.Node), insert + 1, CodeGenerator.DisplayName(drag.Parent)));
    }

    private void Reorder(DragSession drag)
    {
        List<ViewNode> flow = [.. drag.Parent.Children.Where(node => node != drag.Node && node.Styles.GetValueOrDefault("Position.Position") != "Absolute")];
        if (drag.Insert < 0)
            return;

        ViewNode? before = drag.Insert < flow.Count ? flow[drag.Insert] : null;
        List<ViewNode> order = [.. drag.Parent.Children.Where(node => node != drag.Node)];
        order.Insert(before == null ? order.Count : order.IndexOf(before), drag.Node);

        if (order.SequenceEqual(drag.Parent.Children))
        {
            Status(Strings.StatusSamePlace);
            return;
        }

        Change(null, () =>
        {
            drag.Parent.Children.Clear();
            drag.Parent.Children.AddRange(order);
        }, Refresh.All);

        Status(L.F(Strings.StatusMoved, CodeGenerator.DisplayName(drag.Node)));
    }

    private static double? Pixels(string? raw, double basis)
    {
        if (raw == null || !StyleCatalog.TryParseLength(raw, out LengthValue length) || length.IsAuto)
            return null;

        return length.IsPercent ? basis * length.Value / 100 : length.Value;
    }

    // Keeps the unit of the original value: a percent stays a percent of the same basis.
    private static string FormatLike(string? original, double pixels, double basis, bool snap)
    {
        if (original != null && original.TrimEnd().EndsWith('%') && basis > 0)
            return Math.Round(pixels / basis * 100, 1).ToString("0.#", CultureInfo.InvariantCulture) + "%";

        double value = snap ? Math.Round(pixels / SnapStep) * SnapStep : Math.Round(pixels);
        return value.ToString("0", CultureInfo.InvariantCulture);
    }

    // --- Context menu ---

    private void ShowMenu(Control target)
    {
        ViewNode node = _selected;
        bool isElement = node.Kind != NodeKind.Screen;
        bool isContainer = node.Kind != NodeKind.Text;
        bool isAbsolute = node.Styles.GetValueOrDefault("Position.Position") == "Absolute";

        ContextMenu menu = new()
        {
            ItemsSource = new Control[]
            {
                MenuEntry(isContainer ? Strings.MenuAddBoxInside : Strings.MenuAddBoxAfter, "Ctrl+B", () => AddNode(NodeKind.Box)),
                MenuEntry(isContainer ? Strings.MenuAddTextInside : Strings.MenuAddTextAfter, "Ctrl+T", () => AddNode(NodeKind.Text)),
                new Avalonia.Controls.Separator(),
                MenuEntry(isAbsolute ? Strings.MenuBackIntoTheLayout : Strings.MenuPlaceFreely, null, ToggleAbsolute, isElement),
                MenuEntry(node.IsBound ? Strings.MenuStopExposingAsField : Strings.TextExposeAsField, null, ToggleBound, isElement),
                MenuEntry(Strings.ToolConvertToPercent, null, ConvertToPercent),
                new Avalonia.Controls.Separator(),
                MenuEntry(Strings.MenuMoveUp, "Alt+Up", () => Move(-1), isElement),
                MenuEntry(Strings.MenuMoveDown, "Alt+Down", () => Move(1), isElement),
                MenuEntry(Strings.ToolIntoBoxAbove, "Alt+Right", Indent, isElement),
                MenuEntry(Strings.ToolOutOfBox, "Alt+Left", Outdent, isElement),
                new Avalonia.Controls.Separator(),
                MenuEntry(Strings.ToolDuplicate, "Ctrl+D", Duplicate, isElement),
                MenuEntry(Strings.ToolDelete, "Delete", Delete, isElement),
            },
        };

        menu.Open(target);
    }

    private static MenuItem MenuEntry(string header, string? gesture, Action action, bool isEnabled = true)
    {
        MenuItem item = new() { Header = header, IsEnabled = isEnabled };

        if (gesture != null)
            item.InputGesture = KeyGesture.Parse(gesture);

        item.Click += (_, _) => action();
        return item;
    }

    // Switching to absolute keeps the element where it is and at its current size.
    private void ToggleAbsolute()
    {
        ViewNode node = _selected;
        string name = CodeGenerator.DisplayName(node);

        if (node.Styles.GetValueOrDefault("Position.Position") == "Absolute")
        {
            Change(null, () =>
            {
                foreach (string key in PlacementKeys)
                    node.Styles.Remove(key);
            }, Refresh.All);

            Status(L.F(Strings.StatusBackInLayout, name));
            return;
        }

        if (_rootView?.Find(node) is not NodeView view
            || _document.Root.FindParent(node) is not ViewNode parent
            || _rootView.Find(parent) is not NodeView parentView)
        {
            return;
        }

        // In the parent's own coordinates: the transforms of the element and its ancestors do not count.
        Rect rect = view.Bounds;
        Rect box = parentView.PaddingRect;
        Rect content = parentView.ContentRect;
        Thickness margin = view.MarginOf(box.Width);

        // Percent sizes of a free element refer to the parent's content box, like the preview: the padding box would
        // shrink the element as soon as the parent has a padding. A free element ignores grow, shrink, base size and
        // stretching: its size is written unless the current one already gives it.
        void KeepSize(string key, double size, double basis)
        {
            if (Pixels(node.Styles.GetValueOrDefault(key), basis) is not double current || Math.Abs(current - size) > 0.5)
                node.Styles[key] = Percent(size, basis, false);
        }

        Change(null, () =>
        {
            node.Styles["Position.Position"] = "Absolute";
            KeepSize("Size.Width", rect.Width, content.Width);
            KeepSize("Size.Height", rect.Height, content.Height);
            Pin(node.Styles, new Axis("Position.Left", "Position.Right", "Size.Width", rect.X - box.X - margin.Left, rect.Width, box.Width, content.Width, margin.Left, margin.Right),
                rect.X - box.X - margin.Left, rect.Width, false);
            Pin(node.Styles, new Axis("Position.Top", "Position.Bottom", "Size.Height", rect.Y - box.Y - margin.Top, rect.Height, box.Height, content.Height, margin.Top, margin.Bottom),
                rect.Y - box.Y - margin.Top, rect.Height, false);
        }, Refresh.All);

        Status(L.F(Strings.StatusPlacedFreely, name, CodeGenerator.DisplayName(parent)));
    }

    private static readonly string[] MarginKeys = ["Spacing.MarginTop", "Spacing.MarginRight", "Spacing.MarginBottom", "Spacing.MarginLeft"];
    private static readonly string[] PaddingKeys = ["Spacing.PaddingTop", "Spacing.PaddingRight", "Spacing.PaddingBottom", "Spacing.PaddingLeft"];

    // Rewrites pixel values in percent of what UI Toolkit resolves them against: offsets and sizes against the
    // parent, margins and paddings against the parent's width. Parents go first, so their sizes become set before
    // their children's are checked. Values that would make a parent depend on its own children stay in pixels.
    private void ConvertToPercent()
    {
        if (_rootView == null)
            return;

        List<(ViewNode Node, Dictionary<string, string> Styles)> updates = [];
        int converted = 0;
        int kept = 0;

        void Visit(ViewNode node, ViewNode? parent)
        {
            if (_rootView.Find(node) is not NodeView view)
                return;

            Dictionary<string, string> styles = new(node.Styles);

            if (parent != null && _rootView.Find(parent) is NodeView parentView)
            {
                Rect padding = parentView.PaddingRect;
                Rect content = parentView.ContentRect;
                bool absolute = view.IsAbsolute;
                double widthBasis = absolute ? padding.Width : content.Width;

                Convert(styles, "Position.Left", padding.Width);
                Convert(styles, "Position.Right", padding.Width);
                Convert(styles, "Position.Top", padding.Height);
                Convert(styles, "Position.Bottom", padding.Height);

                // Sizes, margins and paddings in percent need a parent whose size does not depend on its children:
                // margins and paddings refer to the parent's width, even the top and bottom ones.
                ViewNode parentState = new() { Kind = parent.Kind, Styles = updates.FirstOrDefault(u => u.Node == parent).Styles ?? parent.Styles };
                bool definiteWidth = absolute || HasDefiniteSize(parentState, "Position.Left", "Position.Right", "Size.Width");
                bool definiteHeight = absolute || HasDefiniteSize(parentState, "Position.Top", "Position.Bottom", "Size.Height");

                ConvertIf(definiteWidth, styles, "Size.Width", content.Width);
                ConvertIf(definiteHeight, styles, "Size.Height", content.Height);

                foreach (string key in MarginKeys)
                    ConvertIf(definiteWidth, styles, key, widthBasis);

                foreach (string key in PaddingKeys)
                    ConvertIf(definiteWidth, styles, key, widthBasis);
            }
            else
            {
                foreach (string key in PaddingKeys)
                    Convert(styles, key, _width);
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
        return raw != null && StyleCatalog.TryParseLength(raw, out LengthValue length) && !length.IsAuto && !length.IsPercent && length.Value != 0;
    }

    private void ToggleBound()
    {
        ViewNode node = _selected;
        Change(null, () => node.IsBound = !node.IsBound, Refresh.All);
    }

    // --- Tree drag and drop ---

    private void OnTreePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed)
            return;

        if ((e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext is ViewNode { Kind: not NodeKind.Screen } node)
            _treeDrag = new TreeDrag(node, e.GetPosition(_tree));
    }

    private void OnTreeMoved(object? sender, PointerEventArgs e)
    {
        if (_treeDrag is not TreeDrag drag || !e.GetCurrentPoint(_tree).Properties.IsLeftButtonPressed)
            return;

        Point position = e.GetPosition(_tree);

        if (!drag.IsActive)
        {
            if (Math.Abs(position.X - drag.Start.X) + Math.Abs(position.Y - drag.Start.Y) < 6)
                return;

            drag.IsActive = true;
            e.Pointer.Capture(_tree);
        }

        ShowTreeDrop(drag, position);
    }

    private void OnTreeReleased(object? sender, PointerReleasedEventArgs e)
    {
        TreeDrag? drag = _treeDrag;
        EndTreeDrag();

        if (drag is not { IsActive: true })
            return;

        e.Pointer.Capture(null);
        e.Handled = true;

        if (drag.Target is ViewNode target)
            DropInTree(drag.Node, target, drag.Zone);
    }

    // Top quarter: before, bottom quarter: after, middle: inside (boxes only).
    private void ShowTreeDrop(TreeDrag drag, Point position)
    {
        ClearDropAdorner();
        drag.Target = null;

        if (_tree.InputHitTest(position) is not Visual hit
            || hit.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext is not ViewNode target
            || !_labels.TryGetValue(target, out Control? label)
            || _tree.TranslatePoint(position, label) is not Point local)
        {
            Status(Strings.StatusDropOnTree);
            return;
        }

        if (target == drag.Node || drag.Node.Descendants().Contains(target))
        {
            Status(Strings.StatusDropInsideItself, true);
            return;
        }

        double ratio = local.Y / Math.Max(1, label.Bounds.Height);
        int zone = target.Kind switch
        {
            NodeKind.Screen => 0,
            NodeKind.Text => ratio < 0.5 ? -1 : 1,
            _ => ratio < 0.25 ? -1 : ratio > 0.75 ? 1 : 0,
        };

        drag.Target = target;
        drag.Zone = zone;

        Border adorner = new()
        {
            BorderBrush = AccentBrush,
            Background = zone == 0 ? Brush("#334FA3FF") : null,
            BorderThickness = zone switch
            {
                < 0 => new Thickness(0, 3, 0, 0),
                > 0 => new Thickness(0, 0, 0, 3),
                _ => new Thickness(2),
            },
            IsHitTestVisible = false,
        };

        AdornerLayer.SetAdorner(label, adorner);
        _dropAdorned = label;

        string template = zone switch
        {
            < 0 => Strings.StatusDropBefore,
            > 0 => Strings.StatusDropAfter,
            _ => Strings.StatusDropInto,
        };

        Status(L.F(template, CodeGenerator.DisplayName(drag.Node), CodeGenerator.DisplayName(target)));
    }

    private void DropInTree(ViewNode node, ViewNode target, int zone)
    {
        ViewNode oldParent = _document.Root.FindParent(node)!;
        ViewNode newParent = zone == 0 ? target : _document.Root.FindParent(target)!;

        Change(null, () =>
        {
            oldParent.Children.Remove(node);
            int index = zone == 0 ? newParent.Children.Count : newParent.Children.IndexOf(target) + (zone > 0 ? 1 : 0);
            newParent.Children.Insert(index, node);
            _selected = node;
        }, Refresh.All);

        string template = zone switch
        {
            < 0 => Strings.StatusMovedBefore,
            > 0 => Strings.StatusMovedAfter,
            _ => Strings.StatusMovedInto,
        };

        Status(L.F(template, CodeGenerator.DisplayName(node), CodeGenerator.DisplayName(target)));
    }

    private void EndTreeDrag()
    {
        _treeDrag = null;
        ClearDropAdorner();
    }

    private void ClearDropAdorner()
    {
        if (_dropAdorned == null)
            return;

        AdornerLayer.SetAdorner(_dropAdorned, null);
        _dropAdorned = null;
    }

    // --- Value scrubbing ---

    // Dragging a numeric field's label changes its value, one step per pixel, a tenth with Shift.
    private void EnableScrub(TextBlock label, TextBox box, StyleProperty property)
    {
        double startX = 0;
        float startValue = 0;
        bool percent = false;
        bool active = false;

        label.Cursor = new Cursor(StandardCursorType.SizeWestEast);
        label.Background = Brushes.Transparent;

        label.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed)
                return;

            string text = string.IsNullOrWhiteSpace(box.Text) ? box.PlaceholderText ?? "0" : box.Text;
            startValue = 0;
            percent = false;

            if (StyleCatalog.TryParseLength(text, out LengthValue length) && !length.IsAuto)
            {
                startValue = length.Value;
                percent = length.IsPercent && property.Kind == StyleKind.Length;
            }

            startX = e.GetPosition(this).X;
            active = true;
            e.Pointer.Capture(label);
            e.Handled = true;
        };

        label.PointerMoved += (_, e) =>
        {
            if (!active)
                return;

            float step = property.Step * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0.1f : 1f);
            float value = Math.Clamp(startValue + (float)Math.Round(e.GetPosition(this).X - startX) * step, property.Min, property.Max);
            box.Text = Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture) + (percent ? "%" : "");
        };

        label.PointerReleased += (_, e) =>
        {
            active = false;
            e.Pointer.Capture(null);
        };

        label.PointerCaptureLost += (_, _) => active = false;
    }

    private sealed record DragSession(
        ViewNode Node,
        ViewNode Parent,
        string Key,
        int HandleX,
        int HandleY,
        Point Start,
        Rect Bounds,
        Rect ParentPadding,
        Rect ParentContent,
        Thickness Margin,
        bool IsAbsolute,
        bool ParentIsRow,
        Dictionary<string, string> Styles,
        (double[] X, double[] Y) Guides)
    {
        public bool Moved { get; set; }

        public int Insert { get; set; } = -1;

        public bool IsMove => HandleX == 0 && HandleY == 0;
    }

    // One axis of a free element at drag start: its keys, its offset from the parent's start edge and its size, in
    // pixels, and the sizes percents refer to.
    private readonly record struct Axis(
        string StartKey,
        string EndKey,
        string SizeKey,
        double Offset,
        double Size,
        double Basis,
        double SizeBasis,
        double MarginStart,
        double MarginEnd);

    private sealed record TreeDrag(ViewNode Node, Point Start)
    {
        public bool IsActive { get; set; }

        public ViewNode? Target { get; set; }

        public int Zone { get; set; }
    }
}
