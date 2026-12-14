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

    /// <summary>
    /// Two lengths, x then y. One value sets both.
    /// </summary>
    LengthPair = 4,

    /// <summary>
    /// Two numbers, x then y. One value sets both.
    /// </summary>
    NumberPair = 5,

    /// <summary>
    /// Text shadow: x offset, y offset, optional blur, color.
    /// </summary>
    Shadow = 6,
}

/// <summary>
/// One DisplayKit style member: the inspector edits it, the preview renders it and the generator writes it, all from
/// this single description.
/// </summary>
/// <remarks>
/// The label and hint come from the resources: Label{Id} and Hint{Id}, where Id is the member without dots, or
/// <paramref name="LabelId"/> and <paramref name="HintId"/> for texts shared by several members. <paramref name="Advanced"/>
/// members are rarely needed: the inspector keeps them under More options. <paramref name="CodeFormat"/> wraps a number,
/// or the two values of a pair, in the C# expression the member takes, as {0} and {1}.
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
/// A parsed text shadow.
/// </summary>
internal readonly record struct ShadowValue(float X, float Y, float Blur, Color Color);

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

    /// <summary>
    /// Members of older versions that DisplayKit never sends to the client. Dropped when a view is loaded.
    /// </summary>
    public static readonly string[] Removed = ["Text.OutlineWidth", "Text.OutlineColor"];

    /// <summary>
    /// The four sides of the border, then its four corners, as the inspector groups them.
    /// </summary>
    public static readonly string[] BorderSides = ["Border.TopWidth", "Border.RightWidth", "Border.BottomWidth", "Border.LeftWidth"];

    /// <inheritdoc cref="BorderSides"/>
    public static readonly string[] BorderCorners = ["Border.TopLeftRadius", "Border.TopRightRadius", "Border.BottomRightRadius", "Border.BottomLeftRadius"];

    // Text styles set on a box or the screen are inherited by the texts inside, like in UI Toolkit.
    public static readonly StyleProperty[] All =
    [
        new("Layout", "Flex.Direction", StyleKind.Choice, Targets.Container, "FlexDirection", ["Column", "Row"]),
        new("Layout", "Align.JustifyContent", StyleKind.Choice, Targets.Container, "Justify", ["FlexStart", "Center", "FlexEnd", "SpaceBetween", "SpaceAround"]),
        new("Layout", "Align.AlignItems", StyleKind.Choice, Targets.Container, "Align", Alignments),
        new("Layout", "Flex.Wrap", StyleKind.Choice, Targets.Container, "Wrap", ["NoWrap", "Wrap", "WrapReverse"], Advanced: true),
        new("Layout", "Align.AlignContent", StyleKind.Choice, Targets.Container, "Align", ["FlexStart", "Center", "FlexEnd", "Stretch"], Advanced: true),

        new("Placement", "Position.Position", StyleKind.Choice, Targets.Item, "Position", ["Relative", "Absolute"]),
        new("Placement", "Position.Left", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Left", HintId: "Offset"),
        new("Placement", "Position.Top", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Top", HintId: "Offset"),
        new("Placement", "Position.Right", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Right", HintId: "Offset"),
        new("Placement", "Position.Bottom", StyleKind.Length, Targets.Item, Placeholder: PixelsOrPercent, LabelId: "Bottom", HintId: "Offset"),
        new("Placement", "Align.AlignSelf", StyleKind.Choice, Targets.Item, "Align", ["Auto", .. Alignments], Advanced: true),
        new("Placement", "Flex.Grow", StyleKind.Number, Targets.Item, Placeholder: "0", Step: 0.1f, Min: 0, Advanced: true),
        new("Placement", "Flex.Shrink", StyleKind.Number, Targets.Item, Placeholder: "1", Step: 0.1f, Min: 0, Advanced: true),
        new("Placement", "Flex.Basis", StyleKind.Length, Targets.Item, Placeholder: "auto", Min: 0, Advanced: true),

        new("Size", "Size.Width", StyleKind.Length, Targets.Item, Placeholder: "auto", Min: 0),
        new("Size", "Size.Height", StyleKind.Length, Targets.Item, Placeholder: "auto", Min: 0),
        new("Size", "Size.MinWidth", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, Advanced: true),
        new("Size", "Size.MinHeight", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, Advanced: true),
        new("Size", "Size.MaxWidth", StyleKind.Length, Targets.Item, Placeholder: "none", Min: 0, Advanced: true),
        new("Size", "Size.MaxHeight", StyleKind.Length, Targets.Item, Placeholder: "none", Min: 0, Advanced: true),

        new("Margin", "Spacing.MarginTop", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Top", HintId: "Margin"),
        new("Margin", "Spacing.MarginRight", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Right", HintId: "Margin"),
        new("Margin", "Spacing.MarginBottom", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Bottom", HintId: "Margin"),
        new("Margin", "Spacing.MarginLeft", StyleKind.Length, Targets.Item, Placeholder: "0", LabelId: "Left", HintId: "Margin"),

        new("Padding", "Spacing.PaddingTop", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Top", HintId: "Padding"),
        new("Padding", "Spacing.PaddingRight", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Right", HintId: "Padding"),
        new("Padding", "Spacing.PaddingBottom", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Bottom", HintId: "Padding"),
        new("Padding", "Spacing.PaddingLeft", StyleKind.Length, Targets.All, Placeholder: "0", Min: 0, LabelId: "Left", HintId: "Padding"),

        new("Appearance", "Background.Color", StyleKind.Color, Targets.All),
        new("Appearance", "Display.Opacity", StyleKind.Number, Targets.Item, Placeholder: "1", Step: 0.01f, Min: 0, Max: 1, Advanced: true),
        new("Appearance", "Display.Visibility", StyleKind.Choice, Targets.Item, "Visibility", ["Visible", "Hidden"], Advanced: true),
        new("Appearance", "Display.Overflow", StyleKind.Choice, Targets.Item, "Overflow", ["Visible", "Hidden"], Advanced: true),
        // Qualified: the game defines a global Rotate class.
        new("Appearance", "Transform.Translate", StyleKind.LengthPair, Targets.Item, Placeholder: "0 0", Advanced: true,
            CodeFormat: "new Translate({0}, {1})"),
        new("Appearance", "Transform.Rotate", StyleKind.Number, Targets.Item, Placeholder: "0", Step: 1, Min: -360, Max: 360, Advanced: true,
            CodeFormat: "new UnityEngine.UIElements.Rotate(new Angle({0}, AngleUnit.Degree))"),
        new("Appearance", "Transform.Scale", StyleKind.NumberPair, Targets.Item, Placeholder: "1 1", Advanced: true,
            CodeFormat: "new Scale(new Vector2({0}, {1}))"),
        new("Appearance", "Transform.TransformOrigin", StyleKind.LengthPair, Targets.Item, Placeholder: "50% 50%", Advanced: true,
            CodeFormat: "new TransformOrigin({0}, {1})"),

        // The shorthands come first: a side or corner set after them wins, in the game and in the preview.
        new("Border", "Border.Color", StyleKind.Color, Targets.Item),
        new("Border", "Border.Width", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0),
        new("Border", "Border.Radius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0),
        new("Border", "Border.TopWidth", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0, LabelId: "Top", HintId: "BorderSide"),
        new("Border", "Border.RightWidth", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0, LabelId: "Right", HintId: "BorderSide"),
        new("Border", "Border.BottomWidth", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0, LabelId: "Bottom", HintId: "BorderSide"),
        new("Border", "Border.LeftWidth", StyleKind.Number, Targets.Item, Placeholder: "0", Min: 0, LabelId: "Left", HintId: "BorderSide"),
        new("Border", "Border.TopLeftRadius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, LabelId: "TopLeft", HintId: "BorderCorner"),
        new("Border", "Border.TopRightRadius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, LabelId: "TopRight", HintId: "BorderCorner"),
        new("Border", "Border.BottomRightRadius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, LabelId: "BottomRight", HintId: "BorderCorner"),
        new("Border", "Border.BottomLeftRadius", StyleKind.Length, Targets.Item, Placeholder: "0", Min: 0, LabelId: "BottomLeft", HintId: "BorderCorner"),
        new("Border", "Border.TopColor", StyleKind.Color, Targets.Item, HintId: "BorderSideColor", Advanced: true),
        new("Border", "Border.RightColor", StyleKind.Color, Targets.Item, HintId: "BorderSideColor", Advanced: true),
        new("Border", "Border.BottomColor", StyleKind.Color, Targets.Item, HintId: "BorderSideColor", Advanced: true),
        new("Border", "Border.LeftColor", StyleKind.Color, Targets.Item, HintId: "BorderSideColor", Advanced: true),

        new("Text", "Text.FontSize", StyleKind.Length, Targets.All, Placeholder: "14", Min: 1),
        new("Text", "Text.Color", StyleKind.Color, Targets.All),
        new("Text", "Text.Font", StyleKind.Choice, Targets.All, "FontType", Fonts),
        new("Text", "Text.FontStyle", StyleKind.Choice, Targets.All, "FontStyle", ["Normal", "Bold", "Italic", "BoldAndItalic"]),
        new("Text", "Text.Align", StyleKind.Choice, Targets.All, "TextAnchor", ["UpperLeft", "UpperCenter", "UpperRight", "MiddleLeft", "MiddleCenter", "MiddleRight", "LowerLeft", "LowerCenter", "LowerRight"]),
        new("Text", "Text.Wrap", StyleKind.Choice, Targets.Text, "WhiteSpace", ["Normal", "NoWrap"]),
        new("Text", "Text.Overflow", StyleKind.Choice, Targets.Text, "TextOverflow", ["Clip", "Ellipsis"], Advanced: true),
        new("Text", "Text.LetterSpacing", StyleKind.Length, Targets.All, Placeholder: "0", Advanced: true),
        new("Text", "Text.WordSpacing", StyleKind.Length, Targets.All, Placeholder: "0", Advanced: true),
        new("Text", "Text.ParagraphSpacing", StyleKind.Length, Targets.All, Placeholder: "0", Advanced: true),
        new("Text", "Text.TextShadow", StyleKind.Shadow, Targets.All, Placeholder: "2 2 4 #80000000", Advanced: true,
            CodeFormat: "new TextShadow {{ offset = new Vector2({0}, {1}), blurRadius = {2}, color = {3} }}"),
    ];

    // What the game's default theme sets on every text (.unity-label), read from the game files. A text gets these
    // unless it sets the member itself.
    private static readonly Dictionary<string, string> TextDefaults = new()
    {
        ["Spacing.MarginTop"] = "4",
        ["Spacing.MarginRight"] = "4",
        ["Spacing.MarginBottom"] = "2",
        ["Spacing.MarginLeft"] = "2",
        ["Spacing.PaddingTop"] = "4",
        ["Spacing.PaddingRight"] = "2",
        ["Spacing.PaddingBottom"] = "4",
        ["Spacing.PaddingLeft"] = "1",
        ["Flex.Shrink"] = "0",
        ["Text.Wrap"] = "NoWrap",
    };

    /// <summary>
    /// Font size and color of a text when neither it nor a parent sets them: the root of the game's default theme.
    /// </summary>
    public const double DefaultFontSize = 14;

    /// <inheritdoc cref="DefaultFontSize"/>
    public static readonly Color DefaultTextColor = Color.FromRgb(27, 27, 27);

    /// <summary>
    /// Advance TextCore adds after each character of a bold text, in hundredths of the font size
    /// (FontAsset.boldStyleSpacing): the game's fonts have no bold variant registered, so bold is synthesized.
    /// </summary>
    public const double BoldSpacing = 7;

    // DisplayKitManager.DefinedFonts, read from the game files: file in Fonts/, then its family name.
    private static readonly Dictionary<string, FontFamily> FontFamilies = Fonts.ToDictionary(font => font, font =>
    {
        (string file, string family) = font switch
        {
            "Default" => ("NotInter-Regular", "NotInter"),
            "LiberationSans" => ("LiberationSans", "Liberation Sans"),
            _ when font.StartsWith("RobotoMono", StringComparison.Ordinal) => ("RobotoMono-" + font[10..], "Roboto Mono"),
            _ => ("Roboto-" + font[6..], "Roboto"),
        };

        return new FontFamily($"avares://iris-editor/Fonts/{file}.ttf#{family}");
    });

    /// <summary>
    /// The game's font for a <c>FontType</c> name, the default one for an unknown name.
    /// </summary>
    public static FontFamily FontFamilyOf(string font)
    {
        return FontFamilies.GetValueOrDefault(font) ?? FontFamilies["Default"];
    }

    /// <summary>
    /// The value the game's default theme gives a text for <paramref name="member"/>, or null if it sets none.
    /// </summary>
    public static string? TextDefault(string member)
    {
        return TextDefaults.GetValueOrDefault(member);
    }

    /// <summary>
    /// True if texts inside a box inherit the member from it. Wrapping is not: the theme sets it on every text. The
    /// font has its own rule, see NodeView.
    /// </summary>
    public static bool IsInherited(string member)
    {
        return member.StartsWith("Text.", StringComparison.Ordinal) && member is not ("Text.Overflow" or "Text.Wrap");
    }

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
            StyleKind.LengthPair => Strings.ExpectedLengthPair,
            StyleKind.NumberPair => Strings.ExpectedNumberPair,
            StyleKind.Shadow => Strings.ExpectedShadow,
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

                return LengthCode(length);
            case StyleKind.Number:
                if (!TryParseNumber(raw, out float number))
                    return null;

                return property.CodeFormat == null ? Float(number) : string.Format(CultureInfo.InvariantCulture, property.CodeFormat, Float(number));
            case StyleKind.Color:
                if (!Color.TryParse(raw, out Color color))
                    return null;

                return ColorCode(color);
            case StyleKind.LengthPair:
                if (!TryParseLengthPair(raw, out LengthValue x, out LengthValue y))
                    return null;

                return string.Format(CultureInfo.InvariantCulture, property.CodeFormat!, LengthCode(x), LengthCode(y));
            case StyleKind.NumberPair:
                if (!TryParseNumberPair(raw, out float first, out float second))
                    return null;

                return string.Format(CultureInfo.InvariantCulture, property.CodeFormat!, Float(first), Float(second));
            case StyleKind.Shadow:
                if (!TryParseShadow(raw, out ShadowValue shadow))
                    return null;

                return string.Format(CultureInfo.InvariantCulture, property.CodeFormat!, Float(shadow.X), Float(shadow.Y), Float(shadow.Blur), ColorCode(shadow.Color));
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
    /// "10 50%": x then y, pixels or percent. One value sets both. Auto is not accepted.
    /// </summary>
    public static bool TryParseLengthPair(string raw, out LengthValue x, out LengthValue y)
    {
        x = y = default;
        string[] parts = Split(raw);
        if (parts.Length is not (1 or 2) || !TryParseLength(parts[0], out x) || x.IsAuto)
            return false;

        if (parts.Length == 1)
        {
            y = x;
            return true;
        }

        return TryParseLength(parts[1], out y) && !y.IsAuto;
    }

    /// <summary>
    /// "1.2 0.8": x then y. One value sets both.
    /// </summary>
    public static bool TryParseNumberPair(string raw, out float x, out float y)
    {
        x = y = 0;
        string[] parts = Split(raw);
        if (parts.Length is not (1 or 2) || !TryParseNumber(parts[0], out x))
            return false;

        if (parts.Length == 1)
        {
            y = x;
            return true;
        }

        return TryParseNumber(parts[1], out y);
    }

    /// <summary>
    /// "2 2 4 #80000000": x offset, y offset, optional blur, then the color.
    /// </summary>
    public static bool TryParseShadow(string raw, out ShadowValue value)
    {
        value = default;
        string[] parts = Split(raw);
        if (parts.Length is not (3 or 4) || !Color.TryParse(parts[^1], out Color color))
            return false;

        float blur = 0;
        if (!TryParseNumber(parts[0], out float x) || !TryParseNumber(parts[1], out float y) || (parts.Length == 4 && !TryParseNumber(parts[2], out blur)) || blur < 0)
            return false;

        value = new ShadowValue(x, y, blur, color);
        return true;
    }

    private static string[] Split(string raw)
    {
        return raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string LengthCode(LengthValue length)
    {
        return length.IsPercent ? $"Length.Percent({Float(length.Value)})" : Float(length.Value);
    }

    private static string ColorCode(Color color)
    {
        return $"new Color({Channel(color.R)}, {Channel(color.G)}, {Channel(color.B)}, {Channel(color.A)})";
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
