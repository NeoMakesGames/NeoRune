using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NeoRune.Cli;

/// <summary>
/// neorune apidocs (for NeoRune itself): writes the API reference (docs/api-reference.md) from the SDK sources' doc
/// comments: every public type and member of namespace NeoRune with its signature and summary.
/// </summary>
static class ApiDocsCommand
{
    public static int Run(Args a)
    {
        var src = a.Get("sdk") ?? Path.Combine("sdk", "NeoRune.Sdk", "src");
        var abstractions = a.Get("abstractions") ?? Path.Combine("src", "NeoRune.Abstractions");
        var output = a.Get("out") ?? Path.Combine("docs", "api-reference.md");
        var files = Directory.EnumerateFiles(src, "*.cs").Concat(Directory.EnumerateFiles(abstractions, "*.cs")).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        File.WriteAllText(output, Generate(files));
        Console.WriteLine($"Wrote {output}");
        return 0;
    }

    internal static string Generate(IEnumerable<string> files)
    {
        var types = new List<(string Name, string Kind, string Summary, List<(string Signature, string Summary)> Members)>();
        foreach (var file in files)
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "NEORUNE_PROFILE", "NEORUNE_TRANSLATIONS", "NEORUNE_TUNING" })).GetRoot();
            foreach (var type in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (!IsPublic(type.Modifiers) || type.Parent is BaseTypeDeclarationSyntax || !InNeoRune(type)) continue;
                var members = new List<(string, string)>();
                if (type is TypeDeclarationSyntax t)
                    foreach (var m in t.Members)
                    {
                        if (!IsPublic(m.Modifiers) || m is BaseTypeDeclarationSyntax) continue;
                        members.Add((Signature(m), Summary(m)));
                    }
                var kind = type switch { InterfaceDeclarationSyntax => "interface", StructDeclarationSyntax => "struct", EnumDeclarationSyntax => "enum", _ when type.Modifiers.Any(SyntaxKind.StaticKeyword) => "static class", _ => "class" };
                types.Add((type.Identifier.Text, kind, Summary(type), members));
            }
            foreach (var d in root.DescendantNodes().OfType<DelegateDeclarationSyntax>().Where(d => IsPublic(d.Modifiers) && InNeoRune(d)))
                types.Add((d.Identifier.Text, "delegate", Summary(d), new() { (Clean(d.WithAttributeLists(default).WithoutTrivia().ToString()), "") }));
        }
        var text = new StringBuilder();
        text.AppendLine("# API reference");
        text.AppendLine();
        text.AppendLine("Every public type and member of the `NeoRune` namespace, generated from the SDK's doc comments (`neorune apidocs`).");
        text.AppendLine("The [SDK reference](sdk-reference.md) explains them by topic, with examples.");
        text.AppendLine();
        foreach (var group in types.GroupBy(t => t.Name).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var (name, kind, summary, _) = group.First();
            text.AppendLine($"## {name}");
            text.AppendLine();
            text.AppendLine($"*{kind}*{(summary.Length > 0 ? ": " + summary : "")}");
            text.AppendLine();
            var members = group.SelectMany(g => g.Members).ToList();
            if (members.Count == 0) continue;
            text.AppendLine("| Member | |");
            text.AppendLine("|---|---|");
            foreach (var (signature, s) in members) text.AppendLine($"| `{signature.Replace("|", "\\|")}` | {s.Replace("|", "\\|")} |");
            text.AppendLine();
        }
        return text.ToString();
    }

    static bool IsPublic(SyntaxTokenList modifiers) => modifiers.Any(SyntaxKind.PublicKeyword);

    static bool InNeoRune(SyntaxNode node) =>
        node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() == "NeoRune";

    /// <summary>A member's declaration without its body, attributes and doc comment.</summary>
    static string Signature(MemberDeclarationSyntax m)
    {
        var bare = m.WithAttributeLists(default).WithoutTrivia();
        var text = bare switch
        {
            MethodDeclarationSyntax x => x.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default).ToString(),
            ConstructorDeclarationSyntax x => x.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default).WithInitializer(null).ToString(),
            PropertyDeclarationSyntax x => x.WithExpressionBody(null).WithInitializer(null).WithSemicolonToken(default)
                .WithAccessorList(x.AccessorList == null ? null : SyntaxFactory.AccessorList(SyntaxFactory.List(x.AccessorList.Accessors.Select(acc => acc.WithBody(null).WithExpressionBody(null).WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)))))).ToString()
                + (x.ExpressionBody != null ? " { get; }" : ""),
            FieldDeclarationSyntax x => x.WithDeclaration(x.Declaration.WithVariables(SyntaxFactory.SeparatedList(x.Declaration.Variables.Select(v => v.WithInitializer(null))))).ToString(),
            EventFieldDeclarationSyntax x => x.ToString(),
            OperatorDeclarationSyntax x => x.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default).ToString(),
            ConversionOperatorDeclarationSyntax x => x.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default).ToString(),
            _ => bare.ToString(),
        };
        return Clean(text);
    }

    static string Clean(string s) => Regex.Replace(s, @"\s+", " ").Trim().TrimEnd(';').Replace("public ", "");

    /// <summary>The summary of the doc comment as one line of Markdown (cref and code turned into code spans).</summary>
    static string Summary(SyntaxNode node)
    {
        var doc = node.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>().FirstOrDefault();
        if (doc == null) return "";
        var xml = string.Join("\n", doc.ToFullString().Split('\n').Select(l => Regex.Replace(l, @"^\s*///\s?", "")));
        try
        {
            var summary = XElement.Parse("<doc>" + xml + "</doc>").Element("summary");
            if (summary == null) return "";
            var text = new StringBuilder();
            foreach (var n in summary.Nodes())
            {
                if (n is XText t) text.Append(t.Value);
                else if (n is XElement e)
                    text.Append(e.Name.LocalName switch
                    {
                        "see" => $"`{Short(e.Attribute("cref")?.Value ?? e.Attribute("langword")?.Value ?? "")}`",
                        "paramref" or "typeparamref" => $"`{e.Attribute("name")?.Value}`",
                        "c" => $"`{e.Value}`",
                        "code" => " (example in the source) ",
                        "para" => " " + e.Value,
                        _ => e.Value,
                    });
            }
            return Regex.Replace(text.ToString(), @"\s+", " ").Trim();
        }
        catch (System.Xml.XmlException) { return ""; }
    }

    static string Short(string cref) => Regex.Replace(cref, @"\(.*\)", "").Split('.').Last();
}
