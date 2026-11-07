using DisplayKit.Elements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Iris.Example.Views;

/// <summary>
/// Shared look of the sample views.
/// </summary>
internal static class ViewStyle
{
    public static readonly Color Background = new(0.05f, 0.05f, 0.08f, 0.75f);
    public static readonly Color Text = new(0.95f, 0.95f, 0.95f, 1f);
    public static readonly Color Muted = new(1f, 1f, 1f, 0.15f);
    public static readonly Color Healthy = new(0.3f, 0.85f, 0.4f, 1f);
    public static readonly Color Critical = new(0.9f, 0.25f, 0.2f, 1f);
    public static readonly Color Scp = new(0.85f, 0.15f, 0.15f, 1f);

    /// <summary>
    /// Makes <paramref name="canvas"/> fill the screen, so its children can be anchored with absolute positions.
    /// </summary>
    public static void FillScreen(DisplayCanvas canvas)
    {
        canvas.Flex.Grow = 1;
    }

    /// <summary>
    /// Adds a rounded, translucent box to <paramref name="parent"/>, absolutely positioned when offsets are given.
    /// </summary>
    public static DisplayElement AddPanel(DisplayCanvas parent, float? top = null, float? bottom = null, float? left = null, float? right = null)
    {
        DisplayElement panel = parent.AddElement();
        panel.Background.Color = Background;
        panel.Border.Radius = 8;
        panel.Spacing.Padding = 10;

        if (top == null && bottom == null && left == null && right == null)
            return panel;

        panel.Position.Position = Position.Absolute;

        if (top != null)
            panel.Position.Top = top.Value;

        if (bottom != null)
            panel.Position.Bottom = bottom.Value;

        if (left != null)
            panel.Position.Left = left.Value;

        if (right != null)
            panel.Position.Right = right.Value;

        return panel;
    }

    /// <summary>
    /// Adds a text styled for the sample views.
    /// </summary>
    public static DisplayText AddLabel(DisplayElement parent, int fontSize, string content = "")
    {
        DisplayText label = parent.AddText(content);
        label.Text.FontSize = fontSize;
        label.Text.Color = Text;
        return label;
    }
}
