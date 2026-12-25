using NeoRune.Discovery;

namespace NeoRune.Bindings;

/// <summary>
/// Compares two API dumps and lists what can break mods: removed types/members and changed
/// signatures. Additions are not reported.
/// </summary>
public static class ApiDiff
{
    public static List<string> Compare(ApiDump oldDump, ApiDump newDump) => Changes(oldDump, newDump).Select(c => c.Text).ToList();

    /// <summary>
    /// The changes, each with its Subject: the path of the type ("/Script/Engine.Actor"), function ("path:Name") or
    /// property ("path.Name") it is about, the same keys a mod's manifest lists in "uses".
    /// </summary>
    public static List<ApiChange> Changes(ApiDump oldDump, ApiDump newDump)
    {
        var report = new List<ApiChange>();
        var newTypes = newDump.Types.GroupBy(t => t.Path).ToDictionary(g => g.Key, g => g.First());
        foreach (var o in oldDump.Types)
        {
            // Blueprint classes only appear when loaded, so their absence is not a removal.
            if (o.Path.StartsWith("/Game/")) continue;
            if (!newTypes.TryGetValue(o.Path, out var n)) { report.Add(new(o.Path, $"removed {o.Kind} {o.Path}")); continue; }
            if (o.Super != n.Super) report.Add(new(o.Path, $"changed {o.Path}: parent {o.Super} -> {n.Super}"));
            var newProps = (n.Properties ?? new()).ToDictionary(p => p.Name, p => p);
            foreach (var p in o.Properties ?? new())
            {
                if (!newProps.TryGetValue(p.Name, out var np)) report.Add(new($"{o.Path}.{p.Name}", $"removed property {o.Path}.{p.Name}"));
                else if (np.Type.ToString() != p.Type.ToString()) report.Add(new($"{o.Path}.{p.Name}", $"changed property {o.Path}.{p.Name}: {p.Type} -> {np.Type}"));
            }
            var newFns = (n.Functions ?? new()).GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First());
            foreach (var f in o.Functions ?? new())
            {
                if (!newFns.TryGetValue(f.Name, out var nf)) { report.Add(new($"{o.Path}:{f.Name}", $"removed function {o.Path}:{f.Name}")); continue; }
                var os = Signature(f); var ns = Signature(nf);
                if (os != ns) report.Add(new($"{o.Path}:{f.Name}", $"changed function {o.Path}:{f.Name}: ({os}) -> ({ns})"));
                const uint relevant = Flags.FUNC_Static | Flags.FUNC_Native | Flags.FUNC_Final | Flags.FUNC_BlueprintEvent;
                if ((f.Flags & relevant) != (nf.Flags & relevant)) report.Add(new($"{o.Path}:{f.Name}", $"changed function {o.Path}:{f.Name}: flags 0x{f.Flags:x} -> 0x{nf.Flags:x}"));
            }
            if (o.Kind == "enum")
            {
                var newValues = (n.Values ?? new()).ToDictionary(v => v.Name, v => v.Value);
                foreach (var v in o.Values ?? new())
                    if (!newValues.TryGetValue(v.Name, out var nv)) report.Add(new(o.Path, $"removed enum value {o.Path}::{v.Name}"));
                    else if (nv != v.Value) report.Add(new(o.Path, $"changed enum value {o.Path}::{v.Name}: {v.Value} -> {nv}"));
            }
        }
        return report;
    }

    static string Signature(ApiFunction f) =>
        string.Join(", ", f.Params.Select(p => $"{p.Name}:{p.Type}:{p.Flags & (Flags.CPF_Parm | Flags.CPF_OutParm | Flags.CPF_ReturnParm | Flags.CPF_ReferenceParm | Flags.CPF_ConstParm):x}"));
}

/// <summary>One API change: what it's about (a path as in a mod manifest's "uses") and how it reads.</summary>
public sealed record ApiChange(string Subject, string Text)
{
    /// <summary>Whether a mod using these API paths is affected (a removed or changed type affects everything in it).</summary>
    public bool Affects(IReadOnlyCollection<string> uses) =>
        uses.Contains(Subject) || uses.Any(u => u.StartsWith(Subject + ":", StringComparison.Ordinal) || u.StartsWith(Subject + ".", StringComparison.Ordinal));
}
