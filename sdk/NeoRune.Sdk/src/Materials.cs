using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>
    /// Materials for your own meshes and models, made from the game's master materials (a mod can't compile new
    /// materials, but it can make instances of the game's and set their parameters):
    /// <code>
    /// var black = Materials.Colour(this, new FLinearColor { R = 0.02f, G = 0.02f, B = 0.02f, A = 1 });   // lit, like the world
    /// var glow = Materials.Glowing(this, new FLinearColor { R = 1, G = 0.2f, B = 0.1f, A = 1 });          // unlit
    /// var skin = Materials.Textured(this, Images.Load(this, "golem.png"));                               // lit like the game's mobs
    /// mesh.SetMaterial(0, black);
    /// </code>
    /// Each call makes a new material instance: make one per look and reuse it. The result is a
    /// UMaterialInstanceDynamic, so its parameters can be changed later (SetVectorParameterValue("Colour", ...),
    /// SetTextureParameterValue("BaseColour", ...)).
    /// </summary>
    public static class Materials
    {
        /// <summary>The game's character material (its mobs and heroes): texture parameter "BaseColour".</summary>
        public const string Character = "/Game/Spicewood/Materials/Master/Characters/M_Character.M_Character";
        /// <summary>The game's prop material: texture parameter "BaseColour".</summary>
        public const string Props = "/Game/Spicewood/Materials/Master/EnvironmentProps/M_Props.M_Props";
        /// <summary>A lit single colour: vector parameter "Colour".</summary>
        public const string SolidColour = "/Game/Spicewood/Materials/Master/M_SolidColour.M_SolidColour";
        /// <summary>The engine's unlit textured material (texture parameter "SlateUI"): pictures that glow.</summary>
        public const string UnlitTexture = "/Engine/EngineMaterials/Widget3DPassThrough_Opaque.Widget3DPassThrough_Opaque";
        /// <summary>The same, with holes where the picture is clear.</summary>
        public const string CutoutTexture = "/Engine/EngineMaterials/Widget3DPassThrough_Masked.Widget3DPassThrough_Masked";
        /// <summary>The same, see-through where the picture is.</summary>
        public const string SeeThroughTexture = "/Engine/EngineMaterials/Widget3DPassThrough_Translucent.Widget3DPassThrough_Translucent";
        /// <summary>An unlit (glowing) single colour: vector parameter "Colour".</summary>
        public const string SolidColourUnlit = "/Game/Spicewood/Materials/Master/M_SolidColour_Unlit.M_SolidColour_Unlit";

        /// <summary>A picture that glows (unlit): not darkened by shade.</summary>
        public static UMaterialInstanceDynamic? GlowingTexture(UObject context, UTexture? texture) => WithTexture(context, texture, UnlitTexture, "SlateUI");

        /// <summary>A picture with holes where it's clear (unlit).</summary>
        public static UMaterialInstanceDynamic? Cutout(UObject context, UTexture? texture) => WithTexture(context, texture, CutoutTexture, "SlateUI");

        /// <summary>A see-through picture: as clear as its pixels are (unlit).</summary>
        public static UMaterialInstanceDynamic? SeeThrough(UObject context, UTexture? texture) => WithTexture(context, texture, SeeThroughTexture, "SlateUI");

        /// <summary>An instance of a material with a texture parameter set.</summary>
        public static UMaterialInstanceDynamic? WithTexture(UObject context, UTexture? texture, string material, string parameter)
        {
            var instance = Create(context, material);
            if (instance != null && texture != null) instance.SetTextureParameterValue(parameter, texture);
            return instance;
        }

        /// <summary>A lit material of one colour.</summary>
        public static UMaterialInstanceDynamic? Colour(UObject context, FLinearColor colour)
        {
            var material = Create(context, SolidColour);
            material?.SetVectorParameterValue("Colour", colour);
            return material;
        }

        /// <summary>An unlit material of one colour: it glows at full brightness in the dark.</summary>
        public static UMaterialInstanceDynamic? Glowing(UObject context, FLinearColor colour)
        {
            var material = Create(context, SolidColourUnlit);
            material?.SetVectorParameterValue("Colour", colour);
            return material;
        }

        /// <summary>A material showing a picture (e.g. Images.Load), lit like the game's characters.</summary>
        public static UMaterialInstanceDynamic? Textured(UObject context, UTexture? texture) => Textured(context, texture, Character);

        /// <summary>A material showing a picture, made from any game material with a "BaseColour" texture (Character, Props).</summary>
        public static UMaterialInstanceDynamic? Textured(UObject context, UTexture? texture, string material)
        {
            var instance = Create(context, material);
            if (instance != null && texture != null) instance.SetTextureParameterValue("BaseColour", texture);
            return instance;
        }

        /// <summary>A new instance of any of the game's materials, by path ("/Game/.../M_X.M_X"), to set its parameters yourself.</summary>
        public static UMaterialInstanceDynamic? Create(UObject context, string material)
        {
            var parent = Load(material);
            if (parent == null) { Log.Write($"Materials: the game has no material {material}"); return null; }
            return UKismetMaterialLibrary.CreateDynamicMaterialInstance(context, parent, "None", EMIDCreationFlags.None);
        }

        /// <summary>One of the game's materials (or material instances) by path, as it is. Null if there's none.</summary>
        public static UMaterialInterface? Load(string material) =>
            UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(material))) as UMaterialInterface;

        /// <summary>Puts a material on every slot of a mesh.</summary>
        public static void Apply(UMeshComponent? mesh, UMaterialInterface? material)
        {
            if (mesh == null || material == null) return;
            int slots = mesh.GetNumMaterials();
            for (int i = 0; i < (slots < 1 ? 1 : slots); i++) mesh.SetMaterial(i, material);
        }
    }
}
