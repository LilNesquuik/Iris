using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// Preview of one node. Lays its children out like UI Toolkit (single-line flexbox, absolute placement) and paints
/// its background and border, so the preview matches the game closely without running it.
/// </summary>
internal sealed class NodeView : Control
{
    private readonly TextBlock? _text;
    private readonly List<NodeView> _children = [];

    public NodeView(ViewNode node)
    {
        Node = node;

        Opacity = Number("Display.Opacity") is float opacity ? Math.Clamp(opacity, 0, 1) : 1;
        ClipToBounds = Style("Display.Overflow") == "Hidden";

        // Around the center, like UI Toolkit's default transform origin; the layout ignores it.
        if (Number("Transform.Rotate") is float angle && angle != 0)
            RenderTransform = new RotateTransform(angle);

        if (node.Kind == NodeKind.Text)
        {
            _text = CreateText();
            VisualChildren.Add(_text);
            LogicalChildren.Add(_text);
        }

        foreach (ViewNode child in node.Children)
        {
            NodeView view = new(child);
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

    public IReadOnlyList<NodeView> ChildViews => _children;

    public bool IsAbsolute => Style("Position.Position") == "Absolute";

    public bool IsRow => Style("Flex.Direction") == "Row";

    /// <summary>
    /// Inside the border, in local coordinates: where absolute children are pinned.
    /// </summary>
    public Rect PaddingRect => new Rect(Bounds.Size).Deflate(BorderWidth);

    /// <summary>
    /// Inside the border and padding, in local coordinates: where flow children are laid out.
    /// </summary>
    public Rect ContentRect => new Rect(Bounds.Size).Deflate(Inset(ParentWidth ?? Bounds.Width));

    private double BorderWidth => Math.Max(0, Number("Border.Width") ?? 0);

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

    protected override Size MeasureOverride(Size availableSize)
    {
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
            double border = 2 * BorderWidth;
            content = MeasureChildren(inner, new Size(Math.Max(0, availableSize.Width - border), Math.Max(0, availableSize.Height - border)));
        }

        double width = FixedWidth ?? content.Width + inset.Left + inset.Right;
        if (Length("Size.MinWidth", ParentWidth ?? availableSize.Width) is double minWidth)
            width = Math.Max(width, minWidth);

        return new Size(width, FixedHeight ?? content.Height + inset.Top + inset.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Rect paddingBox = new Rect(finalSize).Deflate(BorderWidth);
        Rect inner = new Rect(finalSize).Deflate(Inset(ParentWidth ?? finalSize.Width));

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
        double radius = Math.Min(Length("Border.Radius", Math.Min(bounds.Width, bounds.Height)) ?? 0, Math.Min(bounds.Width, bounds.Height) / 2);

        if (ColorOf("Background.Color") is Color fill)
            context.DrawRectangle(new SolidColorBrush(fill), null, bounds, radius, radius);

        double border = BorderWidth;
        if (border > 0 && ColorOf("Border.Color") is Color stroke)
            context.DrawRectangle(null, new Pen(new SolidColorBrush(stroke), border), bounds.Deflate(border / 2), radius, radius);
    }

    // --- Layout ---

    // Absolute children are placed in the padding box, flow children in the inner (content) box.
    private Size MeasureChildren(Size inner, Size box)
    {
        bool row = Style("Flex.Direction") == "Row";
        double main = 0;
        double cross = 0;

        foreach (NodeView child in _children)
        {
            Thickness margin = child.MarginOf(inner.Width);
            child.ParentWidth = child.IsAbsolute ? box.Width : inner.Width;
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

            Size limit = row
                ? new Size(child.FixedWidth ?? double.PositiveInfinity, child.FixedHeight ?? Math.Max(0, inner.Height - margin.Top - margin.Bottom))
                : new Size(child.FixedWidth ?? Math.Max(0, inner.Width - margin.Left - margin.Right), child.FixedHeight ?? double.PositiveInfinity);

            child.Measure(limit);
            Size desired = child.DesiredSize;

            if (row)
            {
                main += desired.Width + margin.Left + margin.Right;
                cross = Math.Max(cross, desired.Height + margin.Top + margin.Bottom);
            }
            else
            {
                main += desired.Height + margin.Top + margin.Bottom;
                cross = Math.Max(cross, desired.Width + margin.Left + margin.Right);
            }
        }

        return row ? new Size(main, cross) : new Size(cross, main);
    }

    private void ArrangeFlow(Rect inner)
    {
        bool row = Style("Flex.Direction") == "Row";
        List<NodeView> flow = [.. _children.Where(child => !child.IsAbsolute)];
        double[] sizes = new double[flow.Count];
        double innerMain = row ? inner.Width : inner.Height;
        double innerCross = row ? inner.Height : inner.Width;
        double used = 0;
        double grow = 0;
        double shrink = 0;

        for (int i = 0; i < flow.Count; i++)
        {
            Thickness margin = flow[i].MarginOf(inner.Width);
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

            free = 0;
        }
        else if (free < 0 && shrink > 0)
        {
            for (int i = 0; i < flow.Count; i++)
                sizes[i] = Math.Max(0, sizes[i] + free * Math.Max(0, flow[i].Number("Flex.Shrink") ?? 1) * sizes[i] / shrink);

            free = 0;
        }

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
            Thickness margin = child.MarginOf(inner.Width);
            double crossStart = row ? margin.Top : margin.Left;
            double crossEnd = row ? margin.Bottom : margin.Right;
            string align = child.Style("Align.AlignSelf") is string self && self != "Auto" ? self : alignItems;
            bool crossFixed = (row ? child.FixedHeight : child.FixedWidth) != null;

            double crossSize = align == "Stretch" && !crossFixed
                ? Math.Max(0, innerCross - crossStart - crossEnd)
                : row ? child.DesiredSize.Height : child.DesiredSize.Width;

            double crossPosition = (row ? inner.Y : inner.X) + align switch
            {
                "Center" => (innerCross - crossSize - crossStart - crossEnd) / 2 + crossStart,
                "FlexEnd" => innerCross - crossSize - crossEnd,
                _ => crossStart,
            };

            cursor += row ? margin.Left : margin.Top;
            child.Arrange(row
                ? new Rect(cursor, crossPosition, sizes[i], crossSize)
                : new Rect(crossPosition, cursor, crossSize, sizes[i]));
            cursor += sizes[i] + (row ? margin.Right : margin.Bottom) + between;
        }
    }

    private static void ArrangeAbsolute(NodeView child, Rect box, Rect inner)
    {
        Thickness margin = child.MarginOf(box.Width);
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

    // Border plus padding.
    private Thickness Inset(double width)
    {
        double border = BorderWidth;
        return new Thickness(
            border + (Length("Spacing.PaddingLeft", width) ?? 0),
            border + (Length("Spacing.PaddingTop", width) ?? 0),
            border + (Length("Spacing.PaddingRight", width) ?? 0),
            border + (Length("Spacing.PaddingBottom", width) ?? 0));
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

    private TextBlock CreateText()
    {
        string font = Style("Text.Font") ?? "Default";
        string anchor = Style("Text.Align") ?? "UpperLeft";
        string style = Style("Text.FontStyle") ?? "Normal";

        Color color = ColorOf("Text.Color") ?? Colors.White;
        TextBlock text = new()
        {
            FontSize = Length("Text.FontSize", 0) is double size && size > 0 ? size : 18,
            Foreground = new SolidColorBrush(color),
            TextWrapping = Style("Text.Wrap") == "NoWrap" ? TextWrapping.NoWrap : TextWrapping.Wrap,
            TextAlignment = anchor.EndsWith("Center") ? TextAlignment.Center : anchor.EndsWith("Right") ? TextAlignment.Right : TextAlignment.Left,
            FontStyle = font.Contains("Italic") || style.Contains("Italic") ? FontStyle.Italic : FontStyle.Normal,
            LetterSpacing = Length("Text.LetterSpacing", 0) ?? 0,
            FontWeight = style.Contains("Bold") || font.Contains("Bold") ? FontWeight.Bold
                : font.Contains("Thin") ? FontWeight.Thin
                : font.Contains("Light") ? FontWeight.Light
                : font.Contains("Medium") ? FontWeight.Medium
                : FontWeight.Normal,
        };

        if (font.Contains("Mono"))
            text.FontFamily = new FontFamily("Consolas, Courier New, monospace");

        text.Inlines = [];
        RichText.Fill(text.Inlines, Node.Text ?? "", text.FontSize, color);
        return text;
    }

    // --- Styles ---

    private string? Style(string member)
    {
        return Node.Styles.GetValueOrDefault(member);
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
