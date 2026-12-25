using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace NeoRune.Packaging;

/// <summary>A bone of a converted model: a component at its pivot, placed relative to its parent bone.</summary>
public sealed record ModelBone(string Name, int Parent, Vector3 Location, Quaternion Rotation)
{
    /// <summary>The bone's rest scale (glTF nodes can have one; Blockbench groups can't).</summary>
    public Vector3 Scale { get; init; } = Vector3.One;
}

/// <summary>The faces of one bone that use one texture, relative to the bone's pivot (Unreal space, cm).</summary>
public sealed class ModelPart
{
    public int Bone;
    public int Texture;
    public List<Vector3> Vertices = new();
    public List<Vector3> Normals = new();
    public List<Vector2> Uvs = new();
    public List<int> Triangles = new();
}

/// <summary>A collision box on a bone: its centre and rotation relative to the bone's pivot, half its size (Unreal cm).</summary>
public sealed record ModelBox(int Bone, Vector3 Center, Vector3 Extent, Quaternion Rotation);

/// <summary>An animation baked to <see cref="BlockbenchModel.FramesPerSecond"/>: every frame, every bone's local transform.</summary>
public sealed class ModelAnimation
{
    public string Name = "";
    public float Length;
    /// <summary>0 = play once, 1 = loop, 2 = hold the last frame.</summary>
    public int Loop;
    /// <summary>Frames[f * boneCount + bone].</summary>
    public List<(Vector3 Location, Quaternion Rotation, Vector3 Scale)> Frames = new();
    /// <summary>Things that happen at a time: a sound (Kind 0, the sound's name) or a marker (Kind 1, its text).</summary>
    public List<(float Time, int Kind, string Value)> Events = new();
}

/// <summary>
/// Converts a Blockbench model (.bbmodel: cubes, mesh elements, the bone tree, textures and animations) into data a mod
/// builds meshes from at run time (ProceduralMeshComponent per bone). Blockbench is right-handed, Y up, 16 units to a
/// block; Unreal is left-handed, Z up, centimetres. The model's front (-Z, north) becomes Unreal's +X.
/// </summary>
public sealed class BlockbenchModel : ConvertedModel
{
    /// <summary>Unreal centimetres per Blockbench unit: a 16-unit block is 100 cm.</summary>
    public const float DefaultScale = 100f / 16f;
    // Collision: a box per cube (a mesh element's bounds). When the model has a group named "collision", only the
    // cubes in it, which aren't drawn.

    readonly float scale;
    readonly List<ModelBox> drawnBoxes = new();
    readonly List<ModelBox> collisionBoxes = new();
    bool hasCollisionGroup;
    bool inCollisionGroup;
    // Rest pose of each bone in Blockbench terms: pivot (model space) and Euler rotation (degrees).
    readonly List<Vector3> pivots = new();
    readonly List<Vector3> restEuler = new();
    readonly Dictionary<string, int> boneByUuid = new();

    BlockbenchModel(float scale) => this.scale = scale;

    public static BlockbenchModel Load(string path, float scale = DefaultScale)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var model = new BlockbenchModel(scale);
        model.Read(doc.RootElement, Path.GetDirectoryName(path) ?? ".");
        return model;
    }

    // ---------------------------------------------------------------- reading

    void Read(JsonElement root, string folder)
    {
        float resW = 16, resH = 16;
        if (root.TryGetProperty("resolution", out var res))
        {
            resW = Num(res, "width", 16);
            resH = Num(res, "height", 16);
        }
        var textureSizes = ReadTextures(root, folder, resW, resH);

        var elements = new Dictionary<string, JsonElement>();
        if (root.TryGetProperty("elements", out var els))
            foreach (var e in els.EnumerateArray())
                if (e.TryGetProperty("uuid", out var u)) elements[u.GetString()!] = e;
        var groupsByUuid = new Dictionary<string, JsonElement>();
        if (root.TryGetProperty("groups", out var gs) && gs.ValueKind == JsonValueKind.Array)
            foreach (var g in gs.EnumerateArray())
                if (g.TryGetProperty("uuid", out var u)) groupsByUuid[u.GetString()!] = g;

        // Bone 0: the model's root (elements outside every group hang here).
        AddBone("root", -1, Vector3.Zero, Vector3.Zero, "");
        if (root.TryGetProperty("outliner", out var outliner))
            foreach (var entry in outliner.EnumerateArray()) ReadOutliner(entry, 0, elements, groupsByUuid, textureSizes);
        else
            foreach (var e in elements.Values) AddElement(e, 0, textureSizes);

        Boxes = hasCollisionGroup ? collisionBoxes : drawnBoxes;
        for (int i = 0; i < Bones.Count; i++) Bones[i] = Bones[i] with { Location = LocalLocation(i, Vector3.Zero), Rotation = ToUnreal(Euler(restEuler[i])) };
        if (root.TryGetProperty("animations", out var anims))
            foreach (var a in anims.EnumerateArray()) ReadAnimation(a);
    }

    void ReadOutliner(JsonElement entry, int parent, Dictionary<string, JsonElement> elements, Dictionary<string, JsonElement> groups, List<Vector2> textureSizes)
    {
        if (entry.ValueKind == JsonValueKind.String)
        {
            if (elements.TryGetValue(entry.GetString()!, out var e)) AddElement(e, parent, textureSizes);
            return;
        }
        if (entry.ValueKind != JsonValueKind.Object) return;
        // Newer files keep the group's properties in "groups" and only uuid + children in the outliner.
        var group = entry;
        if (!entry.TryGetProperty("name", out _) && entry.TryGetProperty("uuid", out var gu) && groups.TryGetValue(gu.GetString()!, out var full)) group = full;
        if (group.TryGetProperty("visibility", out var vis) && vis.ValueKind == JsonValueKind.False) return;
        var name = Str(group, "name", $"bone{Bones.Count}");
        var uuid = Str(entry, "uuid", Str(group, "uuid", ""));
        int bone = AddBone(name, parent, Vec(group, "origin"), Vec(group, "rotation"), uuid);
        bool wasInCollision = inCollisionGroup;
        if (name.Equals("collision", StringComparison.OrdinalIgnoreCase)) { inCollisionGroup = true; hasCollisionGroup = true; }
        if (entry.TryGetProperty("children", out var children))
            foreach (var child in children.EnumerateArray()) ReadOutliner(child, bone, elements, groups, textureSizes);
        inCollisionGroup = wasInCollision;
    }

    /// <summary>A collision box from Blockbench corners (from, to) turned by <paramref name="rotation"/> about <paramref name="origin"/>.</summary>
    void AddBox(int bone, Vector3 from, Vector3 to, Vector3 origin, Matrix4x4 rotation)
    {
        var size = to - from;
        if (size.X <= 0 && size.Y <= 0 && size.Z <= 0) return;
        var center = Rotate((from + to) / 2, origin, rotation);
        var box = new ModelBox(bone, ToUnreal(center - pivots[bone]), new Vector3(MathF.Abs(size.Z), MathF.Abs(size.X), MathF.Abs(size.Y)) * scale / 2, ToUnreal(rotation));
        (inCollisionGroup ? collisionBoxes : drawnBoxes).Add(box);
    }

    int AddBone(string name, int parent, Vector3 pivot, Vector3 euler, string uuid)
    {
        Bones.Add(new ModelBone(name, parent, Vector3.Zero, Quaternion.Identity));
        pivots.Add(pivot);
        restEuler.Add(euler);
        if (uuid.Length > 0) boneByUuid[uuid] = Bones.Count - 1;
        return Bones.Count - 1;
    }

    List<Vector2> ReadTextures(JsonElement root, string folder, float resW, float resH)
    {
        var sizes = new List<Vector2>();
        if (!root.TryGetProperty("textures", out var textures)) return sizes;
        foreach (var t in textures.EnumerateArray())
        {
            byte[]? png = null;
            var source = Str(t, "source", "");
            int comma = source.IndexOf(',');
            if (source.StartsWith("data:") && comma > 0) png = Convert.FromBase64String(source[(comma + 1)..]);
            else
            {
                foreach (var key in new[] { "relative_path", "path" })
                {
                    var p = Str(t, key, "");
                    if (p.Length == 0) continue;
                    var full = Path.IsPathRooted(p) ? p : Path.Combine(folder, p);
                    if (File.Exists(full)) { png = File.ReadAllBytes(full); break; }
                }
            }
            // UV coordinates are in the texture's UV size (newer files) or the project's resolution.
            sizes.Add(new Vector2(Num(t, "uv_width", resW), Num(t, "uv_height", resH)));
            if (png == null) { Warnings.Add($"texture {Str(t, "name", "?")} has no picture (not embedded and not found next to the model)"); Textures.Add(Png.Solid(255, 0, 255)); continue; }
            // An animated texture: frames stacked top to bottom, each as tall as the texture's UV size says.
            var (width, height) = Png.Size(png);
            var uv = sizes[^1];
            int frameHeight = uv.X > 0 ? (int)MathF.Round(width * uv.Y / uv.X) : height;
            int frameCount = frameHeight > 0 && height % frameHeight == 0 ? height / frameHeight : 1;
            // Blockbench's render mode "emissive" glows; otherwise clear pixels make holes or see-through parts.
            var look = Str(t, "render_mode", "default") == "emissive" ? TextureLook.Glowing : LookOf(png);
            if (look != TextureLook.Lit) Looks[Textures.Count] = look;
            if (frameCount < 2) { Textures.Add(Png.UpscaleNearest(png, 256, 2048)); continue; }
            var frames = Enumerable.Range(0, frameCount).Select(f => Png.UpscaleNearest(Png.Rows(png, f * frameHeight, frameHeight), 256, 2048)).ToList();
            var order = FrameOrder(t, frameCount);
            Flipbooks[Textures.Count] = (order.Select(f => frames[f]).ToList(), Math.Max(1, Num(t, "frame_time", 1)) / 20f);
            Textures.Add(frames[order[0]]);
        }
        return sizes;
    }

    /// <summary>The order Blockbench plays an animated texture's frames in.</summary>
    static List<int> FrameOrder(JsonElement t, int count)
    {
        var all = Enumerable.Range(0, count).ToList();
        switch (Str(t, "frame_order_type", "loop"))
        {
            case "backwards": all.Reverse(); return all;
            case "back_and_forth": return all.Concat(Enumerable.Range(1, Math.Max(0, count - 2)).Reverse()).ToList();
            case "custom":
                var custom = Str(t, "frame_order", "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => int.TryParse(x, out var i) ? i : -1).Where(i => i >= 0 && i < count).ToList();
                return custom.Count > 0 ? custom : all;
            default: return all;
        }
    }

    // ---------------------------------------------------------------- geometry

    static readonly string[] FaceNames = { "north", "east", "south", "west", "up", "down" };

    void AddElement(JsonElement e, int bone, List<Vector2> textureSizes)
    {
        if (e.TryGetProperty("visibility", out var vis) && vis.ValueKind == JsonValueKind.False) return;
        var type = Str(e, "type", "cube");
        var origin = Vec(e, "origin");
        var rotation = Euler(Vec(e, "rotation"));
        if (type == "mesh") { AddMesh(e, bone, origin, rotation, textureSizes); return; }
        if (type is "locator" or "null_object")
        {
            var at = e.TryGetProperty("position", out _) ? Vec(e, "position") : origin;
            Locators.Add(new ModelLocator(Str(e, "name", type), bone, ToUnreal(at - pivots[bone]), ToUnreal(Euler(Vec(e, "rotation")))));
            return;
        }
        if (type != "cube") return;   // text, splines...

        float inflate = Num(e, "inflate", 0);
        var from = Vec(e, "from") - new Vector3(inflate);
        var to = Vec(e, "to") + new Vector3(inflate);
        var size = Vec(e, "to") - Vec(e, "from");
        AddBox(bone, from, to, origin, rotation);
        if (inCollisionGroup) return;   // collision only: not drawn
        bool boxUv = e.TryGetProperty("box_uv", out var bu) && bu.ValueKind == JsonValueKind.True;
        if (!e.TryGetProperty("faces", out var faces)) return;
        foreach (var faceName in FaceNames)
        {
            if (!faces.TryGetProperty(faceName, out var face)) continue;
            if (!face.TryGetProperty("texture", out var tex) || tex.ValueKind == JsonValueKind.Null) continue;   // a face without a texture isn't drawn
            int texture = tex.ValueKind == JsonValueKind.Number ? tex.GetInt32() : 0;
            if (texture < 0 || texture >= Textures.Count) continue;
            float[] uv = face.TryGetProperty("uv", out var uvEl) ? uvEl.EnumerateArray().Select(x => x.GetSingle()).ToArray() : BoxUv(e, faceName, size);
            if (uv.Length < 4) continue;
            if (boxUv && !face.TryGetProperty("uv", out _)) uv = BoxUv(e, faceName, size);
            int uvRotation = face.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : 0;
            var corners = Corners(faceName, from, to);
            for (int i = 0; i < 4; i++) corners[i] = Rotate(corners[i], origin, rotation);
            var ts = textureSizes[texture];
            var uvs = new Vector2[]
            {
                new(uv[0] / ts.X, uv[1] / ts.Y), new(uv[2] / ts.X, uv[1] / ts.Y),
                new(uv[2] / ts.X, uv[3] / ts.Y), new(uv[0] / ts.X, uv[3] / ts.Y),
            };
            // Face rotation turns the picture clockwise on the face.
            int steps = ((uvRotation / 90) % 4 + 4) % 4;
            var turned = new Vector2[4];
            for (int i = 0; i < 4; i++) turned[i] = uvs[(i + 4 - steps) % 4];
            AddQuad(bone, texture, corners, turned);
        }
    }

    /// <summary>
    /// Corners of a cube face as seen from outside: top-left, top-right, bottom-right, bottom-left (Minecraft's face
    /// orientation, which Blockbench uses for UVs).
    /// </summary>
    static Vector3[] Corners(string face, Vector3 f, Vector3 t) => face switch
    {
        "north" => new Vector3[] { new(t.X, t.Y, f.Z), new(f.X, t.Y, f.Z), new(f.X, f.Y, f.Z), new(t.X, f.Y, f.Z) },
        "south" => new Vector3[] { new(f.X, t.Y, t.Z), new(t.X, t.Y, t.Z), new(t.X, f.Y, t.Z), new(f.X, f.Y, t.Z) },
        "east" => new Vector3[] { new(t.X, t.Y, t.Z), new(t.X, t.Y, f.Z), new(t.X, f.Y, f.Z), new(t.X, f.Y, t.Z) },
        "west" => new Vector3[] { new(f.X, t.Y, f.Z), new(f.X, t.Y, t.Z), new(f.X, f.Y, t.Z), new(f.X, f.Y, f.Z) },
        "up" => new Vector3[] { new(f.X, t.Y, f.Z), new(t.X, t.Y, f.Z), new(t.X, t.Y, t.Z), new(f.X, t.Y, t.Z) },
        _ => new Vector3[] { new(f.X, f.Y, t.Z), new(t.X, f.Y, t.Z), new(t.X, f.Y, f.Z), new(f.X, f.Y, f.Z) },
    };

    /// <summary>Box UV (Minecraft's unwrapped-box layout from the cube's uv_offset), for cubes saved without per-face UVs.</summary>
    static float[] BoxUv(JsonElement e, string face, Vector3 size)
    {
        float u = 0, v = 0;
        if (e.TryGetProperty("uv_offset", out var off) && off.GetArrayLength() >= 2) { u = off[0].GetSingle(); v = off[1].GetSingle(); }
        float w = MathF.Floor(size.X), h = MathF.Floor(size.Y), d = MathF.Floor(size.Z);
        bool mirror = e.TryGetProperty("mirror_uv", out var m) && m.ValueKind == JsonValueKind.True;
        float[] r = face switch
        {
            "up" => new[] { u + d, v, u + d + w, v + d },
            "down" => new[] { u + d + w, v + d, u + d + 2 * w, v },
            "east" => new[] { u, v + d, u + d, v + d + h },
            "north" => new[] { u + d, v + d, u + d + w, v + d + h },
            "west" => new[] { u + d + w, v + d, u + 2 * d + w, v + d + h },
            _ => new[] { u + 2 * d + w, v + d, u + 2 * d + 2 * w, v + d + h },
        };
        if (mirror) (r[0], r[2]) = (r[2], r[0]);
        return r;
    }

    void AddMesh(JsonElement e, int bone, Vector3 origin, Matrix4x4 rotation, List<Vector2> textureSizes)
    {
        if (!e.TryGetProperty("vertices", out var verts) || !e.TryGetProperty("faces", out var faces)) return;
        var positions = new Dictionary<string, Vector3>();
        foreach (var v in verts.EnumerateObject())
        {
            var a = v.Value.EnumerateArray().Select(x => x.GetSingle()).ToArray();
            positions[v.Name] = Rotate(new Vector3(a[0], a[1], a[2]) + origin, origin, rotation);
        }
        if (positions.Count > 0)
            AddBox(bone, positions.Values.Aggregate(Vector3.Min), positions.Values.Aggregate(Vector3.Max), Vector3.Zero, Matrix4x4.Identity);
        if (inCollisionGroup) return;
        foreach (var f in faces.EnumerateObject())
        {
            var face = f.Value;
            if (!face.TryGetProperty("texture", out var tex) || tex.ValueKind != JsonValueKind.Number) continue;
            int texture = tex.GetInt32();
            if (texture < 0 || texture >= Textures.Count || !face.TryGetProperty("vertices", out var fv)) continue;
            var keys = fv.EnumerateArray().Select(x => x.GetString()!).Where(positions.ContainsKey).ToList();
            if (keys.Count < 3) continue;
            var ts = textureSizes[texture];
            var uvMap = face.TryGetProperty("uv", out var uvEl) ? uvEl : default;
            Vector2 Uv(string k)
            {
                if (uvMap.ValueKind == JsonValueKind.Object && uvMap.TryGetProperty(k, out var p)) return new Vector2(p[0].GetSingle() / ts.X, p[1].GetSingle() / ts.Y);
                return Vector2.Zero;
            }
            if (keys.Count == 4) keys = SortAround(keys, positions);
            // Blockbench mesh faces go counter-clockwise seen from outside (three.js); AddPolygon takes them clockwise.
            keys.Reverse();
            var corners = keys.Select(k => positions[k]).ToArray();
            var uvs = keys.Select(Uv).ToArray();
            if (corners.Length == 3) AddPolygon(bone, texture, corners, uvs);
            else AddPolygon(bone, texture, corners.Take(4).ToArray(), uvs.Take(4).ToArray());
        }
    }

    /// <summary>Blockbench doesn't store a quad's vertices in order around it: sort them by angle in the face's plane.</summary>
    static List<string> SortAround(List<string> keys, Dictionary<string, Vector3> positions)
    {
        var p = keys.Select(k => positions[k]).ToArray();
        var center = (p[0] + p[1] + p[2] + p[3]) / 4;
        var normal = Vector3.Normalize(Vector3.Cross(p[1] - p[0], p[2] - p[0]));
        var axis = Vector3.Normalize(p[0] - center);
        var other = Vector3.Cross(normal, axis);
        return keys.OrderBy(k => MathF.Atan2(Vector3.Dot(positions[k] - center, other), Vector3.Dot(positions[k] - center, axis))).ToList();
    }

    void AddQuad(int bone, int texture, Vector3[] corners, Vector2[] uvs) => AddPolygon(bone, texture, corners, uvs);

    /// <summary>A face (3 or 4 corners in order around it, as seen from outside), in the bone's space.</summary>
    void AddPolygon(int bone, int texture, Vector3[] corners, Vector2[] uvs)
    {
        var part = Part(bone, texture);
        var local = corners.Select(c => ToUnreal(c - pivots[bone])).ToArray();
        // Outward normal. In Blockbench (right-handed) (c2 - c0) x (c1 - c0) points out for corners going clockwise seen
        // from outside; the axis change to Unreal is a mirror (determinant -1), which flips cross products, so the
        // operands swap here.
        var normal = Vector3.Normalize(Vector3.Cross(local[1] - local[0], local[2] - local[0]));
        if (float.IsNaN(normal.X)) return;
        int first = part.Vertices.Count;
        for (int i = 0; i < local.Length; i++)
        {
            part.Vertices.Add(local[i]);
            part.Normals.Add(normal);
            part.Uvs.Add(uvs[i]);
        }
        // One side only: the game draws a triangle (a, b, c) from the side where (b - a) x (c - a) points away from
        // the viewer, so it winds against the outward normal (as in the engine's own Plane mesh).
        for (int i = 1; i + 1 < local.Length; i++)
        {
            part.Triangles.Add(first); part.Triangles.Add(first + i + 1); part.Triangles.Add(first + i);
        }
    }

    // ---------------------------------------------------------------- animations

    void ReadAnimation(JsonElement a)
    {
        var anim = new ModelAnimation
        {
            Name = Str(a, "name", "animation"),
            Length = Num(a, "length", 0),
            Loop = Str(a, "loop", "once") switch { "loop" => 1, "hold" => 2, _ => 0 },
        };
        // Channels per bone: keyframes of rotation (degrees, added to the rest rotation), position (units) and scale.
        var channels = new Dictionary<(int Bone, string Channel), List<Key>>();
        if (a.TryGetProperty("animators", out var animators))
            foreach (var pair in animators.EnumerateObject())
            {
                if (pair.Name == "effects" || Str(pair.Value, "type", "") == "effects") { ReadEffects(pair.Value, anim); continue; }
                if (!boneByUuid.TryGetValue(pair.Name, out var bone))
                {
                    // Older files key animators by bone name.
                    var byName = Bones.FindIndex(b => b.Name == Str(pair.Value, "name", ""));
                    if (byName < 0) continue;
                    bone = byName;
                }
                if (!pair.Value.TryGetProperty("keyframes", out var keyframes)) continue;
                foreach (var k in keyframes.EnumerateArray())
                {
                    var channel = Str(k, "channel", "");
                    if (channel is not ("rotation" or "position" or "scale")) continue;
                    if (!channels.TryGetValue((bone, channel), out var list)) channels[(bone, channel)] = list = new();
                    list.Add(ReadKey(k, anim.Name));
                }
            }
        foreach (var list in channels.Values) list.Sort((x, y) => x.Time.CompareTo(y.Time));
        if (anim.Length <= 0) anim.Length = channels.Values.SelectMany(l => l).Select(k => k.Time).DefaultIfEmpty(0).Max();

        int frames = Math.Max(1, (int)MathF.Ceiling(anim.Length * FramesPerSecond) + 1);
        for (int f = 0; f < frames; f++)
        {
            float time = Math.Min(anim.Length, f / (float)FramesPerSecond);
            for (int bone = 0; bone < Bones.Count; bone++)
            {
                var rot = channels.TryGetValue((bone, "rotation"), out var rk) ? Sample(rk, time) : Vector3.Zero;
                var pos = channels.TryGetValue((bone, "position"), out var pk) ? Sample(pk, time) : Vector3.Zero;
                var scl = channels.TryGetValue((bone, "scale"), out var sk) ? Sample(sk, time) : Vector3.One;
                anim.Frames.Add((LocalLocation(bone, pos), ToUnreal(Euler(restEuler[bone] + rot)), new Vector3(scl.Z, scl.X, scl.Y)));
            }
        }
        Animations.Add(anim);
    }

    /// <summary>The effects channel: sound keyframes play the mod's sound (or the game's) of that name, timeline keyframes are markers.</summary>
    static void ReadEffects(JsonElement animator, ModelAnimation anim)
    {
        if (!animator.TryGetProperty("keyframes", out var keyframes)) return;
        foreach (var k in keyframes.EnumerateArray())
        {
            var channel = Str(k, "channel", "");
            float time = Num(k, "time", 0);
            if (!k.TryGetProperty("data_points", out var points)) continue;
            foreach (var point in points.EnumerateArray())
            {
                if (channel == "sound")
                {
                    var file = Str(point, "file", "");
                    var name = file.Length > 0 ? Path.GetFileNameWithoutExtension(file) : Str(point, "effect", "");
                    if (name.Length > 0) anim.Events.Add((time, 0, name));
                }
                else if (channel == "timeline")
                {
                    var script = Str(point, "script", "").Trim();
                    if (script.Length > 0) anim.Events.Add((time, 1, script));
                }
            }
        }
        anim.Events.Sort((x, y) => x.Time.CompareTo(y.Time));
    }

    sealed record Key(float Time, Vector3 Before, Vector3 After, string Interpolation);

    Key ReadKey(JsonElement k, string animation)
    {
        var points = k.TryGetProperty("data_points", out var dp) ? dp.EnumerateArray().ToList() : new List<JsonElement>();
        Vector3 Point(JsonElement p) => new(Expr(p, "x", animation), Expr(p, "y", animation), Expr(p, "z", animation));
        var before = points.Count > 0 ? Point(points[0]) : Vector3.Zero;
        var after = points.Count > 1 ? Point(points[^1]) : before;
        return new Key(Num(k, "time", 0), before, after, Str(k, "interpolation", "linear"));
    }

    /// <summary>A keyframe value: a number (Molang expressions aren't evaluated: they count as 0, with a warning).</summary>
    float Expr(JsonElement p, string axis, string animation)
    {
        if (!p.TryGetProperty(axis, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return v.GetSingle();
        var text = v.GetString() ?? "";
        if (text.Trim().Length == 0) return 0;
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return n;
        Warnings.Add($"animation {animation}: the keyframe value \"{text}\" is a Molang expression, which isn't supported; it counts as 0");
        return 0;
    }

    static Vector3 Sample(List<Key> keys, float time)
    {
        if (time <= keys[0].Time) return keys[0].Before;
        var last = keys[^1];
        if (time >= last.Time) return last.After;
        int i = 0;
        while (keys[i + 1].Time < time) i++;
        var a = keys[i];
        var b = keys[i + 1];
        float span = b.Time - a.Time;
        float alpha = span <= 0 ? 1 : (time - a.Time) / span;
        if (a.Interpolation == "step") return a.After;
        if (a.Interpolation == "catmullrom" || b.Interpolation == "catmullrom")
        {
            var p0 = i > 0 ? keys[i - 1].After : a.After;
            var p3 = i + 2 < keys.Count ? keys[i + 2].Before : b.Before;
            return CatmullRom(p0, a.After, b.Before, p3, alpha);
        }
        return Vector3.Lerp(a.After, b.Before, alpha);
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3);
    }

    // ---------------------------------------------------------------- spaces

    /// <summary>A bone's place in its parent bone's space (Unreal cm), moved by an animation offset (Blockbench units).</summary>
    Vector3 LocalLocation(int bone, Vector3 offset)
    {
        var parentPivot = Bones[bone].Parent >= 0 ? pivots[Bones[bone].Parent] : Vector3.Zero;
        return ToUnreal(pivots[bone] - parentPivot + offset);
    }

    /// <summary>A Blockbench position or direction in Unreal space: front (-Z) to +X, right (+X) to +Y, up (+Y) to +Z.</summary>
    Vector3 ToUnreal(Vector3 v) => new Vector3(-v.Z, v.X, v.Y) * scale;

    /// <summary>A Blockbench rotation as an Unreal rotation: the same turn, seen through the axis change (M R Mᵀ).</summary>
    static Quaternion ToUnreal(Matrix4x4 r)
    {
        // Column-vector form: v' = R v. M maps Blockbench (x, y, z) to Unreal (-z, x, y).
        float[,] R = { { r.M11, r.M21, r.M31 }, { r.M12, r.M22, r.M32 }, { r.M13, r.M23, r.M33 } };
        float[,] M = { { 0, 0, -1 }, { 1, 0, 0 }, { 0, 1, 0 } };
        var u = new float[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                float s = 0;
                for (int k = 0; k < 3; k++)
                    for (int l = 0; l < 3; l++) s += M[i, k] * R[k, l] * M[j, l];
                u[i, j] = s;
            }
        return FromColumnMatrix(u);
    }

    /// <summary>The quaternion of a rotation matrix (column-vector form): the standard conversion, as Unreal's FQuat uses.</summary>
    static Quaternion FromColumnMatrix(float[,] m)
    {
        float trace = m[0, 0] + m[1, 1] + m[2, 2];
        Quaternion q;
        if (trace > 0)
        {
            float s = MathF.Sqrt(trace + 1) * 2;
            q = new Quaternion((m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s, 0.25f * s);
        }
        else if (m[0, 0] > m[1, 1] && m[0, 0] > m[2, 2])
        {
            float s = MathF.Sqrt(1 + m[0, 0] - m[1, 1] - m[2, 2]) * 2;
            q = new Quaternion(0.25f * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s, (m[2, 1] - m[1, 2]) / s);
        }
        else if (m[1, 1] > m[2, 2])
        {
            float s = MathF.Sqrt(1 + m[1, 1] - m[0, 0] - m[2, 2]) * 2;
            q = new Quaternion((m[0, 1] + m[1, 0]) / s, 0.25f * s, (m[1, 2] + m[2, 1]) / s, (m[0, 2] - m[2, 0]) / s);
        }
        else
        {
            float s = MathF.Sqrt(1 + m[2, 2] - m[0, 0] - m[1, 1]) * 2;
            q = new Quaternion((m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25f * s, (m[1, 0] - m[0, 1]) / s);
        }
        return Quaternion.Normalize(q);
    }

    /// <summary>Blockbench's Euler rotation (degrees, order ZYX: X applied first) as a matrix (System.Numerics row-vector form).</summary>
    static Matrix4x4 Euler(Vector3 degrees)
    {
        const float d = MathF.PI / 180;
        return Matrix4x4.CreateRotationX(degrees.X * d) * Matrix4x4.CreateRotationY(degrees.Y * d) * Matrix4x4.CreateRotationZ(degrees.Z * d);
    }

    static Vector3 Rotate(Vector3 p, Vector3 origin, Matrix4x4 rotation) => Vector3.Transform(p - origin, rotation) + origin;

    // ---------------------------------------------------------------- JSON helpers

    static string Str(JsonElement e, string name, string fallback) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;

    static float Num(JsonElement e, string name, float fallback)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number) return v.GetSingle();
        return v.ValueKind == JsonValueKind.String && float.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : fallback;
    }

    static Vector3 Vec(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() < 3) return Vector3.Zero;
        return new Vector3(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    }
}
