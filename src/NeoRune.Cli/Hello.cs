using NeoRune.Assets;
using NeoRune.Packaging;
using UAssetAPI.UnrealTypes;
using S = NeoRune.Assets.ScriptBuilder;

/// <summary>
/// Phase 0 gate: a mod generated entirely in code (no Unreal Editor). On BeginPlay it writes
/// SaveGames/NeoRuneHello.sav containing a greeting and the current level name.
/// </summary>
static class Hello
{
    public const string Mod = "NeoRuneHello";

    public static void Build(string assetsDir)
    {
        var pkgRoot = $"/Game/Mods/{Mod}";

        var log = new BlueprintBuilder($"{pkgRoot}/NeoRuneLog", "NeoRuneLog", "/Script/Engine.SaveGame");
        log.AddVariable("Text", UType.String);
        log.Write(assetsDir);

        var mod = new BlueprintBuilder($"{pkgRoot}/ModActor", "ModActor", "/Script/Engine.Actor");
        var p = mod.Package;
        var fn = mod.AddFunction("ReceiveBeginPlay", EFunctionFlags.FUNC_Event | EFunctionFlags.FUNC_Protected | EFunctionFlags.FUNC_BlueprintEvent, "/Script/Engine.Actor:ReceiveBeginPlay");
        fn.AddLocal("Save", new UType.Object("/Script/Engine.SaveGame"));
        var s = fn.Script;
        var logClass = p.ImportClass($"{pkgRoot}/NeoRuneLog.NeoRuneLog_C");

        // Save = CreateSaveGameObject(NeoRuneLog_C)
        s.Emit(s.Let(new UType.Object("/Script/Engine.SaveGame"), s.Local("Save"),
            s.CallMath(p.ImportFunction("/Script/Engine.GameplayStatics:CreateSaveGameObject"), s.Object(logClass)),
            s.Pointer("Save", fn.Index)));

        // Save.Text = "Hello from NeoRune! Level=" + GetCurrentLevelName(self, true)
        var text = s.Pointer("Text", logClass);
        s.Emit(s.Let(UType.String,
            s.Context(s.Local("Save"), s.Member("Text", logClass), text),
            s.CallMath(p.ImportFunction("/Script/Engine.KismetStringLibrary:Concat_StrStr"),
                S.Str("Hello from NeoRune! Level="),
                s.CallMath(p.ImportFunction("/Script/Engine.GameplayStatics:GetCurrentLevelName"), S.Self(), S.Bool(true))),
            text));

        // SaveGameToSlot(Save, "NeoRuneHello", 0)
        s.Emit(s.CallMath(p.ImportFunction("/Script/Engine.GameplayStatics:SaveGameToSlot"), s.Local("Save"), S.Str(Mod), S.Int(0)));

        mod.Write(assetsDir);
    }
}
