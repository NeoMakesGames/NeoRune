using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>
/// Generates a cooked Blueprint class package: one BlueprintGeneratedClass, its class default
/// object, member variables and script functions. Mirrors what the UE 5.6 cooker emits for a
/// Blueprint without components or an event graph.
/// </summary>
public sealed class BlueprintBuilder
{
    public PackageBuilder Package { get; }
    public string ClassName { get; }
    public string ParentClassPath { get; }
    /// <summary>Full path of the generated class, e.g. "/Game/Mods/Hello/ModActor.ModActor_C".</summary>
    public string ClassPath => $"{Package.PackageName}.{ClassName}";

    public FPackageIndex ClassIndex { get; }
    public FPackageIndex CdoIndex { get; }
    readonly ClassExport cls;
    readonly NormalExport cdo;
    readonly List<FunctionBuilder> functions = new();
    readonly List<FProperty> members = new();
    readonly Dictionary<string, UType> memberTypes = new(StringComparer.OrdinalIgnoreCase);

    public BlueprintBuilder(string packageName, string assetName, string parentClassPath)
    {
        Package = new PackageBuilder(packageName);
        ClassName = assetName + "_C";
        ParentClassPath = parentClassPath;
        var p = Package;

        cls = new ClassExport
        {
            ObjectName = p.Name(ClassName),
            ClassIndex = p.ImportClass("/Script/Engine.BlueprintGeneratedClass"),
            SuperIndex = p.ImportClass(parentClassPath),
            TemplateIndex = p.ImportDefaultObject("/Script/Engine.BlueprintGeneratedClass"),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            Data = new(),
            FuncMap = new TMap<FName, FPackageIndex>(),
            ClassFlags = EClassFlags.CLASS_CompiledFromBlueprint,
            ClassWithin = p.ImportClass(PackageBuilder.CoreUObject + ".Object"),
            ClassConfigName = p.Name("Engine"),
            Interfaces = System.Array.Empty<SerializedInterfaceReference>(),
            ClassGeneratedBy = FPackageIndex.FromRawIndex(0),
            bCooked = true,
            SuperStruct = p.ImportClass(parentClassPath),
            Field = new UField(),
            ScriptBytecode = System.Array.Empty<UAssetAPI.Kismet.Bytecode.KismetExpression>(),
            // UBlueprintGeneratedClass::Serialize trailer: CookedEditorTags (empty TMap<FName,FString>).
            Extras = new byte[4],
        };
        ClassIndex = p.AddExport(cls);

        cdo = new NormalExport
        {
            ObjectName = p.Name("Default__" + ClassName),
            ClassIndex = ClassIndex,
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(parentClassPath),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_ClassDefaultObject | EObjectFlags.RF_ArchetypeObject,
            Data = new(),
            // UObject::Serialize trailer after tagged properties: no object GUID.
            Extras = new byte[4],
        };
        CdoIndex = p.AddExport(cdo);
        cls.ClassDefaultObject = CdoIndex;
        p.Name("Default__" + ClassName);
    }

    /// <summary>
    /// Sets a bool inside a struct property of the class default object, e.g.
    /// PrimaryActorTick.bCanEverTick (what the Blueprint compiler does when ReceiveTick is overridden).
    /// </summary>
    public void SetDefaultStructBool(string structProperty, string structPath, string field, bool value)
    {
        var p = Package;
        var (structPackage, structName) = PackageBuilder.Split(structPath);
        var existing = cdo.Data.OfType<UAssetAPI.PropertyTypes.Structs.StructPropertyData>().FirstOrDefault(d => d.Name.ToString() == structProperty);
        if (existing == null)
        {
            existing = new UAssetAPI.PropertyTypes.Structs.StructPropertyData(p.Name(structProperty))
            {
                StructType = p.Name(structName),
                SerializeNone = true,
                Value = new(),
                PropertyTypeName = p.TypeName(("StructProperty", 1), (structName, 1), (structPackage, 0)),
            };
            cdo.Data.Add(existing);
        }
        existing.Value.RemoveAll(d => d.Name.ToString() == field);
        existing.Value.Add(new UAssetAPI.PropertyTypes.Objects.BoolPropertyData(p.Name(field)) { Value = value, PropertyTypeName = p.TypeName(("BoolProperty", 0)) });
    }

    /// <summary>Adds a member variable to the class.</summary>
    public void AddVariable(string name, UType type)
    {
        if (!memberTypes.TryAdd(name, type)) throw new ArgumentException($"Duplicate Blueprint variable '{name}': Unreal names ignore case", nameof(name));
        members.Add(Package.Property(name, type, EPropertyFlags.CPF_Edit | EPropertyFlags.CPF_BlueprintVisible | EPropertyFlags.CPF_DisableEditOnInstance));
    }

    public bool TryGetVariable(string name, out UType type) => memberTypes.TryGetValue(name, out type!);

    /// <summary>Makes the class a Blueprint interface (parent /Script/CoreUObject.Interface; functions without code).</summary>
    public void MakeInterface() => cls.ClassFlags |= EClassFlags.CLASS_Interface | EClassFlags.CLASS_Abstract;

    readonly List<FPackageIndex> interfaces = new();

    /// <summary>Declares that the class implements a Blueprint interface, e.g. "/Game/X/BPI_Foo.BPI_Foo_C".</summary>
    public void AddInterface(string interfaceClassPath)
    {
        var index = Package.ImportClass(interfaceClassPath);
        if (interfaces.Any(i => i.Index == index.Index)) return;
        interfaces.Add(index);
        cls.Interfaces = interfaces.Select(i => new SerializedInterfaceReference(i.Index, 0, true)).ToArray();
    }

    /// <summary>
    /// Adds a script function. Pass overridesPath (e.g. "/Script/Engine.Actor:ReceiveBeginPlay")
    /// when the function implements an event declared by a parent class.
    /// </summary>
    public FunctionBuilder AddFunction(string name, EFunctionFlags flags, string? overridesPath = null)
    {
        var fb = new FunctionBuilder(this, name, flags, overridesPath);
        functions.Add(fb);
        cls.FuncMap.Add(Package.Name(name), fb.Index);
        return fb;
    }

    /// <summary>Finalizes the class layout and dependency tables and writes the package.</summary>
    public string Write(string directory)
    {
        var p = Package;
        foreach (var f in functions) f.Finish();

        cls.Children = functions.Select(f => f.Index).ToArray();
        cls.LoadedProperties = members.ToArray();

        // Preload dependencies, in the same shape the UE cooker produces.
        cls.SerializationBeforeSerializationDependencies = new() { cls.SuperIndex, cdo.TemplateIndex };
        cls.SerializationBeforeSerializationDependencies.AddRange(interfaces);
        cls.CreateBeforeSerializationDependencies = functions.Select(f => f.Index).ToList();
        cls.SerializationBeforeCreateDependencies = new() { cls.ClassIndex, cls.TemplateIndex };
        cls.CreateBeforeCreateDependencies = new() { cls.SuperIndex };
        foreach (var member in members) AddTypeDeps(member, cls.CreateBeforeSerializationDependencies);

        cdo.SerializationBeforeSerializationDependencies = new();
        cdo.CreateBeforeSerializationDependencies = new();
        cdo.SerializationBeforeCreateDependencies = new() { ClassIndex, cdo.TemplateIndex };
        cdo.CreateBeforeCreateDependencies = new();

        var assetName = ClassName[..^2];
        return p.Write(directory, assetName);
    }

    internal static void AddTypeDeps(FProperty prop, List<FPackageIndex> deps)
    {
        void add(FPackageIndex? i) { if (i != null && i.Index != 0 && !deps.Any(d => d.Index == i.Index)) deps.Add(i); }
        switch (prop)
        {
            case FClassProperty c: add(c.MetaClass); break;
            case FObjectProperty o: add(o.PropertyClass); break;
            case FStructProperty s: add(s.Struct); break;
            case FEnumProperty e: add(e.Enum); break;
            case FByteProperty b: add(b.Enum); break;
            case FArrayProperty a: AddTypeDeps(a.Inner, deps); break;
            case FSetProperty s: AddTypeDeps(s.ElementProp, deps); break;
            case FMapProperty m: AddTypeDeps(m.KeyProp, deps); AddTypeDeps(m.ValueProp, deps); break;
            case FDelegateProperty d: add(d.SignatureFunction); break;
            case FInterfaceProperty i: add(i.InterfaceClass); break;
        }
    }
}

/// <summary>A script function of a generated Blueprint class: parameters, locals and bytecode.</summary>
public sealed class FunctionBuilder
{
    public BlueprintBuilder Owner { get; }
    public string Name { get; }
    public FPackageIndex Index { get; }
    public ScriptBuilder Script { get; }
    readonly FunctionExport export;
    readonly List<FProperty> parameters = new();
    readonly List<FProperty> locals = new();
    readonly Dictionary<string, UType> types = new();

    internal FunctionBuilder(BlueprintBuilder owner, string name, EFunctionFlags flags, string? overridesPath)
    {
        Owner = owner; Name = name;
        var p = owner.Package;
        var super = overridesPath != null ? p.ImportFunction(overridesPath) : FPackageIndex.FromRawIndex(0);
        export = new FunctionExport
        {
            ObjectName = p.Name(name),
            ClassIndex = p.ImportClass(PackageBuilder.CoreUObject + ".Function"),
            SuperIndex = super,
            TemplateIndex = p.ImportDefaultObject(PackageBuilder.CoreUObject + ".Function"),
            OuterIndex = owner.ClassIndex,
            ObjectFlags = EObjectFlags.RF_Public,
            Data = new(),
            FunctionFlags = flags,
            SuperStruct = super,
            Children = System.Array.Empty<FPackageIndex>(),
            Field = new UField(),
            // UFunction::Serialize trailer: RepOffset (int16, net functions only; UAssetAPI doesn't write it), then
            // EventGraphFunction (FPackageIndex) + EventGraphCallOffset (int32).
            Extras = new byte[(flags & EFunctionFlags.FUNC_Net) != 0 ? 10 : 8],
        };
        Index = p.AddExport(export);
        Script = new ScriptBuilder(this);
    }

    /// <summary>Name of the return-value parameter, if the function returns something.</summary>
    public string? ReturnValueName { get; private set; }

    public bool HasLocal(string name) => types.ContainsKey(name);
    public UType TypeOf(string name) => types[name];

    /// <summary>Adds a parameter. Parameters must be added in signature order, return value last.</summary>
    public void AddParameter(string name, UType type, bool isOut = false, bool isReturn = false, bool isConstRef = false)
    {
        var flags = EPropertyFlags.CPF_Parm | EPropertyFlags.CPF_BlueprintVisible;
        if (isOut || isReturn) flags |= EPropertyFlags.CPF_OutParm;
        if (isReturn) flags |= EPropertyFlags.CPF_ReturnParm;
        if (isConstRef) flags |= EPropertyFlags.CPF_ConstParm | EPropertyFlags.CPF_ReferenceParm | EPropertyFlags.CPF_OutParm;
        parameters.Add(Owner.Package.Property(name, type, flags));
        types[name] = type;
        if (isReturn) ReturnValueName = name;
        if (isOut || isReturn) export.FunctionFlags |= EFunctionFlags.FUNC_HasOutParms;
    }

    /// <summary>Adds a local variable (stored in the function's frame).</summary>
    public void AddLocal(string name, UType type)
    {
        if (types.ContainsKey(name)) throw new InvalidOperationException($"Duplicate local {name} in {Name}");
        locals.Add(Owner.Package.Property(name, type, EPropertyFlags.CPF_None));
        types[name] = type;
    }

    internal void Finish()
    {
        var all = parameters.Concat(locals).ToArray();
        export.LoadedProperties = all;
        export.ScriptBytecode = Script.Build();

        export.SerializationBeforeSerializationDependencies = new();
        if (export.SuperIndex.Index != 0) export.SerializationBeforeSerializationDependencies.Add(export.SuperIndex);
        var cbs = new List<FPackageIndex> { Index };
        foreach (var prop in all) BlueprintBuilder.AddTypeDeps(prop, cbs);
        foreach (var r in Script.References) if (!cbs.Any(d => d.Index == r.Index)) cbs.Add(r);
        export.CreateBeforeSerializationDependencies = cbs;
        export.SerializationBeforeCreateDependencies = new();
        export.CreateBeforeCreateDependencies = new() { Owner.ClassIndex };
        if (export.SuperIndex.Index != 0) export.CreateBeforeCreateDependencies.Add(export.SuperIndex);
    }
}
