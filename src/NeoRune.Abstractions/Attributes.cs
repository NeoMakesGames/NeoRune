using System;

namespace NeoRune
{
    /// <summary>Binds a C# class to an Unreal class (native, AngelScript or Blueprint).</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, Inherited = false)]
    public sealed class UClassAttribute : Attribute
    {
        public string Path { get; }
        public UClassAttribute(string path) => Path = path;
    }

    /// <summary>Binds a C# struct to an Unreal script struct.</summary>
    [AttributeUsage(AttributeTargets.Struct, Inherited = false)]
    public sealed class UStructAttribute : Attribute
    {
        public string Path { get; }
        public int Size { get; }
        public UStructAttribute(string path, int size) { Path = path; Size = size; }
    }

    /// <summary>Binds a C# enum to an Unreal enum.</summary>
    [AttributeUsage(AttributeTargets.Enum, Inherited = false)]
    public sealed class UEnumAttribute : Attribute
    {
        public string Path { get; }
        public UEnumAttribute(string path) => Path = path;
    }

    /// <summary>
    /// Binds a method to a UFunction. Signature lists the parameters in declaration order as
    /// "name:descriptor:flags" separated by ';' (flags = hex EPropertyFlags); see NeoRune.Assets.UType.Parse.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class UFunctionAttribute : Attribute
    {
        public string Name { get; }
        public uint Flags { get; }
        public string Signature { get; }
        public UFunctionAttribute(string name, uint flags, string signature) { Name = name; Flags = flags; Signature = signature; }
    }

    /// <summary>
    /// Binds a field or property to a UProperty of the given type descriptor. <paramref name="owner"/> is the struct that
    /// declares the property when it differs from the containing C# struct (fields inherited from a super struct are
    /// flattened into the derived struct, since C# structs can't inherit).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Event, Inherited = false)]
    public sealed class UPropertyAttribute : Attribute
    {
        public string Name { get; }
        public string Type { get; }
        public string? Owner { get; }
        public UPropertyAttribute(string name, string type, string? owner = null) { Name = name; Type = type; Owner = owner; }
    }

    /// <summary>Binds a delegate type to a UFunction delegate signature.</summary>
    [AttributeUsage(AttributeTargets.Delegate, Inherited = false)]
    public sealed class UDelegateAttribute : Attribute
    {
        public string Path { get; }
        public UDelegateAttribute(string path) => Path = path;
    }

    /// <summary>
    /// Marks a game function as unsafe to call from mods: AngelScript-implemented (non-native)
    /// functions crash the game when called from Blueprint bytecode.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class ScriptOnlyAttribute : Attribute { }

    /// <summary>
    /// SDK use: when the marked class is compiled into a mod, also compile the named class of the same namespace. For a
    /// class that's only loaded by path at run time (and so never referenced), e.g. code that depends on a game plugin.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class CompileWithAttribute : Attribute
    {
        public string ClassName { get; }
        public CompileWithAttribute(string className) => ClassName = className;
    }

    /// <summary>Where a <see cref="RpcAttribute"/> method runs.</summary>
    public enum RpcTarget
    {
        /// <summary>On the host (the session's server). Called on a client, it runs on the host; the object must belong to that client's player.</summary>
        Server,
        /// <summary>On the client that owns the object (its player). Called on the host.</summary>
        Owner,
        /// <summary>On the host and every client that has the object. Called on the host.</summary>
        All,
    }

    /// <summary>
    /// A remote procedure call: calling the method sends the call over the network, and it runs where <see cref="Target"/>
    /// says. The class must be replicated (an actor with SetReplicates(true), or a component with SetIsReplicated(true)).
    /// The method returns nothing; its parameters are sent by value. Most mods want <c>NeoRune.Net</c> instead.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class RpcAttribute : Attribute
    {
        public RpcTarget Target { get; }
        /// <summary>Reliable calls arrive, in order. Unreliable ones may be dropped (fine for frequent updates like positions).</summary>
        public bool Reliable { get; set; } = true;
        public RpcAttribute(RpcTarget target) => Target = target;
    }

    /// <summary>
    /// Puts a class, Blueprint interface, struct or enum of the mod at a path of your choosing (instead of
    /// /Game/Mods/&lt;Mod&gt;/&lt;Name&gt;), so other mods and Blueprints can load it by that path:
    /// <c>[Asset("/Game/Mods/Shared/BPI_Greeter")]</c>. The asset is named after the path's last part. A struct can keep
    /// another struct's identity with <see cref="Guid"/> and its fields' exact names with [UName].
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct | AttributeTargets.Enum, Inherited = false)]
    public sealed class AssetAttribute : Attribute
    {
        public string Path { get; }
        /// <summary>A struct's GUID ("8C0A1B2C-..."), as the struct it stands in for has it. Default: made from the path.</summary>
        public string? Guid { get; set; }
        public AssetAttribute(string path) => Path = path;
    }

    /// <summary>Overrides the mod-visible name of a variable or function in the generated Blueprint.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter)]
    public sealed class UNameAttribute : Attribute
    {
        public string Name { get; }
        public UNameAttribute(string name) => Name = name;
    }

    /// <summary>
    /// Methods marked with this are implemented by the NeoRune compiler directly (an instruction
    /// or a fixed call sequence) instead of being compiled from their C# body.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Constructor, Inherited = false)]
    public sealed class IntrinsicAttribute : Attribute
    {
        public string Id { get; }
        public IntrinsicAttribute(string id) => Id = id;
    }

    /// <summary>
    /// Marks an SDK API as experimental: it works in the cases its documentation names but hasn't passed in-game
    /// acceptance, and may change in a minor release. Using it from a mod gives warning NR0100, which a mod that accepts
    /// that silences with &lt;NoWarn&gt;$(NoWarn);NR0100&lt;/NoWarn&gt;.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface |
        AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Field, Inherited = false)]
    public sealed class NeoRuneExperimentalAttribute : Attribute
    {
        /// <summary>What is experimental and why, shown in the warning.</summary>
        public string Reason { get; }
        public NeoRuneExperimentalAttribute(string reason) => Reason = reason;
    }
}
