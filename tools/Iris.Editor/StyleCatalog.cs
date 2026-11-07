using System.Globalization;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// Node kinds a style applies to.
/// </summary>
[Flags]
internal enum Targets
{
    Screen = 1,
    Box = 2,
    Text = 4,
    Container = Screen | Box,
    Item = Box | Text,
    All = Screen | Box | Text,
}

/// <summary>
/// How a style value is written and edited.
/// </summary>
internal enum StyleKind
{
    Length = 0,
    Number = 1,
    Color = 2,
    Choice = 3,
}

/// <summary>
/// One DisplayKit style member: the inspector edits it, the preview renders it and the generator writes it, all from
/// this single description.
/// </summary>
/// <remarks>
/// The label and hint come from the resources: Label{Id} and Hint{Id}, where Id is the member without dots, or
/// <paramref name="LabelId"/> and <paramref name="HintId"/> for texts shared by several members. <paramref name="Advanced"/>
/// members are rarely needed: the inspector keeps them under More options. <paramref name="CodeFormat"/> wraps a number in
/// the C# expression the member takes, as {0}.
/// </remarks>
internal sealed record StyleProperty(
    string Section,
    string Member,
    StyleKind Kind,
    Targets Targets,
    string? EnumType = null,
    string[]? Choices = null,
    string? Placeholder = null,
    float Step = 1,
    float Min = float.NegativeInfinity,
    float Max = float.PositiveInfinity,
    string? LabelId = null,
    string? HintId = null,
    bool Advanced = false,
    string? CodeFormat = null)
{
    private string Id => Member.Replace(".", "");

    public string Label => L.Get("Label" + (LabelId ?? Id));

    public string Hint => L.Get("Hint" + (HintId ?? Id));
}

/// <summary>
/// A parsed length: pixels, percent of the parent, or auto.
/// </summary>
internal readonly record struct LengthValue(float Value, bool IsPercent, bool IsAuto);

/// <summary>
/// The DisplayKit styles the editor supports, in inspector and code order, with their parsing and code formatting.
/// </summary>
internal static class StyleCatalog
{
    private static readonly string[] Alignments = ["Stretch", "FlexStart", "Center", "FlexEnd"];

    private static readonly string[] Fonts =
    [
        "Default", "LiberationSans",
        "RobotoRegular", "RobotoItalic", "RobotoBold", "RobotoBoldItalic", "RobotoLight", "RobotoLightItalic",
        "RobotoMedium", "RobotoMediumItalic", "RobotoThin", "RobotoThinItalic",
        "RobotoMonoRegular", "RobotoMonoItalic", "RobotoMonoBold", "RobotoMonoBoldItalic", "RobotoMonoLight",
        "RobotoMonoLightItalic", "RobotoMonoMedium", "RobotoMonoMediumItalic", "RobotoMonoThin", "RobotoMonoThinItalic",
    ];

    private const string PixelsOrPercent = "24 / 50%";

    public static readonly StyleProperty[] All =
    [
        new("Layout", "Flex.Direction", StyleKind.Choice, Targets.Container, "FlexDirection", ["Column", "Row"]),
        new("Layout", "Align.JustifyContent", StyleKind.Choice, Targets.Container, "Justify", ["FlexStart", "Center", "FlexEnd", "SpaceBetween", "SpaceAround"]),
        new("Layout", "Align.AlignItems", StyleKind.Choice, Targets.Container, "Align", Alignments),

        new("Placement", "Position.Position", StyleKind.Choice, Targets.Item, "Position", ["Relative", "Absolute"]),
        new("Placement", "Position.Left", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Left", HintId: "Offset"),
        new("Placement", "Position.Top", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Top", HintId: "Offset"),
        new("Placement", "Position.Right", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Right", HintId: "Offset"),
        new("Placement", "Position.Bottom", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Bottom", HintId: "Offset"),
        new("Placement", "Align.AlignSelf", StyleKind.Choice, Targets.Item, "Align", ["Auto", .. Alignments], Advanced: true),
        new("Placement", "Flex.Grow", StyleKind.Number, Targets.Item, Placeholder: "0", Step: 0.1f, Min: 0, Advanced: true),
        new("Placement", "Flex.Shrink", StyleKind.Number, Targets.Item, Placeholder: "1", Step: 0.1f, Min: 0, Advanced: true),

        new("Size", "Size.Width", StyleKind.Length, Targets.Item, Placeholder: "auto", Min: 0),
        new("Size", "Size.Height", StyleKind.Length, Targets.Item, Placeholder: "auto", Min: 0),
        new("Size", "Size.MinWidth", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, Advanced: true),

        new("Margin", "Spacing.MarginTop", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Top", HintId: "Margin"),
        new("Margin", "Spacing.MarginRight", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Right", HintId: "Margin"),
        new("Margin", "Spacing.MarginBottom", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Bottom", HintId: "Margin"),
        new("Margin", "Spacing.MarginLeft", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Left", HintId: "Margin"),

        new("Padding", "Spacing.PaddingTop", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Top", HintId: "Padding"),
        new("Padding", "Spacing.PaddingRight", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Right", HintId: "Padding"),
        new("Padding", "Spacing.PaddingBottom", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Bottom", HintId: "Padding"),
        new("Padding", "Spacing.PaddingLeft", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Left", HintId: "Padding"),

        new("Appearance", "Background.Color", StyleKind.Color, Targets.All),
        new("Appearance", "Border.Color", StyleKind.Color, Targets.Item),
        new("Appearance", "Border.Width", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0),
        new("Appearance", "Border.Radius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0),
        new("Appearance", "Display.Opacity", StyleKind.Number, Targets.Item, Placeholder: "1", Step: 0.01f, Min: 0, Max: 1, Advanced: true),
        new("Appearance", "Display.Overflow", StyleKind.Choice, Targets.Item, "Overflow", ["Visible", "Hidden"], Advanced: true),
        // Qualified: the game defines a global Rotate class.
        new("Appearance", "Transform.Rotate", StyleKind.Number, Targets.Item, Placeholder: "0", Step: 1, Min: -360, Max: 360, Advanced: true,
            CodeFormat: "new UnityEngine.UIElements.Rotate(new Angle({0}, AngleUnit.Degree))"),

        new("Text", "Text.FontSize", StyleKind.Length, Targets.Text, Placeholder: "18", Min: 1),
        new("Text", "Text.Color", StyleKind.Color, Targets.Text),
        new("Text", "Text.Font", StyleKind.Choice, Targets.Text, "FontType", Fonts),
        new("Text", "Text.FontStyle", StyleKind.Choice, Targets.Text, "FontStyle", ["Normal", "Bold", "Italic", "BoldAndItalic"]),
        new("Text", "Text.Align", StyleKind.Choice, Targets.Text, "TextAnchor", ["UpperLeft", "UpperCenter", "UpperRight", "MiddleLeft", "MiddleCenter", "MiddleRight", "LowerLeft", "LowerCenter", "LowerRight"]),
        new("Text", "Text.Wrap", StyleKind.Choice, Targets.Text, "WhiteSpace", ["Normal", "NoWrap"]),
        new("Text", "Text.LetterSpacing", StyleKind.Length, Targets.Text, Placeholder: "0", Advanced: true),
        new("Text", "Text.OutlineWidth", StyleKind.Number, Targets.Text, Placeholder: "0", Step: 0.01f, Min: 0, Max: 1, Advanced: true),
        new("Text", "Text.OutlineColor", StyleKind.Color, Targets.Text, Advanced: true),
    ];

    private static readonly Dictionary<string, StyleProperty> ByMember = All.ToDictionary(property => property.Member);

    public static StyleProperty? Find(string member)
    {
        return ByMember.GetValueOrDefault(member);
    }

    public static Targets TargetOf(NodeKind kind)
    {
        return kind switch
        {
            NodeKind.Screen => Targets.Screen,
            NodeKind.Text => Targets.Text,
            _ => Targets.Box,
        };
    }

    /// <summary>
    /// What a valid value looks like, for error messages.
    /// </summary>
    public static string Expected(StyleProperty property)
    {
        return property.Kind switch
        {
            StyleKind.Length => Strings.ExpectedLength,
            StyleKind.Number => Strings.ExpectedNumber,
            StyleKind.Color => Strings.ExpectedColor,
            _ => Strings.ExpectedChoice,
        };
    }

    /// <summary>
    /// The C# expression assigned to the member, or null if <paramref name="raw"/> is not valid.
    /// </summary>
    public static string? ToCode(StyleProperty property, string raw)
    {
        switch (property.Kind)
        {
            case StyleKind.Length:
                if (!TryParseLength(raw, out LengthValue length))
                    return null;

                if (length.IsAuto)
                    return "StyleKeyword.Auto";

                return length.IsPercent ? $"Length.Percent({Float(length.Value)})" : Float(length.Value);
            case StyleKind.Number:
                if (!TryParseNumber(raw, out float number))
                    return null;

                return property.CodeFormat == null ? Float(number) : string.Format(CultureInfo.InvariantCulture, property.CodeFormat, Float(number));
            case StyleKind.Color:
                if (!Color.TryParse(raw, out Color color))
                    return null;

                return $"new Color({Channel(color.R)}, {Channel(color.G)}, {Channel(color.B)}, {Channel(color.A)})";
            default:
                return property.Choices!.Contains(raw) ? $"{property.EnumType}.{raw}" : null;
        }
    }

    public static bool TryParseLength(string raw, out LengthValue value)
    {
        string text = raw.Trim();

        if (text.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            value = new LengthValue(0, false, true);
            return true;
        }

        bool percent = text.EndsWith('%');
        bool parsed = TryParseNumber(percent ? text[..^1] : text, out float number);
        value = new LengthValue(number, percent, false);
        return parsed;
    }

    public static bool TryParseNumber(string raw, out float value)
    {
        return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    /// <summary>
    /// Canonical stored form of a color: #AARRGGBB.
    /// </summary>
    public static string ToHex(Color color)
    {
        return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    /// <summary>
    /// A choice as shown in lists: its translation (Choice{value}), or its words ("RobotoBold" -> "Roboto Bold").
    /// </summary>
    public static string ChoiceName(string choice)
    {
        return L.Find("Choice" + choice) ?? Words(choice);
    }

    private static string Words(string pascal)
    {
        return string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString()));
    }

    private static string Float(float value)
    {
        string text = Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
        return (text == "-0" ? "0" : text) + "f";
    }

    private static string Channel(byte value)
    {
        return Math.Round(value / 255.0, 3).ToString("0.###", CultureInfo.InvariantCulture) + "f";
    }
}
