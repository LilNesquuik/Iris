using System.Text;
using System.Text.RegularExpressions;

namespace Iris.Editor;

/// <summary>
/// Writes the two halves of a view: <c>Name.g.cs</c>, the layout rebuilt in <c>Build</c> (Iris) or <c>Create</c>
/// (DisplayKit) and overwritten on every export, and <c>Name.cs</c>, the hand-written behavior, created once.
/// </summary>
internal static partial class CodeGenerator
{
    private static readonly HashSet<string> Reserved =
    [
        .. ("abstract as base bool break byte case catch char checked class const continue decimal default delegate do "
            + "double else enum event explicit extern false finally fixed float for foreach goto if implicit in int "
            + "interface internal is lock long namespace new null object operator out override params private "
            + "protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch "
            + "this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while canvas")
            .Split(' '),
    ];

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierPattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex NamespacePattern();

    /// <summary>
    /// Problems that block an export, in plain words.
    /// </summary>
    public static List<string> Validate(ViewDocument document)
    {
        List<string> errors = [];

        if (!IsClassName(document.ClassName))
            errors.Add(L.F(Strings.ErrorClassName, document.ClassName));

        if (!IsNamespace(document.Namespace))
            errors.Add(L.F(Strings.ErrorNamespace, document.Namespace));

        HashSet<string> fields = [];

        foreach (ViewNode node in document.Root.Descendants())
        {
            if (node.IsBound && string.IsNullOrWhiteSpace(node.Name))
                errors.Add(Strings.ErrorFieldWithoutName);
            else if (node.IsBound && !fields.Add(FieldName(node)))
                errors.Add(L.F(Strings.ErrorDuplicateField, node.Name));
        }

        foreach (ViewNode node in document.Root.Descendants().Prepend(document.Root))
        {
            foreach ((string member, string raw) in node.Styles)
            {
                StyleProperty? property = StyleCatalog.Find(member);
                if (property == null || StyleCatalog.ToCode(property, raw) == null)
                    errors.Add(L.F(Strings.ErrorInvalidValue, node.DisplayName, property?.Label ?? member, raw));
            }
        }

        return errors;
    }

    public static bool IsClassName(string name)
    {
        return IdentifierPattern().IsMatch(name) && !Reserved.Contains(name);
    }

    public static bool IsNamespace(string name)
    {
        return NamespacePattern().IsMatch(name);
    }

    /// <summary>
    /// The generated half. Invalid values are left out: <see cref="Validate"/> reports them.
    /// </summary>
    public static string Generate(ViewDocument document)
    {
        StringBuilder body = new();
        List<string> fields = [];
        HashSet<string> locals = [];

        void Line(string code)
        {
            body.Append("        ").AppendLine(code);
        }

        void Styles(ViewNode node, string variable)
        {
            Targets target = StyleCatalog.TargetOf(node.Kind);

            foreach (StyleProperty property in StyleCatalog.All)
            {
                if (property.Targets.HasFlag(target)
                    && node.Styles.TryGetValue(property.Member, out string? raw)
                    && StyleCatalog.ToCode(property, raw) is { } value)
                {
                    Line($"{variable}.{property.Member} = {value};");
                }
            }
        }

        void Node(ViewNode node, string parent)
        {
            body.AppendLine();

            bool isText = node.Kind == NodeKind.Text;
            string type = isText ? "DisplayText" : "DisplayElement";
            string call = isText ? $"{parent}.AddText({Literal(node.Text ?? "")})" : $"{parent}.AddElement()";
            string variable;

            if (node.IsBound)
            {
                variable = FieldName(node);
                fields.Add($"    private {type} {variable} = null!;");
                Line($"{variable} = {call};");
            }
            else
            {
                string name = Identifier(node.Name, isText ? "text" : "box");
                variable = name;

                for (int i = 2; Reserved.Contains(variable) || !locals.Add(variable); i++)
                    variable = name + i;

                Line($"{type} {variable} = {call};");
            }

            Styles(node, variable);

            foreach (ViewNode child in node.Children)
                Node(child, variable);
        }

        Line("canvas.Flex.Grow = 1;");
        Styles(document.Root, "canvas");

        foreach (ViewNode child in document.Root.Children)
            Node(child, "canvas");

        bool iris = document.Target == ExportTarget.Iris;
        StringBuilder code = new();
        code.AppendLine("// <auto-generated/>");
        code.AppendLine($"// Generated by Iris.Editor from {document.ClassName}{ViewDocument.Extension}. Edit the view in the editor and export again.");
        code.AppendLine("#nullable enable");
        code.AppendLine("using DisplayKit.Elements;");
        code.AppendLine("using DisplayKit.Enums;");
        if (iris)
            code.AppendLine("using Iris;");

        code.AppendLine("using UnityEngine;");
        code.AppendLine("using UnityEngine.UIElements;");
        code.AppendLine();
        code.AppendLine($"namespace {document.Namespace};");
        code.AppendLine();
        code.AppendLine("/// <summary>");
        code.AppendLine($"/// Layout of {document.ClassName}, designed in Iris.Editor.");
        code.AppendLine("/// </summary>");
        code.AppendLine(iris ? $"public sealed partial class {document.ClassName} : IrisElement" : $"public sealed partial class {document.ClassName}");
        code.AppendLine("{");

        foreach (string field in fields)
            code.AppendLine(field);

        if (fields.Count > 0)
            code.AppendLine();

        if (iris)
        {
            code.AppendLine("    /// <inheritdoc/>");
            code.AppendLine("    protected override void Build(DisplayCanvas canvas)");
            code.AppendLine("    {");
        }
        else
        {
            code.AppendLine("    /// <summary>");
            code.AppendLine("    /// Creates a new canvas with the layout, not spawned yet. The fields point to the elements of the last one created.");
            code.AppendLine("    /// </summary>");
            code.AppendLine("    public DisplayCanvas Create()");
            code.AppendLine("    {");
            code.AppendLine("        DisplayCanvas canvas = DisplayCanvas.Create();");
        }

        code.Append(body);
        code.AppendLine();
        code.AppendLine("        OnBuilt();");

        if (!iris)
            code.AppendLine("        return canvas;");

        code.AppendLine("    }");
        code.AppendLine();
        code.AppendLine("    partial void OnBuilt();");
        code.AppendLine("}");
        return code.ToString();
    }

    /// <summary>
    /// The hand-written half, created once next to the generated one.
    /// </summary>
    public static string Stub(ViewDocument document)
    {
        string summary = document.Target == ExportTarget.Iris
            ? $"""
               /// Behavior of the view laid out in {document.ClassName}.g.cs. Override OnUpdate, IsVisibleTo and the
               /// other IrisElement members here, and change the elements exposed as fields.
               """
            : $"""
               /// Behavior of the view laid out in {document.ClassName}.g.cs. Change the elements exposed as fields here.
               /// Create builds a canvas: spawn, show and hide it from the caller.
               """;

        return $$"""
            namespace {{document.Namespace}};

            /// <summary>
            {{summary}}
            /// </summary>
            public sealed partial class {{document.ClassName}}
            {
                partial void OnBuilt()
                {
                }
            }

            """;
    }

    /// <summary>
    /// Writes both halves into <paramref name="directory"/>, the hand-written one only if missing. Returns the written
    /// paths.
    /// </summary>
    /// <exception cref="InvalidOperationException">The view has problems, see <see cref="Validate"/>.</exception>
    public static List<string> Export(ViewDocument document, string directory)
    {
        List<string> errors = Validate(document);
        if (errors.Count > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));

        List<string> written = [];

        string generated = Path.Combine(directory, $"{document.ClassName}.g.cs");
        File.WriteAllText(generated, Generate(document));
        written.Add(generated);

        string part = Path.Combine(directory, $"{document.ClassName}.cs");
        if (!File.Exists(part))
        {
            File.WriteAllText(part, Stub(document));
            written.Add(part);
        }

        return written;
    }

    public static string FieldName(ViewNode node)
    {
        return "_" + Identifier(node.Name, "element");
    }

    // "progress bar-2" -> "progressBar2". Never empty, never starts with a digit.
    private static string Identifier(string name, string fallback)
    {
        StringBuilder identifier = new();
        bool upper = false;

        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                upper = identifier.Length > 0;
                continue;
            }

            identifier.Append(identifier.Length == 0 ? char.ToLowerInvariant(c) : upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }

        if (identifier.Length == 0)
            return fallback;

        if (char.IsAsciiDigit(identifier[0]))
            identifier.Insert(0, fallback);

        return identifier.ToString();
    }

    private static string Literal(string text)
    {
        StringBuilder literal = new("\"");

        foreach (char c in text)
        {
            literal.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when char.IsControl(c) || c is (char)0x2028 or (char)0x2029 => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        return literal.Append('"').ToString();
    }
}
