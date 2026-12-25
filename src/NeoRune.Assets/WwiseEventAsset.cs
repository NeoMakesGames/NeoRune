using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>
/// Writes a cooked Wwise event asset (UAkAudioEvent) the way Minecraft Dungeons II's own are: its cooked data names one
/// event bank and one media file, both "BulkData" (stored inside this asset), so the game's Wwise loads them with the
/// asset. That's the only way this game's Wwise loads sounds (loose .bnk files are ignored).
/// The layout is the game's own (sfx_ui_chatlog_severity_high_Play):
/// unversioned properties, the bank and the .wem inline in the export, located by two data resources.
/// </summary>
public static class WwiseEventAsset
{
    const string AkAudioEvent = "/Script/AkAudio.AkAudioEvent";

    /// <param name="packageName">e.g. "/Game/Mods/MyMod/Sounds/click"; the asset is named after its last part.</param>
    /// <param name="bank">An event bank (type 30) without media: the media is <paramref name="wem"/>.</param>
    public static string Write(string directory, string packageName, uint eventId, uint bankId, byte[] bank, uint mediaId, string mediaName, byte[] wem, float seconds)
    {
        var assetName = packageName[(packageName.LastIndexOf('/') + 1)..];
        var p = new PackageBuilder(packageName);
        var asset = p.Asset;
        asset.PackageFlags |= EPackageFlags.PKG_UnversionedProperties;

        var classIndex = p.ImportClass(AkAudioEvent);
        var template = p.ImportDefaultObject(AkAudioEvent);
        int Name(string s) { p.Name(s); return asset.SearchNameReference(new FString(s.Length == 0 ? "None" : s)); }
        int sfx = Name("SFX"), game = Name("Game"), debug = Name(assetName), media = Name(mediaName);
        p.Name(packageName);

        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void FName(int index) { w.Write(index); w.Write(0); }
        void Header(int values, byte? zeroMask)
        {
            // Unversioned fragment: skip 0, last, value count; a zero mask byte follows when some values are left out.
            ushort fragment = (ushort)(0x100 | (values << 9) | (zeroMask != null ? 0x80 : 0));
            w.Write(fragment);
            if (zeroMask != null) w.Write(zeroMask.Value);
        }
        void PackagedFile(uint hash, int? modularName)
        {
            // PackagingStrategy, PathName, ModularGameplayName, bStreaming, PrefetchSize, MemoryAlignment, bDeviceMemory, Hash.
            Header(8, (byte)(modularName != null ? 0x5A : 0x5E));
            w.Write((byte)3);                   // BulkData
            if (modularName != null) FName(modularName.Value);
            w.Write(16);                        // MemoryAlignment
            w.Write(hash);
        }

        w.Write((ushort)0x0108);                // UObject: no properties
        w.Write(0);
        Header(3, null);                        // FWwiseLocalizedEventCookedData: EventLanguageMap, DebugName, EventId
        w.Write(0); w.Write(1);                 // map: none to remove, one entry
        Header(3, 0x01);                        // key FWwiseLanguageCookedData (LanguageId 0 left out)
        FName(sfx);
        w.Write((byte)2);                       // LanguageRequirement: SFX
        Header(8, 0x40);                        // value FWwiseEventCookedData (DestroyOptions 0 left out)
        w.Write(eventId);
        w.Write(1);                             // SoundBanks
        Header(5, 0x02);                        //   FWwiseSoundBankCookedData (bContainsMedia false left out)
        w.Write(bankId);
        w.Write((byte)30);                      //   SoundBankType: Event
        FName(debug);
        PackagedFile(bankId, game);
        w.Write(1);                             // Media
        Header(3, null);                        //   FWwiseMediaCookedData
        w.Write(mediaId);
        FName(media);
        PackagedFile(mediaId, null);
        w.Write(0);                             // ExternalSources
        w.Write(0);                             // SwitchContainerLeaves
        w.Write(0); w.Write(0);                 // RequiredGroupValueSet
        FName(debug);                           // (event) DebugName
        FName(debug);                           // DebugName
        w.Write(eventId);                       // EventId

        // The bulk data: an index into the data resources, then the bytes inline.
        var resources = new List<FObjectDataResource>();
        foreach (var payload in new[] { bank, wem })
        {
            w.Write(resources.Count);
            resources.Add(new FObjectDataResource(EObjectDataResourceFlags.None, ms.Position, -1, payload.Length, payload.Length, FPackageIndex.FromRawIndex(0), 0));
            w.Write(payload);
        }
        w.Write(seconds);                       // MaximumDuration
        w.Write(seconds);                       // MinimumDuration
        w.Write(0);                             // IsInfinite
        w.Write(0f);                            // MaxAttenuationRadius
        w.Flush();

        asset.DataResourceVersion = EObjectDataResourceVersion.Initial;
        asset.DataResources = resources;
        var export = new RawExport
        {
            Data = ms.ToArray(),
            ObjectName = p.Name(assetName),
            ClassIndex = classIndex,
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = template,
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            Extras = System.Array.Empty<byte>(),
        };
        p.AddExport(export);
        return p.Write(directory, assetName);
    }
}
