namespace NeoRune.Discovery;

/// <summary>
/// Walks every reflected class, struct and enum in the running game and produces an <see cref="ApiDump"/>.
/// </summary>
public sealed class ReflectionDumper
{
    // FProperty: fixed (verified against UE 5.6 shipping with the memory probes)
    const int PropOffset = 0x48, PropExtra = 0x78, PropExtra2 = 0x80;
    // UFunction
    const int FunctionFlagsOffset = 0xB0;

    readonly GameProcess p;
    readonly ObjectReader r;
    readonly Action<string> log;
    // Calibrated
    int propFlags = -1, propArrayDim = -1, enumNames = -1;

    static readonly HashSet<string> ClassKinds = new() { "Class", "ASClass", "BlueprintGeneratedClass", "WidgetBlueprintGeneratedClass", "AnimBlueprintGeneratedClass" };
    static readonly HashSet<string> StructKinds = new() { "ScriptStruct", "ASStruct", "UserDefinedStruct" };
    static readonly HashSet<string> EnumKinds = new() { "Enum", "UserDefinedEnum" };

    public ReflectionDumper(GameProcess process, Action<string>? log = null)
    {
        p = process; this.log = log ?? (_ => { });
        r = new ObjectReader(process);
        this.log($"{r.Objects.Count} objects");
        Calibrate();
    }

    IEnumerable<ulong> Props(ulong structObj)
    {
        for (var f = p.U64(structObj + ObjectReader.StructChildProperties); f != 0; f = p.U64(f + ObjectReader.FFieldNext))
            yield return f;
    }

    string FieldClass(ulong f) { var c = p.U64(f + ObjectReader.FFieldClass); return c == 0 ? "?" : r.FName(c); }
    string FieldName(ulong f) => r.FName(f + ObjectReader.FFieldName);

    ulong FindObject(string className, string path) =>
        r.Objects.FirstOrDefault(o => r.Name(o) == path.Split('.', ':')[^1] && r.ClassName(o) == className && r.PathName(o) == path);

    ulong FindFunction(string ownerPath, string name)
    {
        var owner = FindObject("Class", ownerPath);
        if (owner == 0) throw new InvalidOperationException($"calibration class {ownerPath} not found");
        for (var c = p.U64(owner + ObjectReader.StructChildren); c != 0; c = p.U64(c + ObjectReader.FieldNext))
            if (r.Name(c) == name) return c;
        throw new InvalidOperationException($"calibration function {ownerPath}:{name} not found");
    }

    /// <summary>Derives build-dependent offsets from functions whose signatures are known.</summary>
    void Calibrate()
    {
        // bool UGameplayStatics::SaveGameToSlot(USaveGame*, const FString& SlotName, const int32 UserIndex)
        var fn = FindFunction("/Script/Engine.GameplayStatics", "SaveGameToSlot");
        var ps = Props(fn).ToDictionary(FieldName);
        ulong ret = ps["ReturnValue"], slot = ps["SlotName"], user = ps["UserIndex"];
        for (int off = 0x30; off < PropOffset; off += 8)
        {
            ulong rf = p.U64(ret + (ulong)off), sf = p.U64(slot + (ulong)off), uf = p.U64(user + (ulong)off);
            bool ok = (rf & 0x580) == 0x580 && (sf & 0x80) != 0 && (sf & 0x400) == 0 && (uf & 0x80) != 0 && (uf & 0x500) == 0;
            if (ok) { propFlags = off; break; }
        }
        for (int off = 0x30; off < PropOffset; off += 4)
            if (p.U32(user + (ulong)off) == 1 && p.U32(user + (ulong)off + 4) == 4 && p.U32(slot + (ulong)off + 4) == 16) { propArrayDim = off; break; }
        if (propFlags < 0 || propArrayDim < 0)
        {
            var sb = new System.Text.StringBuilder("could not calibrate FProperty layout:\n");
            foreach (var (n, f) in new[] { ("ReturnValue", ret), ("SlotName", slot), ("UserIndex", user) })
            {
                var raw = p.Read(f, 0x80)!;
                sb.Append($"  {n} ({FieldClass(f)}):");
                for (int i = 0x28; i < 0x80; i += 8) sb.Append($" {i:x2}:{BitConverter.ToUInt64(raw, i):x}");
                sb.AppendLine();
            }
            throw new InvalidOperationException(sb.ToString());
        }
        var ff = p.U32(fn + FunctionFlagsOffset);
        if ((ff & (Flags.FUNC_Native | Flags.FUNC_Static)) != (Flags.FUNC_Native | Flags.FUNC_Static))
            throw new InvalidOperationException($"UFunction flags offset check failed (0x{ff:x})");

        // UEnum::Names is a TArray<TPair<FName,int64>>; ESpawnActorCollisionHandlingMethod::Undefined is entry 0.
        var en = FindObject("Enum", "/Script/Engine.ESpawnActorCollisionHandlingMethod");
        for (int off = 0x30; off < 0x80; off += 8)
        {
            var data = p.U64(en + (ulong)off); var num = p.I32(en + (ulong)off + 8);
            if (data != 0 && num is > 1 and < 16 && r.FName(data).StartsWith("ESpawnActorCollisionHandlingMethod::")) { enumNames = off; break; }
        }
        if (enumNames < 0) throw new InvalidOperationException("could not calibrate UEnum layout");
        log($"calibrated: PropertyFlags=+0x{propFlags:x} ArrayDim=+0x{propArrayDim:x} EnumNames=+0x{enumNames:x}");
    }

    string Path(ulong o) => o != 0 && r.ObjectSet.Contains(o) ? r.PathName(o) : "?";

    TypeRef Type(ulong f)
    {
        var cls = FieldClass(f);
        ulong x1 = p.U64(f + PropExtra), x2 = p.U64(f + PropExtra2);
        switch (cls)
        {
            case "BoolProperty": return new() { Kind = "bool" };
            case "Int8Property": return new() { Kind = "int8" };
            case "Int16Property": return new() { Kind = "int16" };
            case "IntProperty": return new() { Kind = "int" };
            case "Int64Property": return new() { Kind = "int64" };
            case "UInt16Property": return new() { Kind = "uint16" };
            case "UInt32Property": return new() { Kind = "uint32" };
            case "UInt64Property": return new() { Kind = "uint64" };
            case "FloatProperty": return new() { Kind = "float" };
            case "DoubleProperty": return new() { Kind = "double" };
            case "StrProperty": return new() { Kind = "string" };
            case "NameProperty": return new() { Kind = "name" };
            case "TextProperty": return new() { Kind = "text" };
            case "ByteProperty": return x1 != 0 ? new() { Kind = "enum", Path = Path(x1), Inner = new() { Kind = "byte" } } : new() { Kind = "byte" };
            case "EnumProperty": return new() { Kind = "enum", Path = Path(x2), Inner = Type(x1) };
            case "StructProperty": return new() { Kind = "struct", Path = Path(x1) };
            case "ObjectProperty": case "ObjectPtrProperty": return new() { Kind = "object", Path = Path(x1) };
            case "WeakObjectProperty": return new() { Kind = "weakobject", Path = Path(x1) };
            case "LazyObjectProperty": return new() { Kind = "lazyobject", Path = Path(x1) };
            case "SoftObjectProperty": return new() { Kind = "softobject", Path = Path(x1) };
            case "ClassProperty": case "ClassPtrProperty": return new() { Kind = "class", Path = Path(x1), Meta = Path(x2) };
            case "SoftClassProperty": return new() { Kind = "softclass", Path = Path(x1), Meta = Path(x2) };
            case "InterfaceProperty": return new() { Kind = "interface", Path = Path(x1) };
            case "ArrayProperty": return new() { Kind = "array", Inner = x2 != 0 ? Type(x2) : new() };
            case "SetProperty": return new() { Kind = "set", Inner = Type(x1) };
            case "MapProperty": return new() { Kind = "map", Inner = Type(x1), Value = Type(x2) };
            case "DelegateProperty": return new() { Kind = "delegate", Path = Path(x1) };
            case "MulticastInlineDelegateProperty": case "MulticastSparseDelegateProperty": case "MulticastDelegateProperty":
                return new() { Kind = "multicastdelegate", Path = Path(x1), Raw = cls };
            case "FieldPathProperty": return new() { Kind = "fieldpath" };
            case "OptionalProperty": return new() { Kind = "optional", Inner = Type(x1) };
            default: return new() { Kind = "unknown", Raw = cls };
        }
    }

    ApiProperty Property(ulong f) => new()
    {
        Name = FieldName(f),
        Type = Type(f),
        Offset = p.I32(f + PropOffset),
        Flags = p.U64(f + (ulong)propFlags),
    };

    public ApiDump Dump(Func<string, bool>? packageFilter = null)
    {
        var dump = new ApiDump();
        dump.Game.ExeStamp = GameInstall.ExeStamp(p.ExePath);
        dump.Game.BuildId = GameInstall.SteamBuildId(p.ExePath);
        // <game>\Dungeons\Binaries\<Win64 or WinGDK>\<exe>
        var gameRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p.ExePath)!, "..", "..", ".."));
        dump.Game.GameVersion = GameInstall.PackageVersion(gameRoot);
        dump.Game.DumpedAt = DateTime.UtcNow.ToString("O");

        foreach (var o in r.Objects)
        {
            var kind = r.ClassName(o);
            if (kind.EndsWith("DelegateFunction") && r.Outer(o) != 0 && r.Outer(r.Outer(o)) == 0)
            {
                // Delegate signature declared at package scope ("/Script/Engine.OnFoo__DelegateSignature").
                if (packageFilter != null && !packageFilter(r.PackageName(o))) continue;
                dump.Types.Add(new ApiType
                {
                    Path = r.PathName(o), MetaClass = kind, Kind = "delegate",
                    Functions = new() { new ApiFunction { Name = r.Name(o), Flags = p.U32(o + FunctionFlagsOffset), Params = Props(o).Select(Property).ToList() } },
                });
                continue;
            }
            bool isClass = ClassKinds.Contains(kind), isStruct = StructKinds.Contains(kind), isEnum = EnumKinds.Contains(kind);
            if (!isClass && !isStruct && !isEnum) continue;
            if (r.Name(o).StartsWith("Default__") || r.Name(o).StartsWith("REINST_") || r.Name(o).StartsWith("SKEL_")) continue;
            var pkg = r.PackageName(o);
            if (packageFilter != null && !packageFilter(pkg)) continue;
            var t = new ApiType { Path = r.PathName(o), MetaClass = kind, Kind = isClass ? "class" : isStruct ? "struct" : "enum" };
            if (isEnum)
            {
                t.Values = new();
                var data = p.U64(o + (ulong)enumNames); var num = p.I32(o + (ulong)enumNames + 8);
                if (num is > 0 and < 100000 && data != 0)
                {
                    var raw = p.Read(data, 16 * num);
                    for (int i = 0; raw != null && i < num; i++)
                        t.Values.Add(new ApiEnumValue { Name = r.FName(data + 16 * (ulong)i), Value = BitConverter.ToInt64(raw, 16 * i + 8) });
                }
            }
            else
            {
                var sup = p.U64(o + ObjectReader.StructSuper);
                t.Super = sup != 0 && r.ObjectSet.Contains(sup) ? r.PathName(sup) : null;
                t.Size = p.I32(o + ObjectReader.StructSize);
                t.Properties = Props(o).Select(Property).ToList();
                if (isClass)
                {
                    t.Functions = new();
                    for (var c = p.U64(o + ObjectReader.StructChildren); c != 0 && r.ObjectSet.Contains(c); c = p.U64(c + ObjectReader.FieldNext))
                    {
                        if (!r.ClassName(c).Contains("Function")) continue;
                        t.Functions.Add(new ApiFunction { Name = r.Name(c), Flags = p.U32(c + FunctionFlagsOffset), Params = Props(c).Select(Property).ToList() });
                    }
                }
            }
            dump.Types.Add(t);
        }
        // Delegate signatures that live directly in packages ("/Script/Engine.OnX__DelegateSignature").
        dump.Types.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        log($"{dump.Types.Count} types");
        return dump;
    }
}
