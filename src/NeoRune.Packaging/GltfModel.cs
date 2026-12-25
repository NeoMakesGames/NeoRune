using System.Numerics;
using System.Text;
using System.Text.Json;

namespace NeoRune.Packaging;

/// <summary>
/// Converts a glTF model (.gltf with its .bin and pictures, or one .glb), as Blender and most 3D tools export it:
/// <list type="bullet">
/// <item>Nodes become bones and keep their place, turn and scale.</item>
/// <item>Each material's base colour texture (or colour) becomes a texture.</item>
/// <item>Animations are baked at 30 frames a second (linear, step and cubic spline).</item>
/// <item>Skinned meshes are attached rigidly: each triangle follows the joint that moves it most (right for blocky
/// characters; smooth skin creases at the joints).</item>
/// <item>Nodes named "collision..." are collision only (their meshes' bounds); otherwise each part's bounds collide.</item>
/// </list>
/// glTF is right-handed, Y up, the front +Z, metres; Unreal is X forward, Y right, Z up, centimetres. Counter-clockwise
/// faces (glTF's front) wind the game's way once mirrored into Unreal's axes, so they keep their order.
/// </summary>
public sealed class GltfModel : ConvertedModel
{
    const float Scale = 100f;

    readonly List<byte[]> buffers = new();
    readonly Dictionary<int, int> textureOfMaterial = new();
    int[] boneOfNode = System.Array.Empty<int>();
    readonly HashSet<int> collisionNodes = new();
    readonly List<(Vector3 T, Quaternion R, Vector3 S)> rest = new();   // each node's local transform, glTF space
    readonly List<ModelPart> collisionParts = new();
    string folder = ".";
    JsonElement root;

    public static GltfModel Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        string json;
        byte[]? bin = null;
        if (bytes.Length >= 12 && BitConverter.ToUInt32(bytes, 0) == 0x46546C67)   // "glTF": binary
        {
            json = "";
            int offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                int length = BitConverter.ToInt32(bytes, offset);
                uint type = BitConverter.ToUInt32(bytes, offset + 4);
                if (offset + 8 + length > bytes.Length) throw new InvalidDataException("the .glb file is cut short");
                if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(bytes, offset + 8, length);
                else if (type == 0x004E4942) bin = bytes[(offset + 8)..(offset + 8 + length)];
                offset += 8 + length;
            }
            if (json.Length == 0) throw new InvalidDataException("the .glb file has no JSON chunk");
        }
        else json = Encoding.UTF8.GetString(bytes);
        using var doc = JsonDocument.Parse(json);
        var model = new GltfModel { folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "." };
        model.Read(doc.RootElement, bin);
        return model;
    }

    void Read(JsonElement json, byte[]? bin)
    {
        root = json;
        foreach (var b in Array(json, "buffers"))
        {
            var uri = Str(b, "uri");
            if (uri == null) buffers.Add(bin ?? throw new InvalidDataException("a buffer has no data"));
            else buffers.Add(LoadUri(uri));
        }

        // Bones: bone 0 is the model's root; the scene's nodes hang under it, in their tree.
        var nodes = Array(json, "nodes");
        boneOfNode = Enumerable.Repeat(-1, nodes.Count).ToArray();
        for (int i = 0; i < nodes.Count; i++) rest.Add(NodeTransform(nodes[i]));
        Bones.Add(new ModelBone("root", -1, Vector3.Zero, Quaternion.Identity));
        int scene = json.TryGetProperty("scene", out var sc) ? sc.GetInt32() : 0;
        var scenes = Array(json, "scenes");
        var roots = scenes.Count > scene ? Ints(scenes[scene], "nodes") : Enumerable.Range(0, nodes.Count).Where(n => !nodes.Any(p => Ints(p, "children").Contains(n))).ToList();
        foreach (var n in roots) AddNode(nodes, n, 0, false);

        // Meshes, once every node has its bone (skins point at joints anywhere in the tree).
        for (int n = 0; n < nodes.Count; n++)
            if (boneOfNode[n] >= 0 && nodes[n].TryGetProperty("mesh", out var mesh)) AddMesh(nodes[n], n, mesh.GetInt32());

        Boxes = collisionNodes.Count > 0 ? PartBounds(collisionParts) : PartBounds(Parts);
        foreach (var a in Array(json, "animations")) ReadAnimation(a, nodes.Count);
    }

    void AddNode(List<JsonElement> nodes, int n, int parentBone, bool inCollision)
    {
        if (n < 0 || n >= nodes.Count || boneOfNode[n] >= 0) return;
        var node = nodes[n];
        var name = Str(node, "name") ?? $"node{n}";
        bool collision = inCollision || name.StartsWith("collision", StringComparison.OrdinalIgnoreCase);
        if (collision) collisionNodes.Add(n);
        var (t, r, s) = rest[n];
        Bones.Add(new ModelBone(name, parentBone, ToUnreal(t), ToUnreal(r)) { Scale = ToUnrealScale(s) });
        boneOfNode[n] = Bones.Count - 1;
        foreach (var child in Ints(node, "children")) AddNode(nodes, child, boneOfNode[n], collision);
    }

    // ---------------------------------------------------------------- meshes

    void AddMesh(JsonElement node, int nodeIndex, int meshIndex)
    {
        var meshes = Array(root, "meshes");
        if (meshIndex < 0 || meshIndex >= meshes.Count) return;
        bool collision = collisionNodes.Contains(nodeIndex);
        // A skin: joints (nodes) and inverse bind matrices (mesh space to each joint's space).
        List<int>? joints = null;
        List<Matrix4x4>? inverseBind = null;
        if (node.TryGetProperty("skin", out var skinIndex))
        {
            var skin = Array(root, "skins")[skinIndex.GetInt32()];
            joints = Ints(skin, "joints");
            inverseBind = skin.TryGetProperty("inverseBindMatrices", out var ibm)
                ? Floats(ibm.GetInt32()).Chunk(16).Select(m => new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15])).ToList()
                : joints.Select(_ => Matrix4x4.Identity).ToList();
        }

        foreach (var primitive in Array(meshes[meshIndex], "primitives"))
        {
            int mode = primitive.TryGetProperty("mode", out var md) ? md.GetInt32() : 4;
            if (mode != 4) { Warnings.Add($"mesh {meshIndex}: only triangles are drawn (a primitive of mode {mode} was left out)"); continue; }
            if (!primitive.TryGetProperty("attributes", out var attributes) || !attributes.TryGetProperty("POSITION", out var pos)) continue;
            var positions = Vec3s(pos.GetInt32());
            var normals = attributes.TryGetProperty("NORMAL", out var nor) ? Vec3s(nor.GetInt32()) : null;
            var uvs = attributes.TryGetProperty("TEXCOORD_0", out var tc) ? Vec2s(tc.GetInt32()) : null;
            var indices = primitive.TryGetProperty("indices", out var ind) ? Indices(ind.GetInt32()) : Enumerable.Range(0, positions.Count).ToList();
            int texture = collision ? -1 : TextureOf(primitive.TryGetProperty("material", out var mat) ? mat.GetInt32() : -1);
            List<int[]>? vertexJoints = null;
            List<float[]>? vertexWeights = null;
            if (joints != null && attributes.TryGetProperty("JOINTS_0", out var j0) && attributes.TryGetProperty("WEIGHTS_0", out var w0))
            {
                vertexJoints = Floats(j0.GetInt32()).Chunk(4).Select(c => c.Select(x => (int)x).ToArray()).ToList();
                vertexWeights = Floats(w0.GetInt32()).Chunk(4).ToList();
            }

            var added = new Dictionary<(int Vertex, int Bone), int>();
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                if (a >= positions.Count || b >= positions.Count || c >= positions.Count) continue;
                // The bone: the node's own, or for a skin the joint with the most weight over the triangle's corners.
                int bone = boneOfNode[nodeIndex];
                Matrix4x4 toBone = Matrix4x4.Identity;
                if (vertexJoints != null && vertexWeights != null && joints != null && inverseBind != null)
                {
                    var totals = new Dictionary<int, float>();
                    foreach (var v in new[] { a, b, c })
                        for (int k = 0; k < 4; k++)
                            totals[vertexJoints[v][k]] = totals.GetValueOrDefault(vertexJoints[v][k]) + vertexWeights[v][k];
                    int joint = totals.MaxBy(x => x.Value).Key;
                    if (joint >= 0 && joint < joints.Count && boneOfNode[joints[joint]] >= 0)
                    {
                        bone = boneOfNode[joints[joint]];
                        toBone = inverseBind[joint];
                    }
                }
                var part = collision ? CollisionPart(bone) : Part(bone, texture);
                Vector3 flat = Vector3.Zero;
                if (normals == null)
                {
                    // No normals: flat, from the triangle (its outward side is where (b - a) x (c - a) points, in glTF's axes).
                    var pa = Vector3.Transform(positions[a], toBone); var pb = Vector3.Transform(positions[b], toBone); var pc = Vector3.Transform(positions[c], toBone);
                    flat = Vector3.Normalize(Vector3.Cross(pb - pa, pc - pa));
                }
                foreach (var v in new[] { a, b, c })
                {
                    if (normals != null && added.TryGetValue((v, part.Bone * 4096 + part.Texture), out int existing)) { part.Triangles.Add(existing); continue; }
                    part.Vertices.Add(ToUnreal(Vector3.Transform(positions[v], toBone)));
                    var n = normals != null ? Vector3.TransformNormal(normals[v], toBone) : flat;
                    part.Normals.Add(Direction(n));
                    part.Uvs.Add(uvs != null && v < uvs.Count ? uvs[v] : Vector2.Zero);
                    part.Triangles.Add(part.Vertices.Count - 1);
                    if (normals != null) added[(v, part.Bone * 4096 + part.Texture)] = part.Vertices.Count - 1;
                }
            }
        }
    }

    ModelPart CollisionPart(int bone)
    {
        foreach (var p in collisionParts) if (p.Bone == bone) return p;
        var part = new ModelPart { Bone = bone, Texture = -1 };
        collisionParts.Add(part);
        return part;
    }

    // ---------------------------------------------------------------- materials

    /// <summary>Our texture for a glTF material: its base colour texture, or a picture of its base colour.</summary>
    int TextureOf(int material)
    {
        if (textureOfMaterial.TryGetValue(material, out int known)) return known;
        byte[] png = Png.Solid(200, 200, 200);
        var materials = Array(root, "materials");
        if (material >= 0 && material < materials.Count)
        {
            var m = materials[material];
            var pbr = m.TryGetProperty("pbrMetallicRoughness", out var p) ? p : default;
            byte[]? picture = null;
            if (pbr.ValueKind == JsonValueKind.Object && pbr.TryGetProperty("baseColorTexture", out var bct) && bct.TryGetProperty("index", out var ti))
                picture = Picture(ti.GetInt32());
            if (picture != null) png = picture;
            else if (pbr.ValueKind == JsonValueKind.Object && pbr.TryGetProperty("baseColorFactor", out var f) && f.GetArrayLength() >= 3)
                png = Png.Solid(ToSrgb(f[0].GetSingle()), ToSrgb(f[1].GetSingle()), ToSrgb(f[2].GetSingle()));
        }
        // The look: unlit or emissive materials glow; alpha modes cut out or blend.
        var look = TextureLook.Lit;
        if (material >= 0 && material < materials.Count)
        {
            var m = materials[material];
            bool unlit = m.TryGetProperty("extensions", out var ext) && ext.TryGetProperty("KHR_materials_unlit", out _);
            bool emissive = m.TryGetProperty("emissiveFactor", out var ef) && ef.EnumerateArray().Any(x => x.GetSingle() > 0.01f);
            look = (Str(m, "alphaMode") ?? "OPAQUE") switch
            {
                "MASK" => TextureLook.Cutout,
                "BLEND" => TextureLook.SeeThrough,
                _ => unlit || emissive ? TextureLook.Glowing : TextureLook.Lit,
            };
        }
        if (look != TextureLook.Lit) Looks[Textures.Count] = look;
        Textures.Add(Png.UpscaleNearest(png, 256, 2048));
        textureOfMaterial[material] = Textures.Count - 1;
        return Textures.Count - 1;
    }

    static byte ToSrgb(float linear) => (byte)Math.Clamp(MathF.Round(MathF.Pow(Math.Clamp(linear, 0, 1), 1 / 2.2f) * 255), 0, 255);

    byte[]? Picture(int textureIndex)
    {
        var textures = Array(root, "textures");
        if (textureIndex < 0 || textureIndex >= textures.Count || !textures[textureIndex].TryGetProperty("source", out var src)) return null;
        var images = Array(root, "images");
        int i = src.GetInt32();
        if (i < 0 || i >= images.Count) return null;
        var image = images[i];
        try
        {
            if (image.TryGetProperty("bufferView", out var bv)) return View(bv.GetInt32()).ToArray();
            var uri = Str(image, "uri");
            return uri != null ? LoadUri(uri) : null;
        }
        catch (Exception e) when (e is IOException or FormatException)
        {
            Warnings.Add($"image {i} can't be read ({e.Message}): its parts are grey");
            return null;
        }
    }

    // ---------------------------------------------------------------- animations

    void ReadAnimation(JsonElement a, int nodeCount)
    {
        var channels = new List<(int Node, string Path, float[] Times, float[] Values, string Interpolation)>();
        var samplers = Array(a, "samplers");
        foreach (var ch in Array(a, "channels"))
        {
            if (!ch.TryGetProperty("target", out var target) || !target.TryGetProperty("node", out var node)) continue;
            var path = Str(target, "path") ?? "";
            if (path is not ("translation" or "rotation" or "scale")) continue;
            var sampler = samplers[ch.GetProperty("sampler").GetInt32()];
            channels.Add((node.GetInt32(), path, Floats(sampler.GetProperty("input").GetInt32()), Floats(sampler.GetProperty("output").GetInt32()), Str(sampler, "interpolation") ?? "LINEAR"));
        }
        if (channels.Count == 0) return;
        float length = channels.Max(c => c.Times.Length > 0 ? c.Times[^1] : 0);
        var anim = new ModelAnimation { Name = Str(a, "name") ?? $"animation{Animations.Count}", Length = length, Loop = 0 };
        int frames = Math.Max(1, (int)MathF.Ceiling(length * FramesPerSecond) + 1);
        for (int f = 0; f < frames; f++)
        {
            float time = Math.Min(length, f / (float)FramesPerSecond);
            var pose = rest.ToList();
            foreach (var c in channels)
            {
                if (c.Node < 0 || c.Node >= nodeCount) continue;
                var (t, r, s) = pose[c.Node];
                if (c.Path == "rotation") r = SampleQuat(c.Times, c.Values, c.Interpolation, time);
                else
                {
                    var v = SampleVec(c.Times, c.Values, c.Interpolation, time);
                    if (c.Path == "translation") t = v; else s = v;
                }
                pose[c.Node] = (t, r, s);
            }
            for (int bone = 0; bone < Bones.Count; bone++)
            {
                int node = System.Array.IndexOf(boneOfNode, bone);
                if (node < 0) { anim.Frames.Add((Vector3.Zero, Quaternion.Identity, Vector3.One)); continue; }
                var (t, r, s) = pose[node];
                anim.Frames.Add((ToUnreal(t), ToUnreal(r), ToUnrealScale(s)));
            }
        }
        Animations.Add(anim);
    }

    static Vector3 SampleVec(float[] times, float[] values, string interpolation, float time)
    {
        bool cubic = interpolation == "CUBICSPLINE";
        int stride = cubic ? 9 : 3;
        Vector3 At(int key, int part) => new(values[key * stride + part * 3], values[key * stride + part * 3 + 1], values[key * stride + part * 3 + 2]);
        int valuePart = cubic ? 1 : 0;
        if (times.Length == 0 || values.Length < stride) return Vector3.Zero;
        if (time <= times[0]) return At(0, valuePart);
        if (time >= times[^1]) return At(times.Length - 1, valuePart);
        int i = 0;
        while (i + 1 < times.Length && times[i + 1] < time) i++;
        float dt = times[i + 1] - times[i];
        float u = dt > 0 ? (time - times[i]) / dt : 0;
        if (interpolation == "STEP") return At(i, 0);
        if (!cubic) return Vector3.Lerp(At(i, 0), At(i + 1, 0), u);
        // Hermite: value and out-tangent of key i, in-tangent and value of key i + 1.
        float u2 = u * u, u3 = u2 * u;
        return (2 * u3 - 3 * u2 + 1) * At(i, 1) + (u3 - 2 * u2 + u) * dt * At(i, 2) + (-2 * u3 + 3 * u2) * At(i + 1, 1) + (u3 - u2) * dt * At(i + 1, 0);
    }

    static Quaternion SampleQuat(float[] times, float[] values, string interpolation, float time)
    {
        bool cubic = interpolation == "CUBICSPLINE";
        int stride = cubic ? 12 : 4;
        Quaternion At(int key, int part) => new(values[key * stride + part * 4], values[key * stride + part * 4 + 1], values[key * stride + part * 4 + 2], values[key * stride + part * 4 + 3]);
        int valuePart = cubic ? 1 : 0;
        if (times.Length == 0 || values.Length < stride) return Quaternion.Identity;
        if (time <= times[0]) return Quaternion.Normalize(At(0, valuePart));
        if (time >= times[^1]) return Quaternion.Normalize(At(times.Length - 1, valuePart));
        int i = 0;
        while (i + 1 < times.Length && times[i + 1] < time) i++;
        float dt = times[i + 1] - times[i];
        float u = dt > 0 ? (time - times[i]) / dt : 0;
        if (interpolation == "STEP") return Quaternion.Normalize(At(i, 0));
        // Cubic spline rotations are close enough slerped between the key values.
        return Quaternion.Slerp(Quaternion.Normalize(At(i, valuePart)), Quaternion.Normalize(At(i + 1, valuePart)), u);
    }

    // ---------------------------------------------------------------- axes

    /// <summary>A glTF position in Unreal space: front (+Z) to +X, the model's right (-X) to +Y, up (+Y) to +Z; metres to cm.</summary>
    static Vector3 ToUnreal(Vector3 v) => new Vector3(v.Z, -v.X, v.Y) * Scale;

    static Vector3 Direction(Vector3 v)
    {
        var d = new Vector3(v.Z, -v.X, v.Y);
        return d.LengthSquared() > 0 ? Vector3.Normalize(d) : Vector3.UnitZ;
    }

    /// <summary>The same turn in Unreal's axes: the axis maps like a position, flipped, since the axis change is a mirror.</summary>
    static Quaternion ToUnreal(Quaternion q) => Quaternion.Normalize(new Quaternion(-q.Z, q.X, -q.Y, q.W));

    static Vector3 ToUnrealScale(Vector3 s) => new(s.Z, s.X, s.Y);

    static (Vector3, Quaternion, Vector3) NodeTransform(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var m) && m.GetArrayLength() == 16)
        {
            var a = m.EnumerateArray().Select(x => x.GetSingle()).ToArray();
            var matrix = new Matrix4x4(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
            if (Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var translation)) return (translation, rotation, scale);
            return (matrix.Translation, Quaternion.Identity, Vector3.One);
        }
        var t = node.TryGetProperty("translation", out var tv) ? new Vector3(tv[0].GetSingle(), tv[1].GetSingle(), tv[2].GetSingle()) : Vector3.Zero;
        var r = node.TryGetProperty("rotation", out var rv) ? new Quaternion(rv[0].GetSingle(), rv[1].GetSingle(), rv[2].GetSingle(), rv[3].GetSingle()) : Quaternion.Identity;
        var s = node.TryGetProperty("scale", out var sv) ? new Vector3(sv[0].GetSingle(), sv[1].GetSingle(), sv[2].GetSingle()) : Vector3.One;
        return (t, r, s);
    }

    // ---------------------------------------------------------------- buffers and accessors

    byte[] LoadUri(string uri)
    {
        if (uri.StartsWith("data:"))
        {
            int comma = uri.IndexOf(',');
            if (comma < 0) throw new FormatException("a data URI has no data");
            return Convert.FromBase64String(uri[(comma + 1)..]);
        }
        var file = Path.Combine(folder, Uri.UnescapeDataString(uri));
        if (!File.Exists(file)) throw new FileNotFoundException($"{uri} isn't next to the model", file);
        return File.ReadAllBytes(file);
    }

    ReadOnlySpan<byte> View(int index)
    {
        var view = Array(root, "bufferViews")[index];
        var buffer = buffers[view.GetProperty("buffer").GetInt32()];
        int offset = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
        return buffer.AsSpan(offset, view.GetProperty("byteLength").GetInt32());
    }

    /// <summary>An accessor's values as floats (normalized integers scaled to 0..1 or -1..1; other integers as they are).</summary>
    float[] Floats(int index)
    {
        var accessor = Array(root, "accessors")[index];
        int count = accessor.GetProperty("count").GetInt32();
        int components = (Str(accessor, "type") ?? "SCALAR") switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, "MAT3" => 9, "MAT2" => 4, var t => throw new InvalidDataException($"accessor type {t}") };
        int componentType = accessor.GetProperty("componentType").GetInt32();
        bool normalized = accessor.TryGetProperty("normalized", out var nz) && nz.ValueKind == JsonValueKind.True;
        int size = componentType switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => throw new InvalidDataException($"component type {componentType}") };
        var result = new float[count * components];
        if (!accessor.TryGetProperty("bufferView", out var bv)) return result;   // all zeros (sparse accessors aren't read)
        var bytes = View(bv.GetInt32());
        int offset = accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
        var viewElement = Array(root, "bufferViews")[bv.GetInt32()];
        int stride = viewElement.TryGetProperty("byteStride", out var st) && st.GetInt32() > 0 ? st.GetInt32() : size * components;
        for (int i = 0; i < count; i++)
            for (int c = 0; c < components; c++)
            {
                int at = offset + i * stride + c * size;
                float v = componentType switch
                {
                    5126 => BitConverter.ToSingle(bytes.Slice(at, 4)),
                    5125 => BitConverter.ToUInt32(bytes.Slice(at, 4)),
                    5123 => normalized ? BitConverter.ToUInt16(bytes.Slice(at, 2)) / 65535f : BitConverter.ToUInt16(bytes.Slice(at, 2)),
                    5122 => normalized ? Math.Max(BitConverter.ToInt16(bytes.Slice(at, 2)) / 32767f, -1) : BitConverter.ToInt16(bytes.Slice(at, 2)),
                    5121 => normalized ? bytes[at] / 255f : bytes[at],
                    _ => normalized ? Math.Max((sbyte)bytes[at] / 127f, -1) : (sbyte)bytes[at],
                };
                result[i * components + c] = v;
            }
        return result;
    }

    List<Vector3> Vec3s(int accessor) => Floats(accessor).Chunk(3).Select(c => new Vector3(c[0], c[1], c[2])).ToList();
    List<Vector2> Vec2s(int accessor) => Floats(accessor).Chunk(2).Select(c => new Vector2(c[0], c[1])).ToList();
    List<int> Indices(int accessor) => Floats(accessor).Select(f => (int)f).ToList();

    static List<JsonElement> Array(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().ToList() : new();

    static List<int> Ints(JsonElement e, string name) => Array(e, name).Select(x => x.GetInt32()).ToList();

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
