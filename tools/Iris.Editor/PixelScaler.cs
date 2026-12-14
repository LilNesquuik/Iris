using System.Globalization;

namespace Iris.Editor;

/// <summary>
/// Multiplies every pixel value of a view. Percents, auto and unitless values (flex, opacity, rotation) are kept.
/// Results are rounded to whole pixels, never below 1 for a value that was not 0, so lines and edges stay sharp at
/// the reference resolution. Only the text spacings keep their decimals.
/// </summary>
internal static class PixelScaler
{
    /// <summary>
    /// Scales the view in place and returns the number of values written. A text that sets no font size, itself or
    /// through a parent, gets the theme's default scaled, so it keeps its look.
    /// </summary>
    public static int Scale(ViewDocument document, float factor)
    {
        return Scale(document.Root, factor, false);
    }

    private static int Scale(ViewNode node, float factor, bool inheritsFontSize)
    {
        int count = 0;

        foreach ((string member, string raw) in node.Styles.ToArray())
        {
            if (Scaled(member, raw, factor) is { } value && value != raw)
            {
                node.Styles[member] = value;
                count++;
            }
        }

        bool hasFontSize = inheritsFontSize || node.Styles.ContainsKey("Text.FontSize");

        if (node.Kind == NodeKind.Text && !hasFontSize)
        {
            node.Styles["Text.FontSize"] = Format((float)StyleCatalog.DefaultFontSize * factor, true);
            count++;
        }

        foreach (ViewNode child in node.Children)
            count += Scale(child, factor, hasFontSize);

        return count;
    }

    private static string? Scaled(string member, string raw, float factor)
    {
        if (StyleCatalog.Find(member) is not { } property)
            return null;

        bool snap = !member.StartsWith("Text.", StringComparison.Ordinal) || member == "Text.FontSize";

        switch (property.Kind)
        {
            case StyleKind.Length:
                return ScaleLength(raw, factor, snap);
            case StyleKind.LengthPair:
                return string.Join(' ', Split(raw).Select(part => ScaleLength(part, factor, true) ?? part));
            case StyleKind.Number when member.StartsWith("Border.", StringComparison.Ordinal) && member.EndsWith("Width", StringComparison.Ordinal):
                return StyleCatalog.TryParseNumber(raw, out float width) ? Format(width * factor, true) : null;
            case StyleKind.Shadow:
                // Offsets and blur are pixels, the last part is the color.
                string[] parts = Split(raw);
                for (int i = 0; i < parts.Length - 1; i++)
                    parts[i] = ScaleLength(parts[i], factor, true) ?? parts[i];

                return string.Join(' ', parts);
            default:
                return null;
        }
    }

    private static string? ScaleLength(string raw, float factor, bool snap)
    {
        if (!StyleCatalog.TryParseLength(raw, out LengthValue length) || length.IsAuto || length.IsPercent)
            return null;

        return Format(length.Value * factor, snap);
    }

    private static string[] Split(string raw)
    {
        return raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string Format(float value, bool snap)
    {
        if (snap && value != 0)
            value = MathF.Sign(value) * Math.Max(1, MathF.Round(Math.Abs(value), MidpointRounding.AwayFromZero));

        string text = Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }
}
