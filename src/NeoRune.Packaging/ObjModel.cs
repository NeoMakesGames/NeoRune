using System.Globalization;
using System.Numerics;

namespace NeoRune.Packaging;

/// <summary>
/// Converts a Wavefront .obj model (with its .mtl materials and pictures): one still mesh, a texture per material
/// (map_Kd, or the Kd colour). Objects or groups named "collision..." are collision only (their bounds); otherwise the
/// whole model's bounds collide. Axes and units as Blender exports them (Y up, the front +Z, metres), like glTF.
/// </summary>
public sealed class ObjModel : ConvertedModel
{
    const float Scale = 100f;

    public static ObjModel Load(string path)
    {
        var model = new ObjModel();
        model.Read(path);
        return model;
    }

    void Read(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var normals = new List<Vector3>();
        var materials = new Dictionary<string, (byte[]? Picture, Vector3 Colour)>();
        var textureOf = new Dictionary<string, int>();
        var collision = new ModelPart { Bone = 0, Texture = -1 };
        bool inCollision = false, anyCollision = false;
        string material = "";
        Bones.Add(new ModelBone("root", -1, Vector3.Zero, Quaternion.Identity));

        int line = 0;
        foreach (var raw in File.ReadLines(path))
        {
            line++;
            var text = raw.Trim();
            if (text.Length == 0 || text[0] == '#') continue;
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "v": positions.Add(new Vector3(F(parts, 1, line), F(parts, 2, line), F(parts, 3, line))); break;
                case "vt": uvs.Add(new Vector2(F(parts, 1, line), 1 - (parts.Length > 2 ? F(parts, 2, line) : 0))); break;   // .obj's v runs up
                case "vn": normals.Add(new Vector3(F(parts, 1, line), F(parts, 2, line), F(parts, 3, line))); break;
                case "mtllib":
                    var lib = Path.Combine(folder, text[(text.IndexOf(' ') + 1)..].Trim());
                    if (File.Exists(lib)) ReadMaterials(lib, materials);
                    else Warnings.Add($"{Path.GetFileName(lib)} isn't next to the model: its materials are grey");
                    break;
                case "usemtl": material = parts.Length > 1 ? parts[1] : ""; break;
                case "o":
                case "g":
                    inCollision = parts.Length > 1 && parts[1].StartsWith("collision", StringComparison.OrdinalIgnoreCase);
                    anyCollision |= inCollision;
                    break;
                case "f":
                    if (parts.Length < 4) break;
                    var corners = parts.Skip(1).Select(c => Corner(c, positions.Count, uvs.Count, normals.Count, line)).ToList();
                    ModelPart part;
                    if (inCollision) part = collision;
                    else
                    {
                        if (!textureOf.TryGetValue(material, out int texture))
                        {
                            var (picture, colour) = materials.TryGetValue(material, out var m) ? m : (null, new Vector3(0.8f));
                            var png = picture ?? Png.Solid(Byte(colour.X), Byte(colour.Y), Byte(colour.Z));
                            if (LookOf(png) is var look && look != TextureLook.Lit) Looks[Textures.Count] = look;
                            Textures.Add(Png.UpscaleNearest(png, 256, 2048));
                            texture = textureOf[material] = Textures.Count - 1;
                        }
                        part = Part(0, texture);
                    }
                    // A fan of triangles; counter-clockwise (the .obj front) keeps its order in Unreal's mirrored axes.
                    var p0 = positions[corners[0].P];
                    for (int i = 1; i + 1 < corners.Count; i++)
                    {
                        var tri = new[] { corners[0], corners[i], corners[i + 1] };
                        var flat = Vector3.Cross(positions[tri[1].P] - p0, positions[tri[2].P] - p0);
                        foreach (var (p, t, n) in tri)
                        {
                            part.Vertices.Add(ToUnreal(positions[p]));
                            part.Normals.Add(Direction(n >= 0 ? normals[n] : flat));
                            part.Uvs.Add(t >= 0 ? uvs[t] : Vector2.Zero);
                            part.Triangles.Add(part.Vertices.Count - 1);
                        }
                    }
                    break;
            }
        }
        Boxes = anyCollision ? PartBounds(new[] { collision }) : PartBounds(new[] { new ModelPart { Bone = 0, Vertices = Parts.SelectMany(p => p.Vertices).ToList() } });
    }

    void ReadMaterials(string file, Dictionary<string, (byte[]? Picture, Vector3 Colour)> materials)
    {
        var folder = Path.GetDirectoryName(file) ?? ".";
        string name = "";
        foreach (var raw in File.ReadLines(file))
        {
            var text = raw.Trim();
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (parts[0] == "newmtl") { name = parts[1]; materials[name] = (null, new Vector3(0.8f)); }
            else if (parts[0] == "Kd" && parts.Length >= 4 && name.Length > 0)
                materials[name] = (materials[name].Picture, new Vector3(Num(parts[1]), Num(parts[2]), Num(parts[3])));
            else if (parts[0] == "map_Kd" && name.Length > 0)
            {
                // The file name is the last word (options such as -s come first).
                var picture = Path.Combine(folder, parts[^1]);
                if (File.Exists(picture)) materials[name] = (File.ReadAllBytes(picture), materials[name].Colour);
                else Warnings.Add($"the picture {parts[^1]} of material {name} isn't next to the model: it's drawn in its colour");
            }
        }
    }

    static (int P, int T, int N) Corner(string corner, int positions, int uvs, int normals, int line)
    {
        var ids = corner.Split('/');
        int Index(int k, int count)
        {
            if (k >= ids.Length || ids[k].Length == 0) return -1;
            int i = int.Parse(ids[k], CultureInfo.InvariantCulture);
            int index = i < 0 ? count + i : i - 1;
            if (index < 0 || index >= count) throw new InvalidDataException($"line {line}: the face refers to {corner}, which doesn't exist");
            return index;
        }
        int p = Index(0, positions);
        if (p < 0) throw new InvalidDataException($"line {line}: a face corner without a position");
        return (p, Index(1, uvs), Index(2, normals));
    }

    static float F(string[] parts, int i, int line) =>
        i < parts.Length && float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new InvalidDataException($"line {line}: a number is missing");

    static float Num(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // .mtl colours are as seen (sRGB-ish), like the pictures.
    static byte Byte(float v) => (byte)Math.Clamp(MathF.Round(v * 255), 0, 255);

    static Vector3 ToUnreal(Vector3 v) => new Vector3(v.Z, -v.X, v.Y) * Scale;

    static Vector3 Direction(Vector3 v)
    {
        var d = new Vector3(v.Z, -v.X, v.Y);
        return d.LengthSquared() > 0 ? Vector3.Normalize(d) : Vector3.UnitZ;
    }
}
