using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace NeoRune.Cli;

/// <summary>One test's outcome.</summary>
sealed record TestResult(string Name, bool Passed, bool NeedsGame, string Message);

/// <summary>
/// neorune test: runs the mod's [ModTests] classes as normal .NET code, outside the game. The mod's C# and the SDK's are
/// compiled together into an in-memory assembly; each public method without parameters of a [ModTests] class is a test.
/// Calls into the game can't run (the game API is only stubs here): such a test is reported as needing the game.
/// </summary>
static class TestCommand
{
    public static int Run(Args a)
    {
        var project = PackCommand.FindProject(a.Get("project") ?? Environment.CurrentDirectory)
            ?? throw new InvalidOperationException("No mod project here: run it in the mod's folder, or pass --project <folder or .csproj>.");
        var dir = Path.GetDirectoryName(project)!;
        var sdkRoot = PackCommand.Properties(project, "NeoRuneSdkRoot")["NeoRuneSdkRoot"];
        if (sdkRoot.Length == 0 || !Directory.Exists(Path.Combine(sdkRoot, "ref")))
            throw new InvalidOperationException("Couldn't find the project's NeoRune.Sdk: build it once with dotnet build.");
        var sources = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Concat(Directory.EnumerateFiles(Path.Combine(sdkRoot, "src"), "*.cs", SearchOption.AllDirectories)).ToList();
        var results = RunTests(sources, Path.Combine(sdkRoot, "ref"), out var errors);
        if (errors.Count > 0)
        {
            foreach (var e in errors) Console.WriteLine(e);
            Console.WriteLine("The mod doesn't compile as .NET code: fix the errors above.");
            return 1;
        }
        if (results.Count == 0)
        {
            Console.WriteLine("No tests: add a class marked [ModTests] whose public methods check your logic with ModAssert.");
            return 0;
        }
        foreach (var r in results)
            Console.WriteLine(r.Passed ? $"  pass  {r.Name}" : r.NeedsGame ? $"  game  {r.Name}: {r.Message}" : $"  FAIL  {r.Name}: {r.Message}");
        int failed = results.Count(r => !r.Passed && !r.NeedsGame), game = results.Count(r => r.NeedsGame);
        Console.WriteLine();
        Console.WriteLine($"{results.Count(r => r.Passed)} passed, {failed} failed{(game > 0 ? $", {game} need the game (they call it: test those in game)" : "")}.");
        return failed > 0 ? 1 : 0;
    }

    /// <summary>Compiles the sources against the SDK's references and runs every [ModTests] method.</summary>
    internal static List<TestResult> RunTests(IReadOnlyList<string> sources, string refDir, out List<string> errors)
    {
        errors = new();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: new[] { "NEORUNE_TESTS" });
        var trees = sources.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), options, path: f)).ToList();
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var refs = Directory.EnumerateFiles(runtimeDir, "*.dll").Where(IsManaged)
            .Concat(new[] { Path.Combine(refDir, "NeoRune.Abstractions.dll"), Path.Combine(refDir, "NeoRune.Game.dll") })
            .Select(r => MetadataReference.CreateFromFile(r));
        var compilation = CSharpCompilation.Create("ModTests_" + Guid.NewGuid().ToString("N"), trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        if (!emitted.Success)
        {
            errors.AddRange(emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
            return new();
        }
        var context = new AssemblyLoadContext("neorune-test", isCollectible: true);
        context.Resolving += (ctx, name) =>
        {
            var file = Path.Combine(refDir, name.Name + ".dll");
            return File.Exists(file) ? ctx.LoadFromAssemblyPath(file) : null;
        };
        image.Position = 0;
        var assembly = context.LoadFromStream(image);
        var results = new List<TestResult>();
        try
        {
            foreach (var type in assembly.GetTypes().Where(t => t.GetCustomAttributes(false).Any(x => x.GetType().Name == "ModTestsAttribute")).OrderBy(t => t.Name))
            {
                object? instance = null;
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m.GetParameters().Length == 0 && !m.IsSpecialName && !m.IsGenericMethodDefinition).OrderBy(m => m.MetadataToken))
                {
                    var name = $"{type.Name}.{method.Name}";
                    try
                    {
                        if (!method.IsStatic) instance ??= Activator.CreateInstance(type);
                        method.Invoke(method.IsStatic ? null : instance, null);
                        results.Add(new TestResult(name, true, false, ""));
                    }
                    catch (Exception e)
                    {
                        var inner = e is TargetInvocationException { InnerException: { } x } ? x : e;
                        results.Add(Describe(name, inner));
                    }
                }
            }
        }
        finally { context.Unload(); }
        return results;
    }

    static TestResult Describe(string name, Exception e)
    {
        if (e.GetType().Name == "ModAssertException") return new TestResult(name, false, false, e.Message);
        // The game's API is stubs outside the game: a call into it ends up in NeoRune.Game (or an intrinsic) and throws.
        var gameFrame = new StackTrace(e).GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Assembly.GetName().Name is "NeoRune.Game");
        if (gameFrame != null) return new TestResult(name, false, true, $"calls the game ({gameFrame.DeclaringType!.Name}.{gameFrame.Name})");
        if (e is InvalidOperationException && e.Message.Contains("only run inside the game")) return new TestResult(name, false, true, "uses a game-only feature (names, classes, the mod's name...)");
        return new TestResult(name, false, false, $"{e.GetType().Name}: {e.Message}");
    }

    static bool IsManaged(string file)
    {
        try { AssemblyName.GetAssemblyName(file); return true; }
        catch (BadImageFormatException) { return false; }
    }
}
