using System.Reflection;
using NeoRune.Cli;

// neorune: NeoRune command line. Run without arguments for help.
List<string> all;
try { all = Args.Expand(args); }
catch (UsageException e) { Console.Error.WriteLine($"neorune: {e.Message}"); return 2; }
if (all.Count == 0 || all[0] is "-h" or "--help" or "help")
{
    // "neorune help log" prints only that command's help.
    if (all.Count > 1 && all[0] == "help" && Commands.HelpFor(all[1]) is { } one) { Console.WriteLine(one); return 0; }
    Console.WriteLine(Commands.Help);
    return 0;
}
if (all[0] is "--version" or "-v" or "version")
{
    var version = typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    Console.WriteLine($"neorune {version.Split('+')[0]}");
    return 0;
}
if (all.Skip(1).Any(x => x is "-h" or "--help") && Commands.HelpFor(all[0]) is { } commandHelp) { Console.WriteLine(commandHelp); return 0; }
try
{
    var a = new Args(all.Skip(1));
    Commands.WarnUnknownOptions(all[0], a);
    return all[0] switch
    {
        "build" => Commands.Build(a),
        "install" => Commands.Install(a),
        "discover" => Commands.Discover(a),
        "bindings" => Commands.Bindings(a),
        "diff" => Commands.Diff(a),
        "disasm" => Commands.Disasm(a),
        "log" => LogCommand.Run(a),
        "doctor" => DoctorCommand.Run(a),
        "crash" => CrashCommand.Run(a),
        "update" => UpdateCommand.Run(a),
        "tune" => TuneCommand.Run(a),
        "perf" => PerfCommand.Run(a),
        "pack" => PackCommand.Run(a),
        "test" => TestCommand.Run(a),
        // Maintainer commands, not listed in the help.
        "inspect" => DevCommands.Inspect(a),
        "apidocs" => ApiDocsCommand.Run(a),
        "json" => DevCommands.Json(a),
        "roundtrip" => DevCommands.Roundtrip(a),
        "phase0" => DevCommands.Phase0(a),
        "wwise-asset-compare" => DevCommands.WwiseAssetCompare(a),
        "seed" => SeedCommand.Run(a),
        _ => throw new UsageException($"unknown command '{all[0]}'{Commands.DidYouMean(all[0], Commands.Names)}"),
    };
}
catch (UsageException e)
{
    var help = Commands.HelpFor(all[0]);
    Console.Error.WriteLine($"neorune: {e.Message}\n\n{help ?? Commands.Help}");
    if (help != null) Console.Error.WriteLine("\nRun \"neorune help\" for every command.");
    return 2;
}
catch (Exception e) when (e is InvalidOperationException or FileNotFoundException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"neorune: error: {e.Message}");
    if (Environment.GetEnvironmentVariable("NEORUNE_DEBUG") is { Length: > 0 }) Console.Error.WriteLine(e);
    return 1;
}
catch (Exception e)
{
    // Anything else is a NeoRune bug: one readable line, the details only on request.
    Console.Error.WriteLine($"neorune: internal error in '{all[0]}': {e.GetType().Name}: {e.Message}");
    if (Environment.GetEnvironmentVariable("NEORUNE_DEBUG") is { Length: > 0 }) Console.Error.WriteLine(e);
    else Console.Error.WriteLine("Set NEORUNE_DEBUG=1 and run it again for the full details, and include them when you report the problem.");
    return 1;
}
