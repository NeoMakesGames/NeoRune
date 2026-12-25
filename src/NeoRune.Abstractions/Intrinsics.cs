using System;

namespace NeoRune
{
    // These types only exist so mods type-check in C#. Their bodies never run: the NeoRune
    // compiler replaces every use with Kismet bytecode.

    /// <summary>An Unreal FName. Converts implicitly from string literals.</summary>
    public readonly struct FName : IEquatable<FName>
    {
        [Intrinsic("name.from-string")] public static implicit operator FName(string value) => throw Stub();
        [Intrinsic("name.to-string")] public override string ToString() => throw Stub();
        [Intrinsic("name.equals")] public static bool operator ==(FName a, FName b) => throw Stub();
        [Intrinsic("name.not-equals")] public static bool operator !=(FName a, FName b) => throw Stub();
        [Intrinsic("name.none")] public static FName None => throw Stub();
        public bool Equals(FName other) => throw Stub();
        public override bool Equals(object? obj) => throw Stub();
        public override int GetHashCode() => throw Stub();
        internal static Exception Stub() => new InvalidOperationException("NeoRune mods only run inside the game.");
    }

    /// <summary>An Unreal FText (localized display text). Converts implicitly from string.</summary>
    public readonly struct FText
    {
        [Intrinsic("text.from-string")] public static implicit operator FText(string value) => throw FName.Stub();
        [Intrinsic("text.to-string")] public override string ToString() => throw FName.Stub();
    }

    /// <summary>
    /// A class reference restricted to T or its subclasses (TSubclassOf&lt;T&gt;). Covariant like in
    /// Unreal: a TSubclassOf&lt;ADerived&gt; can be passed where TSubclassOf&lt;ABase&gt; is expected. Use null for "no class".
    /// </summary>
    public interface TSubclassOf<out T> where T : class { }

    /// <summary>A soft (path) reference to an asset of type T; load it with UKismetSystemLibrary.LoadAsset_Blocking.</summary>
    public interface TSoftObjectPtr<out T> where T : class { }

    /// <summary>A soft (path) reference to a class deriving from T.</summary>
    public interface TSoftClassPtr<out T> where T : class { }

    /// <summary>A weak object reference (does not keep the object alive).</summary>
    public readonly struct TWeakObjectPtr<T> where T : class
    {
        [Intrinsic("weak.get")] public T? Get() => throw FName.Stub();
        [Intrinsic("weak.from")] public static implicit operator TWeakObjectPtr<T>(T? value) => throw FName.Stub();
    }

    /// <summary>Compiler built-ins.</summary>
    public static class Unreal
    {
        /// <summary>The name of the mod being compiled (its folder under Content/Mods).</summary>
        [Intrinsic("mod-name")] public static string ModName => throw FName.Stub();

        /// <summary>
        /// Reads a data table row into a struct of the table's row type (UE's "Get Data Table Row").
        /// Returns false when the row does not exist or T does not match the table.
        /// </summary>
        [Intrinsic("datatable-row")] public static bool DataTableRow<T>(object? table, FName rowName, out T row) where T : struct => throw FName.Stub();

        /// <summary>The Unreal class object of T.</summary>
        [Intrinsic("class-of")] public static TSubclassOf<T> ClassOf<T>() where T : class => throw FName.Stub();

        /// <summary>
        /// The class at a constant asset path, e.g. "/Game/Foo/BP_Bar.BP_Bar_C". It's a hard dependency of the mod's package:
        /// if the class doesn't exist, the mod fails to load. Use <see cref="LoadClass{T}"/> for classes that may be missing.
        /// </summary>
        [Intrinsic("class-at")] public static TSubclassOf<T> ClassAt<T>(string path) where T : class => throw FName.Stub();

        /// <summary>
        /// Loads the class at an asset path when this runs, e.g. another mod's "/Game/Mods/Other/ModActor.ModActor_C".
        /// Returns null when the class doesn't exist or isn't a T, so optional dependencies can't break the mod.
        /// </summary>
        [Intrinsic("load-class")] public static TSubclassOf<T>? LoadClass<T>(string path) where T : class => throw FName.Stub();

        /// <summary>A reference to an existing game object (asset) by path, resolved at load time.</summary>
        [Intrinsic("object-at")] public static T ObjectAt<T>(string path) where T : class => throw FName.Stub();    }
}
