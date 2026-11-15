using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
    private readonly List<NodeView> _children = [];

    // Visibility is inherited, like in UI Toolkit: a child can set Visible again.
    private readonly bool _hidden;

    public NodeView(ViewNode node, NodeView? parent = null)
    {
        Node = node;
        _parent = parent;
        _hidden = Style("Display.Visibility") is string visibility ? visibility == "Hidden" : parent?._hidden ?? false;

        Opacity = Number("Display.Opacity") is float opacity ? Math.Clamp(opacity, 0, 1) : 1;
        ClipToBounds = Style("Display.Overflow") == "Hidden";

        if (node.Kind == NodeKind.Text)
        {
            _text = CreateText();
            VisualChildren.Add(_text);
            LogicalChildren.Add(_text);
        }

        foreach (ViewNode child in node.Children)
        {
            NodeView view = new(child, this);
            _children.Add(view);
            VisualChildren.Add(view);
            LogicalChildren.Add(view);
        }
    }

    public ViewNode Node { get; }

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
            if (child.Find(node) is NodeView view)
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
                ArrangeAbsolute(child, paddingBox, inner);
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

        CornerRadius radii = Radii(bounds.Size);
        Geometry outer = Rounded(bounds, radii);

        if (ColorOf("Background.Color") is Color fill)
            context.DrawGeometry(new SolidColorBrush(fill), null, outer);

        Thickness border = BorderThickness;
        if (border == default)
            return;

        Rect inside = Deflate(bounds, border);
        CornerRadius insideRadii = new(
            Math.Max(0, radii.TopLeft - Math.Max(border.Left, border.Top)),
            Math.Max(0, radii.TopRight - Math.Max(border.Right, border.Top)),
            Math.Max(0, radii.BottomRight - Math.Max(border.Right, border.Bottom)),
            Math.Max(0, radii.BottomLeft - Math.Max(border.Left, border.Bottom)));

        // Each side is the border ring cut by its wedge, so sides of different colors meet on the corner diagonals like
        // in UI Toolkit.
        Geometry ring = new CombinedGeometry(GeometryCombineMode.Exclude, outer, Rounded(inside, insideRadii));
        (double l, double t, double r, double b) = (border.Left, border.Top, border.Right, border.Bottom);
        double w = bounds.Width;
        double h = bounds.Height;

        DrawSide(context, ring, "Top", t, Wedge(bounds.TopLeft, new Vector(l, t), bounds.TopRight, new Vector(-r, t), t, h, l + r, w));
        DrawSide(context, ring, "Bottom", b, Wedge(bounds.BottomRight, new Vector(-r, -b), bounds.BottomLeft, new Vector(l, -b), b, h, l + r, w));
        DrawSide(context, ring, "Left", l, Wedge(bounds.BottomLeft, new Vector(l, -b), bounds.TopLeft, new Vector(l, t), l, w, t + b, h));
        DrawSide(context, ring, "Right", r, Wedge(bounds.TopRight, new Vector(-r, t), bounds.BottomRight, new Vector(-r, -b), r, w, t + b, h));
    }

    // --- Layout ---

    // Absolute children are placed in the padding box, flow children in the inner (content) box.
    private Size MeasureChildren(Size inner, Size box)
    {
        bool row = IsRow;
        double innerMain = row ? inner.Width : inner.Height;
        List<double> mains = [];
        List<double> crosses = [];

        foreach (NodeView child in _children)
        {
            child.ParentWidth = child.IsAbsolute ? box.Width : inner.Width;
            child.SizeBasis = inner;
            Thickness margin = child.ResolvedMargin;
            child.FixedWidth = child.Length("Size.Width", inner.Width);
            child.FixedHeight = child.Length("Size.Height", inner.Height);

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

        string alignItems = Style("Align.AlignItems") ?? "Stretch";
        double cursor = (row ? inner.X : inner.Y) + offset;

        for (int i = 0; i < flow.Count; i++)
        {
            NodeView child = flow[i];
            Thickness margin = child.ResolvedMargin;
            double crossStart = row ? margin.Top : margin.Left;
            double crossEnd = row ? margin.Bottom : margin.Right;
            string align = child.Style("Align.AlignSelf") is string self && self != "Auto" ? self : alignItems;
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

    private static void ArrangeAbsolute(NodeView child, Rect box, Rect inner)
    {
        Thickness margin = child.ResolvedMargin;
        double? left = child.Length("Position.Left", box.Width);
        double? right = child.Length("Position.Right", box.Width);
        double? top = child.Length("Position.Top", box.Height);
        double? bottom = child.Length("Position.Bottom", box.Height);
        double width = child.FixedWidth ?? child.DesiredSize.Width;
        double height = child.FixedHeight ?? child.DesiredSize.Height;

        double x = left != null ? box.X + left.Value + margin.Left
            : right != null ? box.Right - right.Value - width - margin.Right
            : inner.X + margin.Left;

        double y = top != null ? box.Y + top.Value + margin.Top
            : bottom != null ? box.Bottom - bottom.Value - height - margin.Bottom
            : inner.Y + margin.Top;

        child.Arrange(new Rect(x, y, width, height));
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

    // Each corner on its own or Border.Radius, at most half the shorter side. Percents refer to the shorter side.
    private CornerRadius Radii(Size size)
    {
        double basis = Math.Min(size.Width, size.Height);

        double Corner(string corner)
        {
            double radius = Length($"Border.{corner}Radius", basis) ?? Length("Border.Radius", basis) ?? 0;
            return Math.Clamp(radius, 0, basis / 2);
        }

        return new CornerRadius(Corner("TopLeft"), Corner("TopRight"), Corner("BottomRight"), Corner("BottomLeft"));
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

    private static StreamGeometry Rounded(Rect rect, CornerRadius radii)
    {
        double limit = Math.Min(rect.Width, rect.Height) / 2;
        double topLeft = Math.Min(radii.TopLeft, limit);
        double topRight = Math.Min(radii.TopRight, limit);
        double bottomRight = Math.Min(radii.BottomRight, limit);
        double bottomLeft = Math.Min(radii.BottomLeft, limit);

        StreamGeometry geometry = new();
        using StreamGeometryContext path = geometry.Open();
        path.BeginFigure(new Point(rect.Left + topLeft, rect.Top), true);
        path.LineTo(new Point(rect.Right - topRight, rect.Top));
        Arc(path, new Point(rect.Right, rect.Top + topRight), topRight);
        path.LineTo(new Point(rect.Right, rect.Bottom - bottomRight));
        Arc(path, new Point(rect.Right - bottomRight, rect.Bottom), bottomRight);
        path.LineTo(new Point(rect.Left + bottomLeft, rect.Bottom));
        Arc(path, new Point(rect.Left, rect.Bottom - bottomLeft), bottomLeft);
        path.LineTo(new Point(rect.Left, rect.Top + topLeft));
        Arc(path, new Point(rect.Left + topLeft, rect.Top), topLeft);
        path.EndFigure(true);
        return geometry;
    }

    private static void Arc(StreamGeometryContext path, Point end, double radius)
    {
        if (radius > 0)
            path.ArcTo(end, new Size(radius, radius), 0, false, SweepDirection.Clockwise);
    }

    // --- Text ---

    private Control CreateText()
    {
        string content = Node.Text ?? "";
        double paragraphSpacing = Math.Max(0, Length("Text.ParagraphSpacing", 0) ?? 0);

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
        string font = Style("Text.Font") ?? "Default";
        string anchor = Style("Text.Align") ?? "UpperLeft";
        string style = Style("Text.FontStyle") ?? "Normal";
        bool noWrap = Style("Text.Wrap") == "NoWrap";

        TextBlock text = new()
        {
            FontSize = Length("Text.FontSize", 0) is double size && size > 0 ? size : StyleCatalog.DefaultFontSize,
            Foreground = new SolidColorBrush(ColorOf("Text.Color") ?? StyleCatalog.DefaultTextColor),
            TextWrapping = noWrap ? TextWrapping.NoWrap : TextWrapping.Wrap,
            TextAlignment = anchor.EndsWith("Center") ? TextAlignment.Center : anchor.EndsWith("Right") ? TextAlignment.Right : TextAlignment.Left,
            FontStyle = font.Contains("Italic") || style.Contains("Italic") ? FontStyle.Italic : FontStyle.Normal,
            LetterSpacing = Length("Text.LetterSpacing", 0) ?? 0,
            FontWeight = style.Contains("Bold") || font.Contains("Bold") ? FontWeight.Bold
                : font.Contains("Thin") ? FontWeight.Thin
                : font.Contains("Light") ? FontWeight.Light
                : font.Contains("Medium") ? FontWeight.Medium
                : FontWeight.Normal,

            // UI Toolkit only shows the ellipsis on a single line clipped by its element.
            TextTrimming = Style("Text.Overflow") == "Ellipsis" && noWrap && ClipToBounds ? TextTrimming.CharacterEllipsis : TextTrimming.None,
        };

        if (font.Contains("Mono"))
            text.FontFamily = new FontFamily("Consolas, Courier New, monospace");

        // Word spacing: a spacer after each space. Negative values are not previewed.
        double wordSpacing = Length("Text.WordSpacing", 0) ?? 0;
        if (wordSpacing <= 0)
        {
            text.Text = content;
            return text;
        }

        string[] words = content.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            if (i > 0)
            {
                text.Inlines!.Add(new Run(" "));
                text.Inlines.Add(new InlineUIContainer(new Border { Width = wordSpacing, Height = 1 }));
            }

            text.Inlines!.Add(new Run(words[i]));
        }

        return text;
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
        return Style(member) is string raw && StyleCatalog.TryParseNumber(raw, out float value) ? value : null;
    }

    // Null when unset, auto, invalid, or a percent of an unknown size.
    private double? Length(string member, double basis)
    {
        if (Style(member) is not string raw || !StyleCatalog.TryParseLength(raw, out LengthValue length) || length.IsAuto)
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
        return Style(member) is string raw && Color.TryParse(raw, out Color color) ? color : null;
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
        double scale = TopLevel.GetTopLevel(this) is Visual top && this.TransformToVisual(top) is Matrix matrix && matrix.M11 > 0 ? matrix.M11 : 1;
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
