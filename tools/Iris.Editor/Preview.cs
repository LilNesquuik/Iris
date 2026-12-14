using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// Preview of one node. Lays its children out like UI Toolkit (flexbox with optional wrapping, absolute placement)
/// and paints its background and border, so the preview matches the game closely without running it.
/// </summary>
internal sealed class NodeView : Control
{
    private readonly NodeView? _parent;
    private readonly Control? _text;
    private readonly ChildClip? _clip;
    private readonly List<NodeView> _children = [];

    // Main-axis justification offset of the first flow line, which absolute children without offsets take.
    // ponytail: first line only; with wrapping, Yoga uses the line the child falls in.
    private double? _justifyOffset;

    // Visibility is inherited, like in UI Toolkit: a child can set Visible again.
    private readonly bool _hidden;

    // Screen pixels per layout unit: TextCore rounds font sizes to whole screen pixels.

    public NodeView(ViewNode node, double pixelsPerPoint, NodeView? parent = null)
    {
        Node = node;
        _parent = parent;
        RenderedFontSize = pixelsPerPoint;
        _hidden = Style("Display.Visibility") is string visibility ? visibility == "Hidden" : parent?._hidden ?? false;

        Opacity = Number("Display.Opacity") is { } opacity ? Math.Clamp(opacity, 0, 1) : 1;
        ClipsChildren = Style("Display.Overflow") == "Hidden";

        if (node.Kind == NodeKind.Text)
        {
            ClipToBounds = ClipsChildren;
            _text = CreateText();
            VisualChildren.Add(_text);
            LogicalChildren.Add(_text);
        }
        else if (ClipsChildren)
        {
            _clip = new ChildClip();
            VisualChildren.Add(_clip);
            LogicalChildren.Add(_clip);
        }

        foreach (ViewNode child in node.Children)
        {
            NodeView view = new(child, pixelsPerPoint, this);
            _children.Add(view);

            if (_clip != null)
            {
                _clip.Add(view);
            }
            else
            {
                VisualChildren.Add(view);
                LogicalChildren.Add(view);
            }
        }
    }

    public ViewNode Node { get; }

    /// <summary>
    /// True when Overflow is Hidden: children are cut at the padding box, rounded corners included.
    /// </summary>
    public bool ClipsChildren { get; }

    /// <summary>
    /// Size resolved by the parent (pixels or percent), or null to size by content.
    /// </summary>
    public double? FixedWidth { get; set; }

    /// <inheritdoc cref="FixedWidth"/>
    public double? FixedHeight { get; set; }

    /// <summary>
    /// Width percent margins and paddings refer to: the parent's content width, or its padding box for an absolute
    /// element. Set by the parent before measuring.
    /// </summary>
    public double? ParentWidth { get; set; }

    /// <summary>
    /// Box percent sizes and their limits refer to: the parent's content box, free or not. Set by the parent before
    /// measuring.
    /// </summary>
    public Size? SizeBasis { get; set; }

    /// <summary>
    /// Margins resolved against <see cref="ParentWidth"/>.
    /// </summary>
    public Thickness ResolvedMargin => MarginOf(ParentWidth ?? 0);

    public IReadOnlyList<NodeView> ChildViews => _children;

    public bool IsAbsolute => Style("Position.Position") == "Absolute";

    public bool IsRow => Style("Flex.Direction") == "Row";

    /// <summary>
    /// Inside the border, in local coordinates: where absolute children are pinned.
    /// </summary>
    public Rect PaddingRect => Deflate(new Rect(Bounds.Size), BorderThickness);

    /// <summary>
    /// Inside the border and padding, in local coordinates: where flow children are laid out.
    /// </summary>
    public Rect ContentRect => Deflate(new Rect(Bounds.Size), Inset(ParentWidth ?? Bounds.Width));

    private bool Wraps => Style("Flex.Wrap") is "Wrap" or "WrapReverse";

    // A side set on its own wins over Border.Width, like in the generated code where it is written after.
    private Thickness BorderThickness => new(Side("Left"), Side("Top"), Side("Right"), Side("Bottom"));

    public NodeView? Find(ViewNode node)
    {
        if (Node == node)
            return this;

        foreach (NodeView child in _children)
        {
            if (child.Find(node) is { } view)
                return view;
        }

        return null;
    }

    /// <summary>
    /// <paramref name="width"/> kept within the min and max width.
    /// </summary>
    public double ClampWidth(double width)
    {
        return Clamp(width, "Size.MinWidth", "Size.MaxWidth", SizeBasis?.Width);
    }

    /// <summary>
    /// <paramref name="height"/> kept within the min and max height.
    /// </summary>
    public double ClampHeight(double height)
    {
        return Clamp(height, "Size.MinHeight", "Size.MaxHeight", SizeBasis?.Height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Children resolve their percents against the size this element really gets, max and min sizes included.
        availableSize = new Size(
            ClampWidth(Math.Min(availableSize.Width, FixedWidth ?? double.PositiveInfinity)),
            ClampHeight(Math.Min(availableSize.Height, FixedHeight ?? double.PositiveInfinity)));

        Thickness inset = Inset(ParentWidth ?? availableSize.Width);
        Size inner = new(
            Math.Max(0, availableSize.Width - inset.Left - inset.Right),
            Math.Max(0, availableSize.Height - inset.Top - inset.Bottom));

        Size content;
        if (_text != null)
        {
            _text.Measure(inner);
            content = _text.DesiredSize;
        }
        else
        {
            Thickness border = BorderThickness;
            content = MeasureChildren(inner, new Size(
                Math.Max(0, availableSize.Width - border.Left - border.Right),
                Math.Max(0, availableSize.Height - border.Top - border.Bottom)));
            _clip?.Measure(availableSize);
        }

        return new Size(
            ClampWidth(FixedWidth ?? content.Width + inset.Left + inset.Right),
            ClampHeight(FixedHeight ?? content.Height + inset.Top + inset.Bottom));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UpdateTransform(finalSize);

        Rect paddingBox = Deflate(new Rect(finalSize), BorderThickness);
        Rect inner = Deflate(new Rect(finalSize), Inset(ParentWidth ?? finalSize.Width));

        if (_text != null)
        {
            ArrangeText(inner);
            return finalSize;
        }

        ArrangeFlow(inner);

        foreach (NodeView child in _children)
        {
            if (child.IsAbsolute)
                ArrangeAbsolute(child, finalSize, paddingBox, inner);
        }

        if (_clip != null)
        {
            _clip.Arrange(new Rect(finalSize));
            _clip.Clip = Rounded(paddingBox, InnerRadii(Radii(finalSize), BorderThickness));
        }

        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        Rect bounds = new(Bounds.Size);

        // Transparent fill: the whole box stays clickable.
        context.DrawRectangle(Brushes.Transparent, null, bounds);

        if (_hidden)
            return;

        Size[] radii = Radii(bounds.Size);
        Geometry outer = Rounded(bounds, radii);

        if (ColorOf("Background.Color") is Color fill)
            context.DrawGeometry(new SolidColorBrush(fill), null, outer);

        // UI Toolkit draws each border side at most half the box wide.
        double w = bounds.Width;
        double h = bounds.Height;
        Thickness border = BorderThickness;
        border = new Thickness(Math.Min(border.Left, w / 2), Math.Min(border.Top, h / 2), Math.Min(border.Right, w / 2), Math.Min(border.Bottom, h / 2));
        if (border == default)
            return;

        // Each side is the border ring cut by its wedge, so sides of different colors meet on the corner diagonals like
        // in UI Toolkit.
        Geometry ring = new CombinedGeometry(GeometryCombineMode.Exclude, outer, Rounded(Deflate(bounds, border), InnerRadii(radii, border)));
        (double l, double t, double r, double b) = (border.Left, border.Top, border.Right, border.Bottom);

        DrawSide(context, ring, "Top", t, Wedge(bounds.TopLeft, new Vector(l, t), bounds.TopRight, new Vector(-r, t), t, h, l + r, w));
        DrawSide(context, ring, "Bottom", b, Wedge(bounds.BottomRight, new Vector(-r, -b), bounds.BottomLeft, new Vector(l, -b), b, h, l + r, w));
        DrawSide(context, ring, "Left", l, Wedge(bounds.BottomLeft, new Vector(l, -b), bounds.TopLeft, new Vector(l, t), l, w, t + b, h));
        DrawSide(context, ring, "Right", r, Wedge(bounds.TopRight, new Vector(-r, t), bounds.BottomRight, new Vector(-r, -b), r, w, t + b, h));
    }

    // --- Layout ---

    // Absolute children are placed and sized in the padding box, flow children in the inner (content) box.
    private Size MeasureChildren(Size inner, Size box)
    {
        bool row = IsRow;
        double innerMain = row ? inner.Width : inner.Height;
        List<double> mains = [];
        List<double> crosses = [];

        foreach (NodeView child in _children)
        {
            Size sizeBox = child.IsAbsolute ? box : inner;
            child.ParentWidth = sizeBox.Width;
            child.SizeBasis = sizeBox;
            Thickness margin = child.ResolvedMargin;
            child.FixedWidth = child.Length("Size.Width", sizeBox.Width);
            child.FixedHeight = child.Length("Size.Height", sizeBox.Height);

            if (child.IsAbsolute)
            {
                double? left = child.Length("Position.Left", box.Width);
                double? right = child.Length("Position.Right", box.Width);
                double? top = child.Length("Position.Top", box.Height);
                double? bottom = child.Length("Position.Bottom", box.Height);

                if (child.FixedWidth == null && left != null && right != null && double.IsFinite(box.Width))
                    child.FixedWidth = Math.Max(0, box.Width - left.Value - right.Value - margin.Left - margin.Right);

                if (child.FixedHeight == null && top != null && bottom != null && double.IsFinite(box.Height))
                    child.FixedHeight = Math.Max(0, box.Height - top.Value - bottom.Value - margin.Top - margin.Bottom);

                child.Measure(new Size(child.FixedWidth ?? double.PositiveInfinity, child.FixedHeight ?? double.PositiveInfinity));
                continue;
            }

            // The base size along the main axis, instead of the width or height.
            if (child.Length("Flex.Basis", innerMain) is double basis)
            {
                if (row)
                    child.FixedWidth = basis;
                else
                    child.FixedHeight = basis;
            }

            Size limit = row
                ? new Size(child.FixedWidth ?? double.PositiveInfinity, child.FixedHeight ?? Math.Max(0, inner.Height - margin.Top - margin.Bottom))
                : new Size(child.FixedWidth ?? Math.Max(0, inner.Width - margin.Left - margin.Right), child.FixedHeight ?? double.PositiveInfinity);

            child.Measure(limit);
            (double outerMain, double outerCross) = Outer(child, row);
            mains.Add(outerMain);
            crosses.Add(outerCross);
        }

        double main = 0;
        double cross = 0;

        foreach (List<int> line in Lines(mains, innerMain))
        {
            main = Math.Max(main, line.Sum(i => mains[i]));
            cross += line.Count == 0 ? 0 : line.Max(i => crosses[i]);
        }

        return row ? new Size(main, cross) : new Size(cross, main);
    }

    // Children of each line, by index. One line unless wrapping is on and the main size is known.
    private List<List<int>> Lines(IReadOnlyList<double> mains, double innerMain)
    {
        List<List<int>> lines = [[]];
        if (!Wraps || !double.IsFinite(innerMain))
        {
            lines[0].AddRange(Enumerable.Range(0, mains.Count));
            return lines;
        }

        double used = 0;

        for (int i = 0; i < mains.Count; i++)
        {
            if (lines[^1].Count > 0 && used + mains[i] > innerMain)
            {
                lines.Add([]);
                used = 0;
            }

            lines[^1].Add(i);
            used += mains[i];
        }

        return lines;
    }

    private void ArrangeFlow(Rect inner)
    {
        _justifyOffset = null;
        bool row = IsRow;
        List<NodeView> flow = [.. _children.Where(child => !child.IsAbsolute)];
        double innerMain = row ? inner.Width : inner.Height;
        double innerCross = row ? inner.Height : inner.Width;
        double crossStart = row ? inner.Y : inner.X;

        if (!Wraps)
        {
            ArrangeLine(flow, inner, crossStart, innerCross);
            return;
        }

        // A wrapping container stacks its lines along the cross axis, each as tall as its tallest child.
        (double Main, double Cross)[] outer = [.. flow.Select(child => Outer(child, row))];
        List<List<int>> indices = Lines([.. outer.Select(o => o.Main)], innerMain);
        List<List<NodeView>> lines = [.. indices.Select(line => line.Select(i => flow[i]).ToList())];
        double[] crossSizes = [.. indices.Select(line => line.Count == 0 ? 0 : line.Max(i => outer[i].Cross))];

        double free = innerCross - crossSizes.Sum();
        double offset = 0;
        double extra = 0;

        if (free > 0)
        {
            switch (Style("Align.AlignContent"))
            {
                case "Center":
                    offset = free / 2;
                    break;
                case "FlexEnd":
                    offset = free;
                    break;
                case "Stretch":
                    extra = free / lines.Count;
                    break;
            }
        }

        bool reverse = Style("Flex.Wrap") == "WrapReverse";
        double cursor = crossStart + offset;

        for (int i = 0; i < lines.Count; i++)
        {
            double size = crossSizes[i] + extra;

            // Reversed lines start from the cross end: the layout is mirrored inside the container.
            double position = reverse ? 2 * crossStart + innerCross - cursor - size : cursor;
            ArrangeLine(lines[i], inner, position, size);
            cursor += size;
        }
    }

    // Lays one line out along the main axis, its children placed in [crossOrigin, crossOrigin + crossExtent].
    private void ArrangeLine(List<NodeView> flow, Rect inner, double crossOrigin, double crossExtent)
    {
        bool row = IsRow;
        double[] sizes = new double[flow.Count];
        double innerMain = row ? inner.Width : inner.Height;
        double used = 0;
        double grow = 0;
        double shrink = 0;

        for (int i = 0; i < flow.Count; i++)
        {
            Thickness margin = flow[i].ResolvedMargin;
            sizes[i] = row ? flow[i].DesiredSize.Width : flow[i].DesiredSize.Height;
            used += sizes[i] + (row ? margin.Left + margin.Right : margin.Top + margin.Bottom);
            grow += Math.Max(0, flow[i].Number("Flex.Grow") ?? 0);
            shrink += Math.Max(0, flow[i].Number("Flex.Shrink") ?? 1) * sizes[i];
        }

        double free = innerMain - used;

        if (free > 0 && grow > 0)
        {
            for (int i = 0; i < flow.Count; i++)
                sizes[i] += free * Math.Max(0, flow[i].Number("Flex.Grow") ?? 0) / grow;
        }
        else if (free < 0 && shrink > 0)
        {
            for (int i = 0; i < flow.Count; i++)
                sizes[i] = Math.Max(0, sizes[i] + free * Math.Max(0, flow[i].Number("Flex.Shrink") ?? 1) * sizes[i] / shrink);
        }

        // Min and max sizes win over grow and shrink; what they leave goes to the justification.
        used = 0;
        for (int i = 0; i < flow.Count; i++)
        {
            Thickness margin = flow[i].ResolvedMargin;
            sizes[i] = row ? flow[i].ClampWidth(sizes[i]) : flow[i].ClampHeight(sizes[i]);
            used += sizes[i] + (row ? margin.Left + margin.Right : margin.Top + margin.Bottom);
        }

        free = innerMain - used;
        double offset = 0;
        double between = 0;

        if (free > 0)
        {
            switch (Style("Align.JustifyContent"))
            {
                case "Center":
                    offset = free / 2;
                    break;
                case "FlexEnd":
                    offset = free;
                    break;
                case "SpaceBetween" when flow.Count > 1:
                    between = free / (flow.Count - 1);
                    break;
                case "SpaceAround" when flow.Count > 0:
                    between = free / flow.Count;
                    offset = between / 2;
                    break;
            }
        }

        _justifyOffset ??= offset;
        string alignItems = Style("Align.AlignItems") ?? "Stretch";
        double cursor = (row ? inner.X : inner.Y) + offset;

        for (int i = 0; i < flow.Count; i++)
        {
            NodeView child = flow[i];
            Thickness margin = child.ResolvedMargin;
            double crossStart = row ? margin.Top : margin.Left;
            double crossEnd = row ? margin.Bottom : margin.Right;
            string align = child.Style("Align.AlignSelf") is { } self && self != "Auto" ? self : alignItems;
            bool crossFixed = (row ? child.FixedHeight : child.FixedWidth) != null;

            double crossSize = align == "Stretch" && !crossFixed
                ? Math.Max(0, crossExtent - crossStart - crossEnd)
                : row ? child.DesiredSize.Height : child.DesiredSize.Width;
            crossSize = row ? child.ClampHeight(crossSize) : child.ClampWidth(crossSize);

            double crossPosition = crossOrigin + align switch
            {
                "Center" => (crossExtent - crossSize - crossStart - crossEnd) / 2 + crossStart,
                "FlexEnd" => crossExtent - crossSize - crossEnd,
                _ => crossStart,
            };

            cursor += row ? margin.Left : margin.Top;
            child.Arrange(row
                ? new Rect(cursor, crossPosition, sizes[i], crossSize)
                : new Rect(crossPosition, cursor, crossSize, sizes[i]));
            cursor += sizes[i] + (row ? margin.Right : margin.Bottom) + between;
        }
    }

    // Desired size plus margins, along the main axis then across it.
    private static (double Main, double Cross) Outer(NodeView child, bool row)
    {
        Thickness margin = child.ResolvedMargin;
        double width = child.DesiredSize.Width + margin.Left + margin.Right;
        double height = child.DesiredSize.Height + margin.Top + margin.Bottom;
        return row ? (width, height) : (height, width);
    }

    // Without offsets, Yoga in UnityPlayer.dll leaves an absolute child at its margin plus the justification offset
    // along the main axis, ignoring the border and padding, and inside them across it. Center and end place its border
    // box against the parent's border box, margins ignored.
    private void ArrangeAbsolute(NodeView child, Size size, Rect box, Rect inner)
    {
        Thickness margin = child.ResolvedMargin;
        double? left = child.Length("Position.Left", box.Width);
        double? right = child.Length("Position.Right", box.Width);
        double? top = child.Length("Position.Top", box.Height);
        double? bottom = child.Length("Position.Bottom", box.Height);
        double width = child.FixedWidth ?? child.DesiredSize.Width;
        double height = child.FixedHeight ?? child.DesiredSize.Height;

        bool row = IsRow;
        string main = Style("Align.JustifyContent") ?? "FlexStart";
        string align = child.Style("Align.AlignSelf") is { } self && self != "Auto" ? self : Style("Align.AlignItems") ?? "Stretch";
        string cross = align == "Center" ? "Center" : (align == "FlexEnd") != (Style("Flex.Wrap") == "WrapReverse") ? "FlexEnd" : "FlexStart";
        double mainStart = _justifyOffset ?? 0;

        double x = left != null ? box.X + left.Value + margin.Left
            : right != null ? box.Right - right.Value - width - margin.Right
            : Place(row ? main : cross, size.Width, width, row ? mainStart + margin.Left : inner.X + margin.Left);

        double y = top != null ? box.Y + top.Value + margin.Top
            : bottom != null ? box.Bottom - bottom.Value - height - margin.Bottom
            : Place(row ? cross : main, size.Height, height, row ? inner.Y + margin.Top : mainStart + margin.Top);

        child.Arrange(new Rect(x, y, width, height));
    }

    private static double Place(string place, double outer, double self, double start)
    {
        return place switch
        {
            "Center" => (outer - self) / 2,
            "FlexEnd" => outer - self,
            _ => start,
        };
    }

    private void ArrangeText(Rect inner)
    {
        string anchor = Style("Text.Align") ?? "UpperLeft";
        double height = Math.Min(_text!.DesiredSize.Height, inner.Height);
        double y = anchor.StartsWith("Middle") ? (inner.Height - height) / 2 : anchor.StartsWith("Lower") ? inner.Height - height : 0;
        _text.Arrange(new Rect(inner.X, inner.Y + y, inner.Width, height));
    }

    // Scale, then rotation, then translation, around the transform origin, like UI Toolkit. Percents of the
    // translation and the origin refer to the element's own size.
    private void UpdateTransform(Size size)
    {
        double angle = Number("Transform.Rotate") ?? 0;
        float scaleX = 1;
        float scaleY = 1;
        if (Style("Transform.Scale") is string scale && StyleCatalog.TryParseNumberPair(scale, out float x, out float y))
            (scaleX, scaleY) = (x, y);

        (double translateX, double translateY) = Pair("Transform.Translate", size) ?? (0, 0);
        (double originX, double originY) = Pair("Transform.TransformOrigin", size) ?? (size.Width / 2, size.Height / 2);

        Matrix matrix = Matrix.CreateScale(scaleX, scaleY) * Matrix.CreateRotation(angle * Math.PI / 180) * Matrix.CreateTranslation(translateX, translateY);

        if (matrix.IsIdentity)
            RenderTransform = null;
        else if (RenderTransform is not MatrixTransform current || current.Matrix != matrix)
            RenderTransform = new MatrixTransform(matrix);

        RelativePoint origin = new(originX, originY, RelativeUnit.Absolute);
        if (RenderTransformOrigin != origin)
            RenderTransformOrigin = origin;
    }

    // Border plus padding.
    private Thickness Inset(double width)
    {
        Thickness border = BorderThickness;
        return new Thickness(
            border.Left + (Length("Spacing.PaddingLeft", width) ?? 0),
            border.Top + (Length("Spacing.PaddingTop", width) ?? 0),
            border.Right + (Length("Spacing.PaddingRight", width) ?? 0),
            border.Bottom + (Length("Spacing.PaddingBottom", width) ?? 0));
    }

    // Percent margins resolve against the parent's width, like UI Toolkit.
    public Thickness MarginOf(double parentWidth)
    {
        return new Thickness(
            Length("Spacing.MarginLeft", parentWidth) ?? 0,
            Length("Spacing.MarginTop", parentWidth) ?? 0,
            Length("Spacing.MarginRight", parentWidth) ?? 0,
            Length("Spacing.MarginBottom", parentWidth) ?? 0);
    }

    private static Rect Deflate(Rect rect, Thickness thickness)
    {
        return new Rect(
            rect.X + thickness.Left,
            rect.Y + thickness.Top,
            Math.Max(0, rect.Width - thickness.Left - thickness.Right),
            Math.Max(0, rect.Height - thickness.Top - thickness.Bottom));
    }

    // --- Painting ---

    private double Side(string side)
    {
        return Math.Max(0, Number($"Border.{side}Width") ?? Number("Border.Width") ?? 0);
    }

    // Top-left, top-right, bottom-right, bottom-left: each corner on its own or Border.Radius, like UI Toolkit. A percent
    // is of the width across and of the height down, so corners can be elliptic, and each axis stops at half the box.
    private Size[] Radii(Size size)
    {
        Size Corner(string corner)
        {
            if (!TryRadius($"Border.{corner}Radius", out LengthValue radius) && !TryRadius("Border.Radius", out radius))
                return default;

            double x = radius.IsPercent ? size.Width * radius.Value / 100 : radius.Value;
            double y = radius.IsPercent ? size.Height * radius.Value / 100 : radius.Value;
            return new Size(Math.Clamp(x, 0, size.Width / 2), Math.Clamp(y, 0, size.Height / 2));
        }

        return [Corner("TopLeft"), Corner("TopRight"), Corner("BottomRight"), Corner("BottomLeft")];
    }

    private bool TryRadius(string member, out LengthValue radius)
    {
        radius = default;
        return Style(member) is { } raw && StyleCatalog.TryParseLength(raw, out radius) && !radius.IsAuto;
    }

    // Inside the border, each corner loses the width of its two sides, one per axis.
    private static Size[] InnerRadii(Size[] radii, Thickness border)
    {
        static Size Inner(Size radius, double x, double y)
        {
            return new Size(Math.Max(0, radius.Width - x), Math.Max(0, radius.Height - y));
        }

        return
        [
            Inner(radii[0], border.Left, border.Top),
            Inner(radii[1], border.Right, border.Top),
            Inner(radii[2], border.Right, border.Bottom),
            Inner(radii[3], border.Left, border.Bottom),
        ];
    }

    // The area of one side: from its two outer corners along the corner diagonals (outer corner towards the inner
    // corner, extended past it so a large rounded corner stays covered), until the diagonals meet or reach the middle.
    // width is the side's own width, depth the box size across it; sum and length are the two neighbor widths and the
    // side's length, which give where the diagonals meet.
    private static Point[] Wedge(Point a, Vector towardsA, Point b, Vector towardsB, double width, double depth, double sum, double length)
    {
        if (width <= 0)
            return [];

        double meet = sum > 0 ? width * length / sum : double.PositiveInfinity;
        double scale = Math.Min(depth / 2, meet) / width;
        return [a, b, b + towardsB * scale, a + towardsA * scale];
    }

    private void DrawSide(DrawingContext context, Geometry ring, string side, double width, Point[] wedge)
    {
        if (width <= 0 || (ColorOf($"Border.{side}Color") ?? ColorOf("Border.Color")) is not Color color)
            return;

        Geometry part = new CombinedGeometry(GeometryCombineMode.Intersect, ring, new PolylineGeometry(wedge, true));
        context.DrawGeometry(new SolidColorBrush(color), null, part);
    }

    // Radii in the order of Radii, each axis kept within half the rectangle.
    private static StreamGeometry Rounded(Rect rect, Size[] radii)
    {
        Size Fit(Size radius)
        {
            return new Size(Math.Min(radius.Width, rect.Width / 2), Math.Min(radius.Height, rect.Height / 2));
        }

        (Size topLeft, Size topRight, Size bottomRight, Size bottomLeft) = (Fit(radii[0]), Fit(radii[1]), Fit(radii[2]), Fit(radii[3]));

        StreamGeometry geometry = new();
        using StreamGeometryContext path = geometry.Open();
        path.BeginFigure(new Point(rect.Left + topLeft.Width, rect.Top), true);
        path.LineTo(new Point(rect.Right - topRight.Width, rect.Top));
        Arc(path, new Point(rect.Right, rect.Top + topRight.Height), topRight);
        path.LineTo(new Point(rect.Right, rect.Bottom - bottomRight.Height));
        Arc(path, new Point(rect.Right - bottomRight.Width, rect.Bottom), bottomRight);
        path.LineTo(new Point(rect.Left + bottomLeft.Width, rect.Bottom));
        Arc(path, new Point(rect.Left, rect.Bottom - bottomLeft.Height), bottomLeft);
        path.LineTo(new Point(rect.Left, rect.Top + topLeft.Height));
        Arc(path, new Point(rect.Left + topLeft.Width, rect.Top), topLeft);
        path.EndFigure(true);
        return geometry;
    }

    private static void Arc(StreamGeometryContext path, Point end, Size radius)
    {
        if (radius is { Width: > 0, Height: > 0 })
            path.ArcTo(end, radius, 0, false, SweepDirection.Clockwise);
        else
            path.LineTo(end);
    }

    // --- Text ---

    private Control CreateText()
    {
        string content = Node.Text ?? "";
        double paragraphSpacing = Math.Max(0, Spacing("Text.ParagraphSpacing"));

        // Paragraphs stacked with the spacing between them, as UI Toolkit adds it after each line break.
        Control text = TextBlockOf(content);
        if (paragraphSpacing > 0 && content.Contains('\n'))
        {
            StackPanel paragraphs = new() { Spacing = paragraphSpacing };
            paragraphs.Children.AddRange(content.Split('\n').Select(TextBlockOf));
            text = paragraphs;
        }

        if (Style("Text.TextShadow") is string raw && StyleCatalog.TryParseShadow(raw, out ShadowValue shadow))
        {
            text.Effect = new DropShadowEffect
            {
                OffsetX = shadow.X,
                OffsetY = shadow.Y,
                BlurRadius = shadow.Blur,
                Color = shadow.Color,
                Opacity = 1,
            };
        }

        if (_hidden)
            text.Opacity = 0;

        return text;
    }

    private TextBlock TextBlockOf(string content)
    {
        string anchor = Style("Text.Align") ?? "UpperLeft";
        string style = Style("Text.FontStyle") ?? "Normal";
        bool bold = style.Contains("Bold");
        bool noWrap = Style("Text.Wrap") == "NoWrap";
        double fontSize = RenderedFontSize;

        // The face of the font carries its own weight and slant; Bold and Italic are synthesized on top, like TextCore.
        Color color = ColorOf("Text.Color") ?? StyleCatalog.DefaultTextColor;
        TextBlock text = new()
        {
            FontFamily = StyleCatalog.FontFamilyOf(Font),
            FontSize = fontSize,
            Foreground = new SolidColorBrush(color),
            TextWrapping = noWrap ? TextWrapping.NoWrap : TextWrapping.Wrap,
            TextAlignment = anchor.EndsWith("Center") ? TextAlignment.Center : anchor.EndsWith("Right") ? TextAlignment.Right : TextAlignment.Left,
            FontStyle = style.Contains("Italic") ? FontStyle.Italic : FontStyle.Normal,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            LetterSpacing = Spacing("Text.LetterSpacing") + (bold ? StyleCatalog.BoldSpacing * fontSize / 100 : 0),

            // UI Toolkit only shows the ellipsis on a single line clipped by its element.
            TextTrimming = Style("Text.Overflow") == "Ellipsis" && noWrap && ClipToBounds ? TextTrimming.CharacterEllipsis : TextTrimming.None,
        };

        // Negative word spacing is not previewed.
        text.Inlines = [];
        RichText.Fill(text.Inlines, content, fontSize, color, Math.Max(0, Spacing("Text.WordSpacing")));
        return text;
    }

    // DisplayKit sends the font of an element with any of its text styles, the default font when unset: an element that
    // sets a text style no longer inherits its parent's font.
    private string Font
    {
        get
        {
            if (Node.Styles.GetValueOrDefault("Text.Font") is { } font)
                return font;

            Targets target = StyleCatalog.TargetOf(Node.Kind);
            bool setsText = Node.Styles.Keys.Any(member => member.StartsWith("Text.", StringComparison.Ordinal)
                && StyleCatalog.Find(member) is { } property && property.Targets.HasFlag(target));

            return setsText ? "Default" : _parent?.Font ?? "Default";
        }
    }

    // Its own size, in pixels or percent of the parent's, else the parent's, else the theme's.
    private double FontSize
    {
        get
        {
            double inherited = _parent?.FontSize ?? StyleCatalog.DefaultFontSize;
            if (!Node.Styles.TryGetValue("Text.FontSize", out string? raw) || !StyleCatalog.TryParseLength(raw, out LengthValue size) || size.IsAuto)
                return inherited;

            double value = size.IsPercent ? inherited * size.Value / 100 : size.Value;
            return value > 0 ? value : inherited;
        }
    }

    // TextCore renders at a whole number of screen pixels.
    private double RenderedFontSize => Math.Max(1, Math.Round(FontSize * field, MidpointRounding.AwayFromZero)) / field;

    // TextCore reads letter, word and paragraph spacing in hundredths of the font size, whatever the unit.
    private double Spacing(string member)
    {
        return Style(member) is { } raw && StyleCatalog.TryParseLength(raw, out LengthValue spacing) && !spacing.IsAuto
            ? spacing.Value * RenderedFontSize / 100
            : 0;
    }

    // --- Styles ---

    // A style not set here comes from the game's default theme for a text, else from the nearest ancestor that sets
    // it when it is inherited, like in UI Toolkit.
    private string? Style(string member)
    {
        return Node.Styles.GetValueOrDefault(member)
            ?? (Node.Kind == NodeKind.Text ? StyleCatalog.TextDefault(member) : null)
            ?? (StyleCatalog.IsInherited(member) ? _parent?.Style(member) : null);
    }

    private float? Number(string member)
    {
        return Style(member) is { } raw && StyleCatalog.TryParseNumber(raw, out float value) ? value : null;
    }

    // Null when unset, auto, invalid, or a percent of an unknown size.
    private double? Length(string member, double basis)
    {
        if (Style(member) is not { } raw || !StyleCatalog.TryParseLength(raw, out LengthValue length) || length.IsAuto)
            return null;

        if (!length.IsPercent)
            return length.Value;

        return double.IsFinite(basis) ? basis * length.Value / 100 : null;
    }

    // Percents of x refer to the width, of y to the height.
    private (double X, double Y)? Pair(string member, Size size)
    {
        if (Style(member) is not string raw || !StyleCatalog.TryParseLengthPair(raw, out LengthValue x, out LengthValue y))
            return null;

        return (x.IsPercent ? size.Width * x.Value / 100 : x.Value, y.IsPercent ? size.Height * y.Value / 100 : y.Value);
    }

    private double Clamp(double value, string min, string max, double? basis)
    {
        if (Length(max, basis ?? double.NaN) is double maximum)
            value = Math.Min(value, maximum);

        if (Length(min, basis ?? double.NaN) is double minimum)
            value = Math.Max(value, minimum);

        return value;
    }

    private Color? ColorOf(string member)
    {
        return Style(member) is { } raw && Color.TryParse(raw, out Color color) ? color : null;
    }

    // Holds the children of a clipping box, so its clip leaves the box's own background and border alone. Spans the box:
    // the box measures and places the children itself.
    private sealed class ChildClip : Control
    {
        public void Add(Control child)
        {
            VisualChildren.Add(child);
            LogicalChildren.Add(child);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            return default;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            return finalSize;
        }
    }
}

/// <summary>
/// Guide grid over the preview: a line every tenth of the screen, the center lines stronger.
/// </summary>
internal sealed class GuideGrid : Control
{
    public const int Divisions = 10;

    private static readonly IBrush Minor = new SolidColorBrush(Color.Parse("#40FFFFFF"));
    private static readonly IBrush Center = new SolidColorBrush(Color.Parse("#A6FF4FD1"));

    public GuideGrid()
    {
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        // Lines stay one screen pixel thin whatever the preview zoom.
        double scale = TopLevel.GetTopLevel(this) is Visual top && this.TransformToVisual(top) is { M11: > 0 } matrix ? matrix.M11 : 1;
        Pen minor = new(Minor, 1 / scale);
        Pen center = new(Center, 1.5 / scale);
        double width = Bounds.Width;
        double height = Bounds.Height;

        for (int i = 1; i < Divisions; i++)
        {
            Pen pen = i * 2 == Divisions ? center : minor;
            double x = width * i / Divisions;
            double y = height * i / Divisions;
            context.DrawLine(pen, new Point(x, 0), new Point(x, height));
            context.DrawLine(pen, new Point(0, y), new Point(width, y));
        }
    }
}

/// <summary>
/// Plain backdrop with a grid every 100 layout units and rulers along the top and left edges, graduated every 10.
/// </summary>
internal sealed class ReferenceBackdrop : Control
{
    private const int Step = 10;

    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#3A3F47"));
    private static readonly IBrush Line = new SolidColorBrush(Color.Parse("#1FFFFFFF"));
    private static readonly IBrush Tick = new SolidColorBrush(Color.Parse("#80FFFFFF"));
    private static readonly IBrush Label = new SolidColorBrush(Color.Parse("#B3FFFFFF"));
    private static readonly Typeface LabelFace = new(StyleCatalog.FontFamilyOf("Default"));

    public ReferenceBackdrop()
    {
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        // Lines, ticks and labels keep their screen size whatever the preview zoom.
        double scale = TopLevel.GetTopLevel(this) is Visual top && this.TransformToVisual(top) is { M11: > 0 } matrix ? matrix.M11 : 1;
        double width = Bounds.Width;
        double height = Bounds.Height;
        Pen line = new(Line, 1 / scale);
        Pen tick = new(Tick, 1 / scale);

        context.FillRectangle(Fill, new Rect(Bounds.Size));

        for (int i = 0; i <= Math.Max(width, height); i += Step)
        {
            double length = (i % 100 == 0 ? 14 : i % 50 == 0 ? 9 : 5) / scale;

            if (i <= width)
            {
                if (i % 100 == 0)
                    context.DrawLine(line, new Point(i, 0), new Point(i, height));

                context.DrawLine(tick, new Point(i, 0), new Point(i, length));
            }

            if (i <= height)
            {
                if (i % 100 == 0)
                    context.DrawLine(line, new Point(0, i), new Point(width, i));

                context.DrawLine(tick, new Point(0, i), new Point(length, i));
            }

            if (i % 100 != 0 || i == 0)
                continue;

            // Labels that would run past the edge are left out.
            double offset = 16 / scale;
            FormattedText label = Text(i, scale);
            if (i + 3 / scale + label.Width <= width)
                context.DrawText(label, new Point(i + 3 / scale, offset - 2 / scale));

            if (i + 2 / scale + label.Height <= height)
                context.DrawText(label, new Point(offset, i + 2 / scale));
        }
    }

    private static FormattedText Text(int value, double scale)
    {
        return new FormattedText(value.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, LabelFace, 11 / scale, Label);
    }
}
