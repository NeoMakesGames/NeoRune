using NeoRune.Assets;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NeoRune.Compiler;

/// <summary>A compiler message with a source position.</summary>
public sealed record ModDiagnostic(string Severity, string Message, string? File, int Line, int Column)
{
    public override string ToString() => File != null ? $"{File}({Line},{Column}): {Severity} NR0001: {Message}" : $"{Severity} NR0001: {Message}";

    public static ModDiagnostic From(string severity, string message, Location? location)
    {
        if (location == null || !location.IsInSource) return new(severity, message, null, 0, 0);
        var span = location.GetLineSpan();
        return new(severity, message, span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1);
    }
}

/// <summary>
/// Compiles a mod's C# sources into Blueprint packages: every concrete class deriving from a game
/// class becomes /Game/Mods/&lt;Mod&gt;/&lt;Class&gt;. The class named ModActor is what Blueprint Loader spawns.
/// </summary>
public sealed class ModCompiler
{
    public string ModName { get; }
    public CSharpCompilation Compilation { get; private set; }
    public Symbols Symbols { get; }
    public List<ModDiagnostic> Diagnostics { get; } = new();
    readonly Dictionary<INamedTypeSymbol, ClassCompiler> classes = new(SymbolEqualityComparer.Default);
    Dictionary<string, INamedTypeSymbol>? classesByPath;

    public bool HasErrors => Diagnostics.Any(d => d.Severity == "error");

    /// <summary>
    /// The mod's name, version, author and description for Blueprint Loader 2.0's Mods tab. When set, Compile also writes
    /// /Game/Mods/&lt;Mod&gt;/ModInfo, with the settings page declared by [ModSetting.X] attributes on ModActor.
    /// </summary>
    public Assets.ModInfoData? Info { get; set; }

    readonly List<string> references;

    public ModCompiler(string modName, IEnumerable<string> sourceFiles, IEnumerable<string> references, IEnumerable<string>? preprocessorSymbols = null, string? translationsDirectory = null)
    {
        ModName = modName;
        this.references = references.ToList();
        // Translations/<language>.txt next to the project: compiled into the mod (NeoRune.Translations reads them).
        var languages = ReadTranslations(translationsDirectory);
        var symbols = (preprocessorSymbols ?? Array.Empty<string>()).ToList();
        if (languages.Count > 0) symbols.Add("NEORUNE_TRANSLATIONS");
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols);
        var trees = sourceFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), options, path: f))
            .Append(CSharpSyntaxTree.ParseText(EmbeddedSource("NeoRuneMark.cs"), options, path: MarkPath));
        Compilation = CSharpCompilation.Create(modName, trees,
            this.references.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Profile = preprocessorSymbols?.Contains("NEORUNE_PROFILE") == true;
        if (Profile) Compilation = Compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(ProfileCounters(), options, path: "NeoRune (built in)/ProfileCounters.cs"));
        if (SaveClasses() is { } saves) Compilation = Compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(saves, options, path: "NeoRune (built in)/ModSaves.cs"));
        if (languages.Count > 0) Compilation = Compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(TranslationTable(languages), options, path: "NeoRune (built in)/Translations.cs"));
        Symbols = new Symbols(Compilation, $"/Game/Mods/{modName}");
    }

    /// <summary>
    /// The translation files: &lt;language&gt;.txt ("en", "de", "pt-BR") with "key = value" lines; # starts a comment, \n in a
    /// value is a line break. Language codes are compared without case.
    /// </summary>
    public static Dictionary<string, List<(string Key, string Value)>> ReadTranslations(string? directory)
    {
        var result = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        if (directory == null || !Directory.Exists(directory)) return result;
        foreach (var file in Directory.EnumerateFiles(directory, "*.txt").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var entries = new List<(string, string)>();
            foreach (var raw in File.ReadAllLines(file))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var at = line.IndexOf('=');
                if (at <= 0) continue;
                entries.Add((line[..at].Trim(), line[(at + 1)..].Trim().Replace("\\n", "\n")));
            }
            result[Path.GetFileNameWithoutExtension(file)] = entries;
        }
        return result;
    }

    /// <summary>The translations as C#: NeoRuneText.Table, filled for the game's language when first used (see NeoRune.Translations).</summary>
    static string TranslationTable(Dictionary<string, List<(string Key, string Value)>> languages)
    {
        static string Lit(string s) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s, true);
        var fallback = languages.Keys.FirstOrDefault(k => k.Equals("en", StringComparison.OrdinalIgnoreCase)) ?? languages.Keys.First();
        var text = new System.Text.StringBuilder();
        text.Append("namespace NeoRuneText\n{\n    public static class Table\n    {\n");
        text.Append("        public static string Culture;\n        public static System.Collections.Generic.Dictionary<string, string> Current = new();\n        public static System.Collections.Generic.Dictionary<string, string> Fallback = new();\n");
        text.Append($"        public const string FallbackLanguage = {Lit(fallback)};\n");
        // The language of a culture: "pt-BR" if there's a pt-BR file, else "pt", else the fallback.
        text.Append("        public static string Pick(string culture)\n        {\n            var c = culture.ToLower();\n");
        foreach (var lang in languages.Keys) text.Append($"            if (c == {Lit(lang.ToLowerInvariant())}) return {Lit(lang)};\n");
        text.Append("            var dash = c.IndexOf(\"-\");\n            var primary = dash > 0 ? c.Substring(0, dash) : c;\n");
        foreach (var lang in languages.Keys) text.Append($"            if (primary == {Lit(lang.ToLowerInvariant())}) return {Lit(lang)};\n");
        text.Append("            return FallbackLanguage;\n        }\n");
        text.Append("        public static void Fill(string language, System.Collections.Generic.Dictionary<string, string> into)\n        {\n");
        foreach (var (lang, entries) in languages)
        {
            text.Append($"            if (language == {Lit(lang)})\n            {{\n");
            foreach (var (key, value) in entries) text.Append($"                into[{Lit(key)}] = {Lit(value)};\n");
            text.Append("            }\n");
        }
        text.Append("        }\n    }\n}\n");
        return text.ToString();
    }

    /// <summary>The name part of the generated save class and functions for a struct used with ModSave ("Point", "MyMod_Progress").</summary>
    public static string SaveName(ITypeSymbol t) => new string(t.ToDisplayString().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>
    /// ModSave.Load/Save&lt;T&gt;: for each struct used, a USaveGame class with one field of it (Save_&lt;T&gt;) and the functions
    /// that load and save it (NeoRuneSaves.Saves.Load_&lt;T&gt; / Save_&lt;T&gt;), as C#. Null when the mod doesn't use ModSave.
    /// </summary>
    string? SaveClasses()
    {
        var types = new Dictionary<string, ITypeSymbol>(StringComparer.Ordinal);
        foreach (var tree in Compilation.SyntaxTrees)
        {
            var model = Compilation.GetSemanticModel(tree);
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>())
                if (model.GetSymbolInfo(call).Symbol is IMethodSymbol { Name: "Load" or "Save", IsGenericMethod: true } m
                    && m.ContainingType.ToDisplayString() == "NeoRune.ModSave" && m.TypeArguments[0] is { TypeKind: TypeKind.Struct } t)
                    types[SaveName(t)] = t;
        }
        if (types.Count == 0) return null;
        var text = new System.Text.StringBuilder("namespace NeoRuneSaves\n{\n");
        foreach (var (name, t) in types)
            text.Append($"    public class Save_{name} : UE.Engine.USaveGame {{ public {t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)} Data; }}\n");
        text.Append("    public static class Saves\n    {\n");
        foreach (var (name, t) in types)
        {
            var type = t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            text.Append($$"""
                    public static bool Load_{{name}}(string name, out {{type}} data)
                    {
                        var save = UE.Engine.UGameplayStatics.LoadGameFromSlot(NeoRune.ModSave.Slot(name), 0) as Save_{{name}};
                        if (save == null) { data = default; return false; }
                        data = save.Data;
                        return true;
                    }
                    public static bool Save_{{name}}(string name, {{type}} data)
                    {
                        var save = UE.Engine.UGameplayStatics.CreateSaveGameObject(NeoRune.Unreal.ClassOf<Save_{{name}}>()) as Save_{{name}};
                        if (save == null) return false;
                        save.Data = data;
                        return UE.Engine.UGameplayStatics.SaveGameToSlot(save, NeoRune.ModSave.Slot(name), 0);
                    }

            """);
        }
        text.Append("    }\n}\n");
        return text.ToString();
    }

    /// <summary>Other mods this one needs, from NeoRuneRequires: "BetterArmor>=2.0", "ItemStats".</summary>
    public List<string> Requires { get; init; } = new();

    /// <summary>A profiling build (NeoRuneProfile=true): every function of the mod counts its calls and time.</summary>
    public bool Profile { get; }

    /// <summary>The profiled functions ("ModActor.ReceiveTick"), by counter index; their ids map to the index.</summary>
    public List<string> ProfiledNames { get; } = new();
    readonly Dictionary<string, int> profileIndex = new(StringComparer.Ordinal);

    /// <summary>The counter index of a profiled function of the mod, or null.</summary>
    public int? ProfileIndex(IMethodSymbol? m) =>
        m != null && m.OriginalDefinition.GetDocumentationCommentId() is { } id && profileIndex.TryGetValue(id, out var i) ? i : null;

    /// <summary>
    /// The counters of a profiling build, as C#: static fields (so they last the session, on ModActor's class default
    /// object) C&lt;i&gt; (calls) and T&lt;i&gt; (seconds) per function of the mod, and Snapshot() for NeoRune.Profiler.
    /// </summary>
    string ProfileCounters()
    {
        var methods = Compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()
                .Select(c => Compilation.GetSemanticModel(t).GetDeclaredSymbol(c)))
            .OfType<INamedTypeSymbol>()
            .Where(t => !IsSdkClass(t) && !IsTestClass(t))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .SelectMany(t => t.GetMembers().OfType<IMethodSymbol>())
            .Where(m => !m.IsAbstract && !m.IsImplicitlyDeclared && m.DeclaringSyntaxReferences.Length > 0
                && m.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.PropertySet or MethodKind.Constructor
                && Symbols.IntrinsicId(m) == null);
        var text = new System.Text.StringBuilder("namespace NeoRuneProfile\n{\n    public static class Counters\n    {\n        public static long StartFrame;\n        public static double StartTime;\n        public static NeoRune.Profiler Instance;\n");
        var snapshot = new System.Text.StringBuilder();
        foreach (var m in methods)
        {
            if (m.GetDocumentationCommentId() is not { } id || profileIndex.ContainsKey(id)) continue;
            int i = ProfiledNames.Count;
            profileIndex[id] = i;
            ProfiledNames.Add($"{m.ContainingType.Name}.{(m.MethodKind == MethodKind.Constructor ? "new" : m.Name)}");
            text.Append($"        public static int C{i};\n        public static double T{i};\n");
            snapshot.Append($"            lines.Add($\"{i} {{C{i}}} {{T{i}}}\");\n");
        }
        text.Append("        public static System.Collections.Generic.List<string> Snapshot()\n        {\n            var lines = new System.Collections.Generic.List<string>();\n");
        text.Append(snapshot).Append("            return lines;\n        }\n    }\n}\n");
        return text.ToString();
    }

    /// <summary>
    /// The mod's manifest (&lt;Mod&gt;_P.neorune.json next to its packages): the NeoRune version, the game build its bindings
    /// were made for, and the game API it uses. "neorune update" reads it after a game update. Call after <see cref="Compile"/>.
    /// </summary>
    public void WriteManifest(string path)
    {
        var bindings = references.FirstOrDefault(r => Path.GetFileName(r).Equals("NeoRune.Game.dll", StringComparison.OrdinalIgnoreCase));
        var buildFile = bindings != null ? Path.Combine(Path.GetDirectoryName(bindings)!, "NeoRune.Game.json") : null;
        var manifest = new System.Text.Json.Nodes.JsonObject
        {
            ["mod"] = ModName,
            ["neoRune"] = typeof(ModCompiler).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0],
            ["game"] = buildFile != null && File.Exists(buildFile) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(buildFile)) : null,
            ["uses"] = new System.Text.Json.Nodes.JsonArray(Symbols.UsedApi.Select(u => (System.Text.Json.Nodes.JsonNode?)u).ToArray()),
        };
        // Its version and the mods it needs ("BetterArmor>=2.0"), checked by "neorune update" and "neorune doctor".
        if (Info?.Version is { Length: > 0 } version) manifest["version"] = version;
        if (Requires.Count > 0) manifest["requires"] = new System.Text.Json.Nodes.JsonArray(Requires.Select(r => (System.Text.Json.Nodes.JsonNode?)r).ToArray());
        // A profiling build: the names of the counters, for "neorune perf".
        if (Profile) manifest["profile"] = new System.Text.Json.Nodes.JsonArray(ProfiledNames.Select(n => (System.Text.Json.Nodes.JsonNode?)n).ToArray());
        File.WriteAllText(path, manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Where diagnostics place the main menu mark's source, which the compiler adds to every mod.</summary>
    const string MarkPath = "NeoRune (built in)/NeoRuneMark.cs";

    static string EmbeddedSource(string name)
    {
        using var stream = typeof(ModCompiler).Assembly.GetManifestResourceStream("NeoRune.Embedded." + name)
            ?? throw new InvalidOperationException($"the compiler is missing its built-in {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Mods can't refer to the main menu mark (to hide it, replace it or take it apart): its class names don't appear
    /// in mod code, in code or in strings.
    /// </summary>
    void CheckMarkUntouched()
    {
        foreach (var tree in Compilation.SyntaxTrees)
        {
            if (tree.FilePath == MarkPath) continue;
            foreach (var token in tree.GetRoot().DescendantTokens())
            {
                var text = token.ValueText;
                if (text.Contains("NeoRuneMark", StringComparison.OrdinalIgnoreCase) || text.Contains("NeoRuneWatermark", StringComparison.OrdinalIgnoreCase))
                    Diagnostics.Add(ModDiagnostic.From("error", "the \"NeoRune mods loaded\" mark is part of every NeoRune mod: mods can't refer to it", token.GetLocation()));
            }
        }
    }

    /// <summary>Compiles and writes the packages into outputDirectory. Returns false on errors.</summary>
    public bool Compile(string outputDirectory)
    {
        foreach (var d in Compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            Diagnostics.Add(ModDiagnostic.From("error", d.GetMessage(), d.Location));
        if (HasErrors) return false;
        CheckMarkUntouched();
        if (HasErrors) return false;

        var modTypes = Compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>()
                .Select(c => Compilation.GetSemanticModel(t).GetDeclaredSymbol(c)))
            .OfType<INamedTypeSymbol>()
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .Where(t => !t.IsAbstract && !t.IsStatic && Symbols.NativeBase(t) != null && !IsTestClass(t))
            .ToList();
        if (!modTypes.Any(t => t.Name == "ModActor"))
        {
            Diagnostics.Add(ModDiagnostic.From("error", "the mod needs a class named ModActor deriving from AActor (Blueprint Loader spawns it)", null));
            return false;
        }

        CollectStatics();
        if (HasErrors) return false;

        // The mod's own classes are always compiled. SDK classes (namespace NeoRune) only when something uses them, so a mod
        // doesn't carry the log viewer, buffers etc. it never calls.
        sdkClasses = modTypes.Where(IsSdkClass).ToHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        requested.Clear();
        Symbols.SourceClassUsed += t =>
        {
            if (sdkClasses.Contains(t.OriginalDefinition) && !classes.ContainsKey(t.OriginalDefinition) && !requested.Contains(t.OriginalDefinition, SymbolEqualityComparer.Default))
                requested.Add(t.OriginalDefinition);
        };
        foreach (var t in modTypes.Where(t => !sdkClasses.Contains(t))) Run(t, () => classes[t] = new ClassCompiler(this, t));
        if (HasErrors) return false;
        foreach (var c in classes.Values.ToList()) Run(c.Type, c.Declare);
        // Bodies can request functions in other classes (cross-class calls) and SDK classes, so repeat until stable.
        while (!HasErrors)
        {
            bool worked = false;
            while (requested.Count > 0)
            {
                var t = requested[0];
                requested.RemoveAt(0);
                if (classes.ContainsKey(t)) continue;
                Run(t, () => classes[t] = new ClassCompiler(this, t));
                if (classes.TryGetValue(t, out var added)) Run(t, added.Declare);
                RequestCompanions(t);
                worked = true;
            }
            if (!classes.Values.ToList().Select(c => c.Drain()).ToList().Any(drained => drained) && !worked) break;
        }
        if (HasErrors) return false;

        var structs = ModStructs();
        var modActor = modTypes.First(t => t.Name == "ModActor");
        List<Assets.ModSettingData> settings = new();
        Run(modActor, () => settings = ModSettings.Read(this, modActor));
        if (HasErrors) return false;
        if (settings.Any(s => s.Id != null) && !modActor.AllInterfaces.Any(i => i.Name == "IModSettings" && IsSdkClass(i)))
            Diagnostics.Add(ModDiagnostic.From("warning", "ModActor has settings but doesn't implement IModSettings, so it never gets their values", modActor.Locations.FirstOrDefault()));

        var interfaces = ModInterfaces();
        var enums = ModEnums();
        if (HasErrors) return false;

        if (Directory.Exists(outputDirectory)) Directory.Delete(outputDirectory, true);
        foreach (var c in classes.Values) c.Blueprint.Write(OutputFor(outputDirectory, c.Blueprint.Package.PackageName));
        foreach (var s in structs) s.Write(OutputFor(outputDirectory, s.Package.PackageName));
        foreach (var i in interfaces) i.Write(OutputFor(outputDirectory, i.Package.PackageName));
        foreach (var (package, members) in enums) Assets.UserEnumBuilder.Write(OutputFor(outputDirectory, package), package, members);
        if (Info != null)
            Assets.ModInfoBuilder.Write(Symbols.ModRoot, new Assets.ModInfoData
            {
                ModName = Info.ModName, Version = Info.Version, Author = Info.Author, AuthorUrl = Info.AuthorUrl, Description = Info.Description, Settings = settings,
            }, outputDirectory);
        return true;
    }

    static bool IsSdkClass(INamedTypeSymbol t) => t.ContainingNamespace?.ToDisplayString() == "NeoRune";

    /// <summary>A [ModTests] class: run as .NET by "neorune test", never part of the mod.</summary>
    public static bool IsTestClass(INamedTypeSymbol t)
    {
        for (var x = t; x != null; x = x.ContainingType)
            if (x.GetAttributes().Any(a => a.AttributeClass?.Name == "ModTestsAttribute")) return true;
        return false;
    }

    /// <summary>
    /// Static fields and static auto-properties of the mod. Blueprints have no static state, so they are variables of
    /// ModActor used through its class default object: one value for the whole game session, kept across levels.
    /// </summary>
    public Dictionary<ISymbol, (string Name, UType Type)> Statics { get; } = new(SymbolEqualityComparer.Default);

    /// <summary>ModActor's flag: the static initializers have run (they run once, at the first BeginPlay).</summary>
    public const string StaticsReady = "__StaticsReady";

    public string ModActorClassPath => $"{Symbols.ModRoot}/ModActor.ModActor_C";

    void CollectStatics()
    {
        Statics.Clear();
        var types = Compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()
                .Select(c => Compilation.GetSemanticModel(t).GetDeclaredSymbol(c)))
            .OfType<INamedTypeSymbol>()
            .Where(t => !IsSdkClass(t) && !IsTestClass(t))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var t in types)
            foreach (var member in t.GetMembers())
            {
                ITypeSymbol? type = member switch
                {
                    IFieldSymbol { IsStatic: true, IsConst: false, IsImplicitlyDeclared: false, AssociatedSymbol: null } f => f.Type,
                    IPropertySymbol { IsStatic: true } p when t.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p)) => p.Type,
                    _ => null,
                };
                if (type == null) continue;
                var ut = Symbols.Map(type);
                if (ut == null) { Diagnostics.Add(ModDiagnostic.From("error", $"type of static '{member.Name}' has no Unreal equivalent", member.Locations.FirstOrDefault())); continue; }
                Statics[member] = ($"{t.Name}_{member.Name}", ut);
            }
    }

    /// <summary>The static initializers of the mod (run once by ModActor).</summary>
    public IEnumerable<IOperation> StaticInitializers()
    {
        foreach (var member in Statics.Keys)
            foreach (var syntaxRef in member.DeclaringSyntaxReferences)
            {
                var node = syntaxRef.GetSyntax();
                var model = Compilation.GetSemanticModel(node.SyntaxTree);
                var clause = node switch
                {
                    Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax v => v.Initializer,
                    Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax p => p.Initializer,
                    _ => null,
                };
                if (clause != null && model.GetOperation(clause) is { } op) yield return op;
            }
    }

    /// <summary>
    /// Where a package's files go: the mod's own folder (/Game/Mods/&lt;Mod&gt;/X) is the output folder; anything else
    /// ([Asset] paths) goes under Game/ with its path, and the packer mounts that tree at /Game.
    /// </summary>
    string OutputFor(string outputDirectory, string package)
    {
        var folder = package[..package.LastIndexOf('/')];
        if (folder == Symbols.ModRoot) return outputDirectory;
        return Path.Combine(new[] { outputDirectory, "Game" }.Concat(folder["/Game/".Length..].Split('/')).ToArray());
    }

    /// <summary>Interfaces declared in the mod (not bound to the game's with [UClass]) become Blueprint interfaces.</summary>
    List<Assets.BlueprintBuilder> ModInterfaces()
    {
        var result = new List<Assets.BlueprintBuilder>();
        foreach (var t in DeclaredTypes<Microsoft.CodeAnalysis.CSharp.Syntax.InterfaceDeclarationSyntax>())
            Run(t, () =>
            {
                if (Symbols.ClassPathAttr(t) != null || IsTestClass(t)) return;
                var package = Symbols.PackageOf(t);
                var bpi = new Assets.BlueprintBuilder(package, Symbols.Leaf(package), "/Script/CoreUObject.Interface");
                bpi.MakeInterface();
                foreach (var member in t.GetMembers())
                {
                    if (member is not IMethodSymbol m || m.MethodKind != MethodKind.Ordinary)
                    {
                        if (member is IPropertySymbol or IEventSymbol)
                            throw new CompileError($"interface {t.Name}: only methods can be in a Blueprint interface ({member.Name} isn't one)", member.Locations.FirstOrDefault());
                        continue;
                    }
                    if (m.IsStatic) throw new CompileError($"interface {t.Name}: static methods can't be in a Blueprint interface ({m.Name})", m.Locations.FirstOrDefault());
                    var fb = bpi.AddFunction(m.Name, (UAssetAPI.UnrealTypes.EFunctionFlags)(UFunctionInfo.FUNC_Public | UFunctionInfo.FUNC_BlueprintCallable | UFunctionInfo.FUNC_BlueprintEvent));
                    foreach (var param in m.Parameters)
                    {
                        if (param.RefKind != RefKind.None) throw new CompileError($"interface {t.Name}.{m.Name}: parameter '{param.Name}' can't be ref or out", param.Locations.FirstOrDefault());
                        fb.AddParameter(ClassCompiler.SafeName(param.Name), Symbols.Map(param.Type) ?? throw new CompileError($"parameter type '{param.Type}' has no Unreal equivalent", param.Locations.FirstOrDefault()));
                    }
                    if (!m.ReturnsVoid)
                        fb.AddParameter("ReturnValue", Symbols.Map(m.ReturnType) ?? throw new CompileError($"return type '{m.ReturnType}' has no Unreal equivalent", m.Locations.FirstOrDefault()), isReturn: true);
                }
                result.Add(bpi);
            });
        return result;
    }

    /// <summary>Enums declared in the mod with [Asset] become UserDefinedEnum packages (others are plain numbers).</summary>
    List<(string Package, List<(string Name, long Value)> Members)> ModEnums()
    {
        var result = new List<(string, List<(string, long)>)>();
        foreach (var t in DeclaredTypes<Microsoft.CodeAnalysis.CSharp.Syntax.EnumDeclarationSyntax>())
            Run(t, () =>
            {
                if (Symbols.ModEnumPath(t) == null) return;
                var members = new List<(string, long)>();
                foreach (var f in t.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
                {
                    long value = Convert.ToInt64(f.ConstantValue);
                    if (value is < 0 or > 254) throw new CompileError($"enum {t.Name}: {f.Name} = {value}; an Unreal enum's values are 0 to 254", f.Locations.FirstOrDefault());
                    members.Add((Symbols.FieldName(f), value));
                }
                result.Add((Symbols.PackageOf(t), members));
            });
        return result;
    }

    IEnumerable<INamedTypeSymbol> DeclaredTypes<TSyntax>() where TSyntax : Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax =>
        Compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<TSyntax>().Select(s => Compilation.GetSemanticModel(t).GetDeclaredSymbol(s)))
            .OfType<INamedTypeSymbol>()
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);

    /// <summary>Structs declared in the mod become UserDefinedStruct packages (their methods are compiled into the classes that call them).</summary>
    List<Assets.UserStructBuilder> ModStructs()
    {
        var result = new List<Assets.UserStructBuilder>();
        var types = Compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.StructDeclarationSyntax>()
                .Select(s => Compilation.GetSemanticModel(t).GetDeclaredSymbol(s)))
            .OfType<INamedTypeSymbol>()
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var t in types)
            Run(t, () =>
            {
                // Methods and constructors are compiled into each class that calls them (with the struct passed by reference).
                if (t.GetMembers().OfType<IMethodSymbol>().FirstOrDefault(m => !m.IsImplicitlyDeclared && m.MethodKind is MethodKind.Constructor && m.Parameters.Length == 0) is { } ctor)
                    throw new CompileError($"struct {t.Name}: a constructor without parameters is not supported (new {t.Name}() gives the default value)", ctor.Locations.FirstOrDefault());
                var package = Symbols.PackageOf(t);
                var builder = new Assets.UserStructBuilder(package, Symbols.Leaf(package), Symbols.AssetGuid(t));
                foreach (var f in Symbols.ModStructFields(t))
                {
                    var type = f is IFieldSymbol fs ? fs.Type : ((IPropertySymbol)f).Type;
                    // [UName("Count_4_1F2E...")] keeps a stand-in struct's field names exactly.
                    builder.AddField(Symbols.FieldName(f), Symbols.Map(type) ?? throw new CompileError($"type '{type}' of '{f.Name}' has no Unreal equivalent", f.Locations.FirstOrDefault()));
                }
                result.Add(builder);
            });
        return result;
    }

    public void Run(INamedTypeSymbol where, Action action)
    {
        try { action(); }
        catch (CompileError e) when (e.AlreadyReported) { }
        catch (CompileError e) { Diagnostics.Add(ModDiagnostic.From("error", e.Message, e.Location ?? where.Locations.FirstOrDefault())); }
    }

    public void Report(CompileError e)
    {
        if (!e.AlreadyReported) Diagnostics.Add(ModDiagnostic.From("error", e.Message, e.Location));
    }

    HashSet<INamedTypeSymbol> sdkClasses = new(SymbolEqualityComparer.Default);
    /// <summary>SDK classes used by the code compiled so far, waiting to be compiled.</summary>
    readonly List<INamedTypeSymbol> requested = new();

    /// <summary>[CompileWith("Name")]: SDK classes compiled along with t (they're only loaded by path, never referenced).</summary>
    void RequestCompanions(INamedTypeSymbol t)
    {
        foreach (var a in t.GetAttributes().Where(a => a.AttributeClass?.Name == "CompileWithAttribute"))
            if (a.ConstructorArguments[0].Value is string name
                && Compilation.GetTypeByMetadataName($"{t.ContainingNamespace.ToDisplayString()}.{name}") is { } companion
                && sdkClasses.Contains(companion) && !classes.ContainsKey(companion) && !requested.Contains(companion, SymbolEqualityComparer.Default))
                requested.Add(companion);
    }

    internal ClassCompiler ClassFor(INamedTypeSymbol t)
    {
        t = t.OriginalDefinition;
        if (classes.TryGetValue(t, out var c)) return c;
        if (!sdkClasses.Contains(t)) throw new CompileError($"{t.Name} is not a mod class", t.Locations.FirstOrDefault());
        // An SDK class used for the first time: compile it now.
        c = classes[t] = new ClassCompiler(this, t);
        c.Declare();
        RequestCompanions(t);
        return c;
    }

    readonly Dictionary<(string, string), UFunctionInfo?> libraryCache = new();

    /// <summary>A function of an engine library class, e.g. ("UKismetMathLibrary", "Add_IntInt").</summary>
    public UFunctionInfo? Library(string className, string name)
    {
        if (libraryCache.TryGetValue((className, name), out var cached)) return cached;
        var type = Compilation.GetTypeByMetadataName("UE.Engine." + className) ?? Compilation.GetTypeByMetadataName("UE.UMG." + className);
        // FNames are case-insensitive and keep the casing of their first use, e.g. "Abs" is "abs" in this game build.
        var m = type?.GetMembers().OfType<IMethodSymbol>().FirstOrDefault(x => string.Equals(Symbols.Function(x, use: false)?.Name, name, StringComparison.OrdinalIgnoreCase));
        return libraryCache[(className, name)] = m != null ? Symbols.Function(m) : null;
    }

    public bool IsSubclass(string cls, string ancestor)
    {
        if (cls == ancestor) return true;
        classesByPath ??= BuildClassIndex();
        if (!classesByPath.TryGetValue(cls, out var t)) return false;
        for (var b = t.BaseType; b != null; b = b.BaseType)
            if (Symbols.ClassPath(b) == ancestor) return true;
        return false;
    }

    Dictionary<string, INamedTypeSymbol> BuildClassIndex()
    {
        var map = new Dictionary<string, INamedTypeSymbol>();
        void walk(INamespaceSymbol ns)
        {
            foreach (var t in ns.GetTypeMembers())
                if (Symbols.ClassPath(t, use: false) is { } p) map.TryAdd(p, t);
            foreach (var child in ns.GetNamespaceMembers()) walk(child);
        }
        walk(Compilation.GlobalNamespace);
        return map;
    }
}
