using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// Unity rich text tags, which UI Toolkit labels parse by default, turned into inlines for the preview. Tags the
/// preview cannot draw are hidden, as in game; unknown tags stay as text, as in game.
/// </summary>
internal static partial class RichText
{
    private static readonly HashSet<string> Drawn =
    [
        "b", "i", "u", "s", "strikethrough", "color", "alpha", "mark", "size", "sup", "sub", "font-weight",
        "lowercase", "uppercase", "allcaps", "smallcaps",
    ];

    private static readonly HashSet<string> Hidden =
    [
        "align", "cspace", "font", "gradient", "indent", "line-height", "line-indent", "link", "margin", "mspace",
        "nobr", "page", "pos", "rotate", "space", "sprite", "style", "voffset", "width",
    ];

    private static readonly Dictionary<string, Color> Names = new()
    {
        ["black"] = Color.FromRgb(0, 0, 0),
        ["blue"] = Color.FromRgb(0, 0, 255),
        ["green"] = Color.FromRgb(0, 255, 0),
        ["lightblue"] = Color.FromRgb(173, 216, 230),
        ["orange"] = Color.FromRgb(255, 128, 0),
        ["purple"] = Color.FromRgb(160, 32, 240),
        ["red"] = Color.FromRgb(255, 0, 0),
        ["white"] = Color.FromRgb(255, 255, 255),
        ["yellow"] = Color.FromRgb(255, 235, 4),
    };

    private readonly record struct Tag(string Name, string Value);

    [GeneratedRegex("""<(/?)([a-zA-Z-]+|#[0-9a-fA-F]{3,8})(?:=("[^"]*"|[^>]*))?>""")]
    private static partial Regex TagPattern();

    /// <summary>
    /// Fills <paramref name="inlines"/> with <paramref name="text"/>, tags applied over the base size and color, and
    /// <paramref name="wordSpacing"/> added after each space.
    /// </summary>
    public static void Fill(InlineCollection inlines, string text, double baseSize, Color baseColor, double wordSpacing = 0)
    {
        List<Tag> open = [];
        bool noparse = false;
        int at = 0;

        foreach (Match match in TagPattern().Matches(text))
        {
            bool closing = match.Groups[1].Length > 0;
            string name = match.Groups[2].Value.ToLowerInvariant();

            if (noparse ? !(closing && name == "noparse") : !IsKnown(name, closing))
                continue;

            Add(inlines, text[at..match.Index], open, baseSize, baseColor, wordSpacing);
            at = match.Index + match.Length;

            if (name == "noparse")
                noparse = !closing;
            else if (name == "br")
                inlines.Add(new LineBreak());
            else if (name[0] == '#')
                open.Add(new Tag("color", name));
            else if (!Drawn.Contains(name))
                continue;
            else if (!closing)
                open.Add(new Tag(name, match.Groups[3].Value.Trim('"')));
            else if (open.FindLastIndex(tag => tag.Name == name) is int index and >= 0)
                open.RemoveAt(index);
        }

        Add(inlines, text[at..], open, baseSize, baseColor, wordSpacing);
    }

    private static bool IsKnown(string name, bool closing)
    {
        if (name[0] == '#' || name == "br")
            return !closing;

        return name == "noparse" || Drawn.Contains(name) || Hidden.Contains(name);
    }

    private static void Add(InlineCollection inlines, string content, List<Tag> open, double baseSize, Color baseColor, double wordSpacing)
    {
        if (content.Length == 0)
            return;

        // With word spacing, a span carries the styles over the words and the spacers between them.
        Inline run = wordSpacing > 0 && content.Contains(' ') ? new Span() : new Run();
        double? size = null;
        Color? color = null;
        byte? alpha = null;
        bool underline = false;
        bool strike = false;

        foreach (Tag tag in open)
        {
            switch (tag.Name)
            {
                case "b":
                    run.FontWeight = FontWeight.Bold;
                    break;
                case "i":
                    run.FontStyle = FontStyle.Italic;
                    break;
                case "u":
                    underline = true;
                    break;
                case "s" or "strikethrough":
                    strike = true;
                    break;
                case "color" when ParseColor(tag.Value) is Color value:
                    color = value;
                    break;
                case "alpha" when byte.TryParse(tag.Value.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value):
                    alpha = value;
                    break;
                case "mark" when ParseColor(tag.Value) is Color value:
                    run.Background = new SolidColorBrush(value);
                    break;
                case "size" when ParseSize(tag.Value, baseSize) is double value:
                    size = value;
                    break;
                case "sup" or "sub":
                    run.BaselineAlignment = tag.Name == "sup" ? BaselineAlignment.Superscript : BaselineAlignment.Subscript;
                    size = (size ?? baseSize) * 0.6;
                    break;
                case "font-weight" when int.TryParse(tag.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int weight):
                    run.FontWeight = (FontWeight)Math.Clamp(weight, 1, 999);
                    break;
                case "lowercase":
                    content = content.ToLowerInvariant();
                    break;
                case "uppercase" or "allcaps" or "smallcaps":
                    content = content.ToUpperInvariant();
                    break;
            }
        }

        if (run is Run single)
        {
            single.Text = content;
        }
        else
        {
            InlineCollection words = ((Span)run).Inlines;
            string[] parts = content.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    words.Add(new Run(" "));
                    words.Add(new InlineUIContainer(new Border { Width = wordSpacing, Height = 1 }));
                }

                if (parts[i].Length > 0)
                    words.Add(new Run(parts[i]));
            }
        }

        if (size != null)
            run.FontSize = size.Value;

        if (color != null || alpha != null)
        {
            Color value = color ?? baseColor;
            run.Foreground = new SolidColorBrush(alpha is byte a ? Color.FromArgb(a, value.R, value.G, value.B) : value);
        }

        if (underline || strike)
        {
            TextDecorationCollection decorations = [];
            if (underline)
                decorations.AddRange(TextDecorations.Underline);

            if (strike)
                decorations.AddRange(TextDecorations.Strikethrough);

            run.TextDecorations = decorations;
        }

        inlines.Add(run);
    }

    // #RGB, #RGBA, #RRGGBB, #RRGGBBAA, or a name Unity knows.
    private static Color? ParseColor(string value)
    {
        string raw = value.Trim().ToLowerInvariant();
        if (!raw.StartsWith('#'))
            return Names.TryGetValue(raw, out Color named) ? named : null;

        string hex = raw[1..];
        if (hex.Length is 3 or 4)
            hex = string.Concat(hex.Select(c => $"{c}{c}"));

        if (hex.Length == 6)
            hex += "ff";

        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
            return null;

        return Color.FromUInt32((rgba << 24) | (rgba >> 8));
    }

    // 24, 24px, +4, -4, 150%, 1.5em.
    private static double? ParseSize(string value, double baseSize)
    {
        string raw = value.Trim().ToLowerInvariant();
        bool relative = raw.StartsWith('+') || raw.StartsWith('-');
        double? scale = null;

        if (raw.EndsWith('%'))
        {
            scale = baseSize / 100;
            raw = raw[..^1];
        }
        else if (raw.EndsWith("em"))
        {
            scale = baseSize;
            raw = raw[..^2];
        }
        else if (raw.EndsWith("px"))
        {
            raw = raw[..^2];
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            return null;

        double size = scale is double factor ? number * factor : relative ? baseSize + number : number;
        return size > 0 ? size : null;
    }
}
