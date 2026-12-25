namespace NeoRune.Cli;

sealed class UsageException(string message) : Exception(message);

/// <summary>Minimal "--name value" / "--flag" parser. Repeated options accumulate. "@file" expands a response file (one argument per line).</summary>
sealed class Args
{
    readonly Dictionary<string, List<string>> options = new();
    public List<string> Positional { get; } = new();

    public Args(IEnumerable<string> args)
    {
        string? pendingName = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--"))
            {
                if (pendingName != null) Add(pendingName, "true");
                pendingName = arg[2..];
                var eq = pendingName.IndexOf('=');
                if (eq >= 0) { Add(pendingName[..eq], pendingName[(eq + 1)..]); pendingName = null; }
            }
            else if (pendingName != null) { Add(pendingName, arg); pendingName = null; }
            else Positional.Add(arg);
        }
        if (pendingName != null) Add(pendingName, "true");
    }

    void Add(string name, string value)
    {
        if (!options.TryGetValue(name, out var list)) options[name] = list = new();
        list.Add(value);
    }

    /// <summary>The names of the options given, without "--".</summary>
    public IEnumerable<string> Names => options.Keys;

    public string? Get(string name) => options.TryGetValue(name, out var v) ? v[^1] : null;
    public string Require(string name) => Get(name) ?? throw new UsageException($"--{name} is required");
    public IReadOnlyList<string> All(string name) => options.TryGetValue(name, out var v) ? v : Array.Empty<string>();
    public bool Flag(string name) => Get(name) is "true" or "1" or "yes";

    public static List<string> Expand(IEnumerable<string> args)
    {
        var result = new List<string>();
        foreach (var a in args)
        {
            if (a.Length > 1 && a.StartsWith('@'))
            {
                if (!File.Exists(a[1..])) throw new UsageException($"response file {a[1..]} not found");
                result.AddRange(File.ReadAllLines(a[1..]).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).Select(l => l.Trim('"')));
            }
            else result.Add(a);
        }
        return result;
    }
}
