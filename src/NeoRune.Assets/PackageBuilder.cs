using System.Reflection;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>
/// Builds one cooked, versioned UE 5.6 package (.uasset/.uexp) from scratch.
/// The package summary (versions, custom versions, flags) comes from an embedded seed cooked by UE 5.6;
/// names, imports and exports are all generated.
/// </summary>
public sealed class PackageBuilder
{
    public const string CoreUObject = "/Script/CoreUObject";
    public UAsset Asset { get; }
    /// <summary>Long package name, e.g. "/Game/Mods/Hello/ModActor".</summary>
    public string PackageName { get; }

    readonly Dictionary<string, FPackageIndex> importsByPath = new();

    public PackageBuilder(string packageName)
    {
        PackageName = packageName;
        Asset = LoadSeed();
        Asset.ClearNameIndexList();
        Asset.Imports.Clear();
        Asset.Exports.Clear();
        Asset.DependsMap = new List<int[]>();
        Asset.SoftObjectPathList?.Clear();
        Asset.FolderName = new FString(packageName);
        // The game reads versioned packages with the versions they declare, so declare the full set
        // the UE 5.6.1 cooker records for a Blueprint with script code.
        Asset.CustomVersionContainer = CustomVersions.Select(v => new CustomVersion(v.Name, v.Version) { IsSerialized = true }).ToList();
        Name("None");
    }

    static readonly (string Name, int Version)[] CustomVersions =
    {
        ("FCoreObjectVersion", 4),
        ("FUE5SpecialProjectStreamObjectVersion", 9),
        ("FFortniteMainBranchObjectVersion", 207),
        ("FUE5MainStreamObjectVersion", 121),
        ("FReleaseObjectVersion", 44),
        ("FBlueprintsObjectVersion", 10),
        ("FFrameworkObjectVersion", 37),
        ("FUE5ReleaseStreamObjectVersion", 56),
        ("FFortniteReleaseBranchCustomObjectVersion", 17),
    };

    static UAsset LoadSeed()
    {
        var asm = typeof(PackageBuilder).Assembly;
        var ms = new MemoryStream();
        foreach (var res in new[] { "seed.uasset", "seed.uexp" })
            using (var s = asm.GetManifestResourceStream(res)!) s.CopyTo(ms);
        ms.Position = 0;
        var asset = new UAsset(EngineVersion.VER_UE5_6) { UseSeparateBulkDataFiles = true };
        asset.Read(new AssetBinaryReader(ms, true, asset));
        return asset;
    }

    /// <summary>
    /// Gets an FName bound to this package, registering the string in the name map. An empty string is Unreal's empty
    /// name, None (the name map can't hold an empty string).
    /// </summary>
    public FName Name(string value, int number = 0)
    {
        if (value.Length == 0) value = "None";
        Asset.AddNameReference(new FString(value));
        return new FName(Asset, value, number);
    }

    // ---------------------------------------------------------------- imports

    /// <summary>Import of a package object, e.g. "/Script/Engine".</summary>
    public FPackageIndex ImportPackage(string package) =>
        Import(package, CoreUObject, "Package", FPackageIndex.FromRawIndex(0), package);

    /// <summary>
    /// Import of a class by path. Native classes ("/Script/Engine.Actor") are UClass objects;
    /// Blueprint classes ("/Game/X/BP_Foo.BP_Foo_C") are BlueprintGeneratedClass objects.
    /// </summary>
    public FPackageIndex ImportClass(string classPath)
    {
        var (pkg, obj) = Split(classPath);
        bool native = pkg.StartsWith("/Script/");
        return Import(classPath, native ? CoreUObject : "/Script/Engine", native ? "Class" : "BlueprintGeneratedClass", ImportPackage(pkg), obj);
    }

    public FPackageIndex ImportStruct(string structPath)
    {
        var (pkg, obj) = Split(structPath);
        bool native = pkg.StartsWith("/Script/");
        // UserDefinedStruct lives in CoreUObject in UE 5.6 (it used to be in Engine).
        return Import(structPath, CoreUObject, native ? "ScriptStruct" : "UserDefinedStruct", ImportPackage(pkg), obj);
    }

    public FPackageIndex ImportEnum(string enumPath)
    {
        var (pkg, obj) = Split(enumPath);
        bool native = pkg.StartsWith("/Script/");
        return Import(enumPath, CoreUObject, native ? "Enum" : "UserDefinedEnum", ImportPackage(pkg), obj);
    }

    /// <summary>Import of a function: "/Script/Engine.GameplayStatics:SaveGameToSlot".</summary>
    public FPackageIndex ImportFunction(string functionPath, bool delegateSignature = false)
    {
        int colon = functionPath.LastIndexOf(':');
        // Package-level delegate signatures have no class: split the object name from the package at the dot.
        if (colon < 0) colon = functionPath.LastIndexOf('.');
        var owner = functionPath[..colon];
        var fn = functionPath[(colon + 1)..];
        // Delegate signatures can live directly in a package ("/Script/Engine.Foo__DelegateSignature").
        var outer = owner.Contains('.') ? ImportClass(owner) : ImportPackage(owner);
        return Import(functionPath, CoreUObject, delegateSignature ? "DelegateFunction" : "Function", outer, fn);
    }

    /// <summary>Import of a class default object ("Default__Actor") for a class path.</summary>
    public FPackageIndex ImportDefaultObject(string classPath)
    {
        var (pkg, obj) = Split(classPath);
        bool native = pkg.StartsWith("/Script/");
        var className = native ? obj : obj; // CDO class is the class itself
        var (clsPkg, clsName) = Split(classPath);
        return Import(pkg + ".Default__" + obj, clsPkg, clsName, ImportPackage(pkg), "Default__" + obj);
    }

    /// <summary>Import of an arbitrary object (asset) with explicit class, e.g. a DataTable.</summary>
    public FPackageIndex ImportObject(string objectPath, string classPath)
    {
        var (pkg, obj) = Split(objectPath);
        var (clsPkg, clsName) = Split(classPath);
        return Import(objectPath, clsPkg, clsName, ImportPackage(pkg), obj);
    }

    FPackageIndex Import(string key, string classPackage, string className, FPackageIndex outer, string objectName)
    {
        if (importsByPath.TryGetValue(key, out var idx)) return idx;
        var imp = new Import(Name(classPackage), Name(className), outer, Name(objectName), false);
        idx = Asset.AddImport(imp);
        importsByPath[key] = idx;
        return idx;
    }

    public static (string Package, string Object) Split(string path)
    {
        int dot = path.LastIndexOf('.');
        if (dot < 0) throw new ArgumentException($"'{path}' is not an object path (expected Package.Object)");
        return (path[..dot], path[(dot + 1)..]);
    }

    // ---------------------------------------------------------------- exports

    public FPackageIndex AddExport(Export export)
    {
        export.Asset = Asset;
        export.PackageGuid = Guid.Empty;
        Asset.Exports.Add(export);
        Asset.DependsMap.Add(System.Array.Empty<int>());
        return FPackageIndex.FromExport(Asset.Exports.Count - 1);
    }

    /// <summary>A UE 5.4+ complete property type name, as (name, inner count) nodes in prefix order.</summary>
    public FPropertyTypeName TypeName(params (string Name, int InnerCount)[] nodes) =>
        new(nodes.Select(n => { var node = default(FPropertyTypeNameNode); node.Name = Name(n.Name); node.InnerCount = n.InnerCount; return node; }).ToList(), true);

    // ---------------------------------------------------------------- properties

    /// <summary>Creates the FProperty describing a variable or parameter of the given type.</summary>
    public FProperty Property(string name, UType type, EPropertyFlags flags)
    {
        FProperty p = type switch
        {
            UType.Prim { Kind: "BoolProperty" } => new FBoolProperty { FieldSize = 1, ByteOffset = 0, ByteMask = 1, FieldMask = 0xFF, NativeBool = true, Value = true },
            UType.Prim { Kind: "ByteProperty" } => new FByteProperty { Enum = FPackageIndex.FromRawIndex(0) },
            UType.Prim prim when prim.Kind is not ("StrProperty" or "NameProperty" or "TextProperty") => new FNumericProperty(),
            UType.Prim => new FGenericProperty(),
            UType.Object o => new FObjectProperty { PropertyClass = ImportClass(o.ClassPath) },
            UType.Class c => new FClassProperty { PropertyClass = ImportClass(CoreUObject + ".Class"), MetaClass = ImportClass(c.MetaClassPath) },
            UType.SoftObject s => new FSoftObjectProperty { PropertyClass = ImportClass(s.ClassPath) },
            UType.SoftClass c => new FSoftClassProperty { PropertyClass = ImportClass(CoreUObject + ".Class"), MetaClass = ImportClass(c.MetaClassPath) },
            UType.WeakObject w => new FWeakObjectProperty { PropertyClass = ImportClass(w.ClassPath) },
            UType.Interface i => new FInterfaceProperty { InterfaceClass = ImportClass(i.InterfaceClassPath) },
            UType.Struct s => new FStructProperty { Struct = ImportStruct(s.StructPath) },
            UType.Enum { Underlying: null } e => new FByteProperty { Enum = ImportEnum(e.EnumPath) },
            UType.Enum e => new FEnumProperty { Enum = ImportEnum(e.EnumPath), UnderlyingProp = Property("UnderlyingType", e.Underlying, EPropertyFlags.CPF_None) },
            UType.Array a => new FArrayProperty { Inner = Property(name, a.Inner, InnerFlags(flags)) },
            UType.Set s => new FSetProperty { ElementProp = Property(name + "_Element", s.Element, InnerFlags(flags)) },
            UType.Map m => new FMapProperty { KeyProp = Property(name + "_Key", m.Key, InnerFlags(flags)), ValueProp = Property(name, m.Value, InnerFlags(flags)) },
            UType.MulticastDelegate d => new FMulticastInlineDelegateProperty { SignatureFunction = ImportFunction(d.SignaturePath, true) },
            UType.Delegate d => new FDelegateProperty { SignatureFunction = ImportFunction(d.SignaturePath, true) },
            _ => throw new NotSupportedException(type.ToString()),
        };
        p.SerializedType = Name(type.PropertyType);
        p.Name = Name(name);
        p.Flags = EObjectFlags.RF_Public | (flags.HasFlag(EPropertyFlags.CPF_Parm) ? 0 : EObjectFlags.RF_LoadCompleted);
        p.ArrayDim = EArrayDim.TArray; // = 1 (single element)
        p.ElementSize = type.Size;
        p.PropertyFlags = flags;
        p.RepNotifyFunc = Name("None");
        p.BlueprintReplicationCondition = ELifetimeCondition.COND_None;
        return p;
    }

    static EPropertyFlags InnerFlags(EPropertyFlags outer) => EPropertyFlags.CPF_None;

    // ---------------------------------------------------------------- output

    /// <summary>Writes Name.uasset + Name.uexp into the folder.</summary>
    public string Write(string directory, string assetName)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, assetName + ".uasset");
        // The tagged-property block of each export starts at 0 and ends before the export's trailing
        // data (Extras). That needs the serialized sizes, so write once, then fix up and write again.
        foreach (var e in Asset.Exports) { e.ScriptSerializationStartOffset = 0; e.ScriptSerializationEndOffset = e is RawExport ? 0 : 9; }
        Asset.Generations = new List<FGenerationInfo> { new(Asset.Exports.Count, Asset.GetNameMapIndexList().Count) };
        Asset.Write(path);
        foreach (var e in Asset.Exports)
            if (e is NormalExport { Data.Count: > 0 } && e is not StructExport)
                e.ScriptSerializationEndOffset = e.SerialSize - (e.Extras?.Length ?? 0);
        Asset.Generations = new List<FGenerationInfo> { new(Asset.Exports.Count, Asset.GetNameMapIndexList().Count) };
        Asset.Write(path);
        return path;
    }
}
