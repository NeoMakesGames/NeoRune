using System.Numerics;

namespace NeoRune.Packaging;

/// <summary>
/// A model converted for the game, whatever file it came from: bones (a component each), parts (the faces of one bone
/// that use one texture, in the bone's space), textures (PNG), animations baked to 30 frames a second and collision
/// boxes. Unreal space: X forward, Y right, Z up, centimetres; a triangle (a, b, c) faces the side where
/// (b - a) x (c - a) points away (the game's winding).
/// </summary>
public abstract class ConvertedModel
{
    public const int FramesPerSecond = 30;

    public List<ModelBone> Bones = new();
    public List<ModelPart> Parts = new();
    /// <summary>The textures as PNG files, upscaled (nearest neighbour) so the game's smooth filtering keeps pixels sharp.</summary>
    public List<byte[]> Textures = new();
    public List<ModelAnimation> Animations = new();
    public List<string> Warnings = new();
    /// <summary>The model's collision boxes.</summary>
    public List<ModelBox> Boxes = new();
    /// <summary>How each texture is drawn (by texture index; missing = lit): see <see cref="TextureLook"/>.</summary>
    public Dictionary<int, TextureLook> Looks = new();
    /// <summary>Named points on bones (Blockbench locators): places to attach things to.</summary>
    public List<ModelLocator> Locators = new();
    /// <summary>Animated textures by texture index: every frame in play order (the first is <see cref="Textures"/>' own) and seconds per frame.</summary>
    public Dictionary<int, (List<byte[]> Frames, float Seconds)> Flipbooks = new();

    /// <summary>The look a picture's own transparency asks for: lit, or cut out where it's clear, or see-through.</summary>
    protected static TextureLook LookOf(byte[] png) => Png.Transparency(png) switch { 1 => TextureLook.Cutout, 2 => TextureLook.SeeThrough, _ => TextureLook.Lit };

    /// <summary>The part of a bone that uses a texture, made the first time.</summary>
    protected ModelPart Part(int bone, int texture)
    {
        foreach (var p in Parts) if (p.Bone == bone && p.Texture == texture) return p;
        var part = new ModelPart { Bone = bone, Texture = texture };
        Parts.Add(part);
        return part;
    }

    /// <summary>A box around each part (in its bone's space): collision for models that don't say otherwise.</summary>
    protected List<ModelBox> PartBounds(IEnumerable<ModelPart> parts)
    {
        var boxes = new List<ModelBox>();
        foreach (var part in parts)
        {
            if (part.Vertices.Count == 0) continue;
            var min = part.Vertices.Aggregate(Vector3.Min);
            var max = part.Vertices.Aggregate(Vector3.Max);
            boxes.Add(new ModelBox(part.Bone, (min + max) / 2, (max - min) / 2, Quaternion.Identity));
        }
        return boxes;
    }
}

/// <summary>How a texture is drawn: lit like the game's mobs, glowing (unlit), cut out where clear, or see-through (both unlit).</summary>
public enum TextureLook { Lit = 0, Glowing = 1, Cutout = 2, SeeThrough = 3 }

/// <summary>A named point on a bone: its place and turn relative to the bone (Unreal space).</summary>
public sealed record ModelLocator(string Name, int Bone, Vector3 Location, Quaternion Rotation);

/// <summary>Loads a model file by its extension.</summary>
public static class ModelFiles
{
    public static readonly string[] Extensions = { ".bbmodel", ".gltf", ".glb", ".obj" };

    public static ConvertedModel Load(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".bbmodel" => BlockbenchModel.Load(path),
        ".gltf" or ".glb" => GltfModel.Load(path),
        ".obj" => ObjModel.Load(path),
        var other => throw new InvalidDataException($"{other} isn't a model format NeoRune reads"),
    };
}
