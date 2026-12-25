// Builds the HTML docs site from docs/*.md: one page per document with a sidebar (styles.css, site.js).
// Run by eng/release.ps1:  dotnet run --project eng/DocsSite -- <docs folder> <output folder>
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;

if (args.Length != 2) { Console.Error.WriteLine("usage: DocsSite <docs folder> <output folder>"); return 2; }
var (docs, output) = (args[0], args[1]);

// Sidebar: group, page (docs/<page>.md), title.
(string Group, string Page, string Title)[] pages =
{
    ("Start here", "getting-started", "Getting Started"),
    ("Guides", "writing-mods", "Writing Mods"),
    ("Guides", "tailcat-multiplayer", "NeoCat Multiplayer"),
    ("Guides", "levels-and-coop", "Maps, Enemies and Co-op Combat"),
    ("Reference", "csharp-subset", "C# Subset"),
    ("Reference", "sdk-reference", "SDK Reference"),
    ("Reference", "api-reference", "API Reference"),
    ("Reference", "cli", "Command Line"),
    ("Help", "troubleshooting", "Troubleshooting"),
    ("Maintainers", "maintaining", "Maintaining NeoRune"),
    ("Maintainers", "publishing-on-nexus", "Publishing on Nexus"),
};
var missing = Directory.GetFiles(docs, "*.md").Select(Path.GetFileNameWithoutExtension).Except(pages.Select(p => p.Page)).ToList();
if (missing.Count > 0) { Console.Error.WriteLine($"not in the sidebar: {string.Join(", ", missing)}"); return 1; }

// Heading ids like GitHub's, which the docs' own #links are written for.
var pipeline = new MarkdownPipelineBuilder().UseAutoIdentifiers(Markdig.Extensions.AutoIdentifiers.AutoIdentifierOptions.GitHub).UseAdvancedExtensions().Build();
Directory.CreateDirectory(output);
var ids = new Dictionary<string, HashSet<string>>();
var links = new List<(string From, string Page, string Id)>();
foreach (var (group, page, title) in pages)
{
    var body = Markdown.ToHtml(File.ReadAllText(Path.Combine(docs, page + ".md")), pipeline);
    // Links between documents point at the generated pages. (Links out of docs/, like ../samples, stay valid: the site sits
    // next to the samples in the release zip.)
    body = Regex.Replace(body, "href=\"([\\w-]+)\\.md(#[^\"]*)?\"", "href=\"$1.html$2\"");
    // Headings get a # link to themselves.
    body = Regex.Replace(body, "<(h[2-4]) id=\"([^\"]+)\">(.*?)</\\1>", "<$1 id=\"$2\">$3<a class=\"anchor\" href=\"#$2\">#</a></$1>");
    ids[page] = Regex.Matches(body, "id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
    foreach (Match m in Regex.Matches(body, "href=\"(?:([\\w-]+)\\.html)?#([^\"]+)\""))
        links.Add((page, m.Groups[1].Success ? m.Groups[1].Value : page, m.Groups[2].Value));

    var html = new StringBuilder();
    html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
    html.Append($"<meta name=\"theme-color\" content=\"#0b0d10\"><title>{WebUtility.HtmlEncode(title)} · NeoRune Docs</title><link rel=\"stylesheet\" href=\"styles.css\"></head><body>");
    html.Append("<header class=\"topbar\"><div class=\"topinner\"><a class=\"brand\" href=\"getting-started.html\"><span class=\"mark\">N</span><span>NeoRune</span><span class=\"version\">docs</span></a>");
    html.Append("<span class=\"searchhint\"><span class=\"kbd\">C#</span> → Blueprint bytecode</span><button class=\"menu\" aria-label=\"Toggle navigation\">☰</button></div></header>");
    html.Append("<aside class=\"sidebar\">");
    foreach (var g in pages.GroupBy(p => p.Group))
    {
        html.Append($"<div class=\"nav-group\"><div class=\"nav-label\">{g.Key}</div>");
        foreach (var p in g)
            html.Append($"<a class=\"nav-link{(p.Page == page ? " active" : "")}\" href=\"{p.Page}.html\">{WebUtility.HtmlEncode(p.Title)}</a>");
        html.Append("</div>");
    }
    html.Append($"</aside><main class=\"layout\"><article class=\"content doc\"><div class=\"eyebrow\">{group}</div>");
    html.Append(body);
    html.Append("<div class=\"footer\">NeoRune documentation</div></article></main><script src=\"site.js\"></script></body></html>");
    File.WriteAllText(Path.Combine(output, page + ".html"), html.ToString());
}
// Every #link has to land on a heading.
var broken = links.Where(l => !ids.TryGetValue(l.Page, out var known) || !known.Contains(l.Id)).ToList();
foreach (var (from, target, id) in broken) Console.Error.WriteLine($"{from}.md: broken link to {target}#{id}");
if (broken.Count > 0) return 1;

File.WriteAllText(Path.Combine(output, "index.html"), "<!doctype html><meta http-equiv=\"refresh\" content=\"0; url=getting-started.html\"><title>NeoRune Docs</title>");
foreach (var asset in new[] { "styles.css", "site.js" })
    File.Copy(Path.Combine(AppContext.BaseDirectory, asset), Path.Combine(output, asset), true);
Console.WriteLine($"Docs site: {pages.Length} pages in {output}");
return 0;
