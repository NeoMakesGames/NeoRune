using System.Numerics;
using NeoRune.Packaging;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.UnrealTypes;
using Xunit;

namespace NeoRune.Tests;

public class ModelTests
{
    static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    static string Hat => Path.Combine(Root, "tests", "NeoRune.Tests", "Data", "tophat.bbmodel");

    [Fact]
    public void TopHatConverts()
    {
        var model = BlockbenchModel.Load(Hat);
        Assert.Empty(model.Warnings);
        Assert.Equal(new[] { "root", "hat" }, model.Bones.Select(b => b.Name));
        Assert.Equal(new[] { -1, 0 }, model.Bones.Select(b => b.Parent));

        var part = Assert.Single(model.Parts);
        Assert.Equal(1, part.Bone);
        // 3 cubes x 6 faces, one side each.
        Assert.Equal(3 * 6 * 4, part.Vertices.Count);
        Assert.Equal(3 * 6 * 6, part.Triangles.Count);
        Assert.Equal(part.Vertices.Count, part.Normals.Count);
        Assert.Equal(part.Vertices.Count, part.Uvs.Count);

        // Sizes in Unreal cm (16 units = 100 cm): the brim is 12 units wide, the crown's top 10 units up, Z is up.
        Assert.Equal(-37.5f, part.Vertices.Min(v => v.X), 3);
        Assert.Equal(37.5f, part.Vertices.Max(v => v.Y), 3);
        Assert.Equal(62.5f, part.Vertices.Max(v => v.Z), 3);
        Assert.Equal(0f, part.Vertices.Min(v => v.Z), 3);
        // The band is inflated by 0.25 units: it sticks out of the crown.
        Assert.Contains(part.Vertices, v => MathF.Abs(MathF.Abs(v.X) - 4.25f * 6.25f) < 0.01f);

        // Blockbench's front (north, -Z) faces Unreal's +X.
        int frontFaces = 0;
        for (int i = 0; i < part.Vertices.Count; i++)
            if (part.Normals[i].X > 0.99f && part.Vertices[i].X > 24f) frontFaces++;
        Assert.True(frontFaces >= 4, "the north faces point to +X");

        // The crown's top faces up, the brim's underside down, and every triangle is drawn from its normal's side.
        Assert.Contains(part.Vertices.Select((v, i) => (v, i)), x => x.v.Z > 62f && part.Normals[x.i].Z > 0.99f);
        Assert.All(part.Vertices.Select((v, i) => (v, i)).Where(x => MathF.Abs(part.Normals[x.i].Z) > 0.99f && x.v.Z < 0.01f), x => Assert.True(part.Normals[x.i].Z < 0));
        AssertFacesOut(part);

        Assert.Equal(new[] { "idle", "tip" }, model.Animations.Select(a => a.Name));
        var idle = model.Animations[0];
        Assert.Equal(1, idle.Loop);
        Assert.Equal((2 * BlockbenchModel.FramesPerSecond + 1) * 2, idle.Frames.Count);
        // Halfway through the bob the hat is 0.5 units (3.125 cm) up.
        var mid = idle.Frames[BlockbenchModel.FramesPerSecond * 2 + 1];
        Assert.Equal(3.125f, mid.Location.Z, 2);
        // The tip leans the hat by about 30 degrees (catmull-rom between the two -30 keys overshoots a little, as in
        // Blockbench), then back to upright.
        var tip = model.Animations[1];
        static float Angle(Quaternion q) => 2 * MathF.Acos(MathF.Min(1, MathF.Abs(q.W))) * 180 / MathF.PI;
        var leans = Enumerable.Range(0, tip.Frames.Count / 2).Select(f => Angle(tip.Frames[f * 2 + 1].Rotation)).ToList();
        Assert.InRange(leans.Max(), 29f, 35f);
        Assert.InRange(leans[^1], 0f, 0.5f);
        // It leans about Unreal's Y axis (Blockbench's X axis is its right, which becomes Unreal's Y).
        var deepest = tip.Frames[leans.IndexOf(leans.Max()) * 2 + 1].Rotation;
        Assert.True(MathF.Abs(deepest.Y) > MathF.Abs(deepest.X) && MathF.Abs(deepest.Y) > MathF.Abs(deepest.Z), "turns about Y");

        // An opaque texture: drawn lit.
        Assert.Empty(model.Looks);
        var texture = Assert.Single(model.Textures);
        Assert.Equal(256, ReadPngWidth(texture));
    }

    static int ReadPngWidth(byte[] png) => png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19];

    // The game draws a triangle (a, b, c) from the side where (b - a) x (c - a) points away (the engine's Plane mesh
    // winds that way around its +Z normal), so each must wind against its outward normal.
    static void AssertFacesOut(ModelPart part)
    {
        for (int t = 0; t < part.Triangles.Count; t += 3)
        {
            var a = part.Vertices[part.Triangles[t]];
            var b = part.Vertices[part.Triangles[t + 1]];
            var c = part.Vertices[part.Triangles[t + 2]];
            var n = part.Normals[part.Triangles[t]];
            Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), n) < 0, $"triangle {t / 3} faces out");
        }
    }

    [Fact]
    public void CubesBecomeCollisionBoxes()
    {
        var model = BlockbenchModel.Load(Hat);
        Assert.Equal(3, model.Boxes.Count);
        Assert.All(model.Boxes, b => Assert.Equal(1, b.Bone));
        // The brim: 12 x 1 x 12 units, its middle half a unit up.
        var brim = model.Boxes[0];
        Assert.Equal(new Vector3(37.5f, 37.5f, 3.125f), brim.Extent);
        Assert.Equal(new Vector3(0, 0, 3.125f), brim.Center);
        // The band is inflated by 0.25 units on each side.
        Assert.Equal(4.25f * 6.25f, model.Boxes[2].Extent.X, 3);
    }

    [Fact]
    public void CollisionGroupIsOnlyCollision()
    {
        // A drawn cube, and a "collision" group with one cube turned 90 degrees about Blockbench's Y (up) axis.
        var json = """
        {
          "resolution": { "width": 16, "height": 16 },
          "textures": [ { "name": "t", "source": "" } ],
          "elements": [
            { "type": "cube", "uuid": "a", "from": [0, 0, 0], "to": [16, 16, 16], "origin": [0, 0, 0],
              "faces": { "north": { "uv": [0, 0, 16, 16], "texture": 0 }, "up": { "uv": [0, 0, 16, 16], "texture": 0 } } },
            { "type": "cube", "uuid": "b", "from": [-8, 0, -2], "to": [8, 4, 2], "origin": [0, 0, 0], "rotation": [0, 90, 0],
              "faces": { "north": { "uv": [0, 0, 16, 16], "texture": 0 } } }
          ],
          "outliner": [ "a", { "name": "Collision", "origin": [0, 0, 0], "uuid": "g", "children": [ "b" ] } ]
        }
        """;
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "wall.bbmodel");
        File.WriteAllText(path, json);
        var model = BlockbenchModel.Load(path);

        // Only cube "a" is drawn (2 faces), only cube "b" collides.
        var part = Assert.Single(model.Parts);
        Assert.Equal(2 * 4, part.Vertices.Count);
        var box = Assert.Single(model.Boxes);
        Assert.Equal("Collision", model.Bones[box.Bone].Name);
        Assert.Equal(new Vector3(12.5f, 50f, 12.5f), box.Extent);   // Blockbench (16, 4, 4) -> Unreal (z, x, y) halves
        Assert.Equal(new Vector3(0, 0, 12.5f), box.Center);
        // 90 degrees about the up axis.
        Assert.Equal(90f, 2 * MathF.Acos(MathF.Abs(box.Rotation.W)) * 180 / MathF.PI, 1);
        Assert.Equal(1f, MathF.Abs(box.Rotation.Z) / MathF.Sin(MathF.PI / 4), 2);
    }

    [Fact]
    public void LayoutsParse()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "camp.json");
        File.WriteAllText(path, """
        {
          // comments and trailing commas are fine
          "level": "Overworld",
          "props": [
            { "model": "crate", "at": [1200, -340, 80], "yaw": 45, "scale": 1.5 },
            { "model": "lamp", "at": [1, 2, 3], "level": "*", "scale": [1, 2, 3], "solid": false, "pitch": 10, "roll": 20 },
          ]
        }
        """);
        var props = LayoutFile.Load(path);
        Assert.Equal(2, props.Count);
        Assert.Equal(new LayoutProp("Overworld", "crate", new Vector3(1200, -340, 80), new Vector3(0, 45, 0), new Vector3(1.5f), true), props[0]);
        Assert.Equal(new LayoutProp("*", "lamp", new Vector3(1, 2, 3), new Vector3(10, 0, 20), new Vector3(1, 2, 3), false), props[1]);

        File.WriteAllText(path, """{ "level": "Overworld", "props": [ { "model": "crate", "at": [1, 2] } ] }""");
        var e = Assert.Throws<InvalidDataException>(() => LayoutFile.Load(path));
        Assert.Contains("prop 1 (crate)", e.Message);

        var data = new[] { new NeoRune.Assets.ModelAssetPlacement("Overworld", "crate", Vector3.One, Vector3.Zero, Vector3.One, true) };
        var written = NeoRune.Assets.ModelAsset.WriteLayouts(dir, "/Game/Mods/HatMod", "/Game/Mods/HatMod/Layouts/Layouts", data);
        var asset = new UAsset(written, EngineVersion.VER_UE5_6);
        var main = (NormalExport)asset.Exports[0];
        Assert.Equal("LayoutData_C", asset.Imports[-main.ClassIndex.Index - 1].ObjectName.ToString());
        Assert.Empty(main.Extras);
        Assert.Single(((ArrayPropertyData)main.Data.First(d => d.Name.ToString() == "Models")).Value);
    }

    [Fact]
    public void LocatorsEffectsAndAnimatedTextures()
    {
        // A 16 x 64 picture: 4 frames of 16 x 16, a different colour each.
        var rgba = new byte[16 * 64 * 4];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 16; x++) { int i = (y * 16 + x) * 4; rgba[i] = (byte)(y / 16 * 60); rgba[i + 3] = 255; }
        var png = Convert.ToBase64String(Png.Encode(rgba, 16, 64));
        var json = $$"""
        {
          "resolution": { "width": 16, "height": 16 },
          "textures": [ { "name": "fire", "source": "data:image/png;base64,{{png}}", "uv_width": 16, "uv_height": 16, "frame_time": 2, "frame_order_type": "back_and_forth" } ],
          "elements": [
            { "type": "cube", "uuid": "a", "from": [0, 0, 0], "to": [16, 16, 16], "origin": [0, 0, 0], "faces": { "north": { "uv": [0, 0, 16, 16], "texture": 0 } } },
            { "type": "locator", "uuid": "l", "name": "hand", "position": [0, 16, 0], "rotation": [0, 90, 0] }
          ],
          "outliner": [ { "name": "body", "origin": [0, 8, 0], "uuid": "g", "children": [ "a", "l" ] } ],
          "animations": [ {
            "name": "swing", "loop": "once", "length": 1,
            "animators": { "effects": { "name": "Effects", "type": "effects", "keyframes": [
              { "channel": "timeline", "time": 0.5, "data_points": [ { "script": "hit" } ] },
              { "channel": "sound", "time": 0.25, "data_points": [ { "effect": "whoosh", "file": "sounds/whoosh.ogg" } ] }
            ] } }
          } ]
        }
        """;
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "torch.bbmodel");
        File.WriteAllText(path, json);
        var model = BlockbenchModel.Load(path);

        Assert.Empty(model.Warnings);
        var hand = Assert.Single(model.Locators);
        Assert.Equal("hand", hand.Name);
        Assert.Equal(1, hand.Bone);
        Assert.Equal(new Vector3(0, 0, 50), hand.Location);   // 8 units above the group's pivot
        // 4 frames played 0 1 2 3 2 1, 2 ticks (0.1 s) each; the texture itself is frame 0.
        var (frames, seconds) = model.Flipbooks[0];
        Assert.Equal(6, frames.Count);
        Assert.Equal(0.1f, seconds, 3);
        Assert.Equal(frames[0], model.Textures[0]);
        Assert.Equal(frames[1], frames[5]);
        Assert.Equal(256, ReadPngWidth(frames[0]));   // each frame upscaled on its own
        var swing = Assert.Single(model.Animations);
        Assert.Equal(new[] { (0.25f, 0, "whoosh"), (0.5f, 1, "hit") }, swing.Events);
    }

    [Fact]
    public void TransparencyPicksTheLook()
    {
        static byte[] Picture(params byte[] alphas)
        {
            var rgba = new byte[alphas.Length * 4];
            for (int i = 0; i < alphas.Length; i++) rgba[i * 4 + 3] = alphas[i];
            return Png.Encode(rgba, alphas.Length, 1);
        }
        Assert.Equal(0, Png.Transparency(Picture(255, 255)));
        Assert.Equal(1, Png.Transparency(Picture(255, 0)));
        Assert.Equal(2, Png.Transparency(Picture(255, 0, 128)));
    }

    [Fact]
    public void MeshFacesPointOut()
    {
        // A Blockbench mesh element: a square roof, its vertices out of order around it (as Blockbench stores quads) with the
        // first three counter-clockwise seen from above; and a triangle underneath, counter-clockwise seen from below.
        var json = """
        {
          "resolution": { "width": 16, "height": 16 },
          "textures": [ { "name": "t", "source": "" } ],
          "elements": [ {
            "type": "mesh", "uuid": "m", "origin": [0, 0, 0],
            "vertices": { "a": [0, 8, 0], "b": [0, 8, 8], "c": [8, 8, 8], "d": [8, 8, 0], "e": [0, 0, 0], "f": [8, 0, 0], "g": [0, 0, 8] },
            "faces": {
              "roof": { "texture": 0, "vertices": ["a", "b", "d", "c"], "uv": { "a": [0, 0], "b": [0, 16], "c": [16, 16], "d": [16, 0] } },
              "floor": { "texture": 0, "vertices": ["e", "f", "g"], "uv": { "e": [0, 0], "f": [16, 0], "g": [0, 16] } }
            }
          } ],
          "outliner": [ "m" ]
        }
        """;
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "roof.bbmodel");
        File.WriteAllText(path, json);
        var model = BlockbenchModel.Load(path);

        var part = Assert.Single(model.Parts);
        Assert.Equal(4 + 3, part.Vertices.Count);
        Assert.Equal(6 + 3, part.Triangles.Count);
        // Blockbench's up is Unreal's up: the roof faces up, the floor down.
        Assert.All(part.Vertices.Select((v, i) => (v, i)), x => Assert.Equal(x.v.Z > 1 ? 1f : -1f, part.Normals[x.i].Z, 3));
        AssertFacesOut(part);
    }

    [Fact]
    public void ModelAssetRoundTrips()
    {
        var model = BlockbenchModel.Load(Hat);
        var data = new NeoRune.Assets.ModelAssetData(
            model.Bones.Select(b => b.Name).ToList(), model.Bones.Select(b => b.Parent).ToList(),
            model.Bones.Select(b => b.Location).ToList(), model.Bones.Select(b => b.Rotation).ToList(),
            model.Parts.Select(p => new NeoRune.Assets.ModelAssetMesh(p.Bone, p.Texture, p.Vertices, p.Normals, p.Uvs, p.Triangles)).ToList(),
            model.Animations.Select(a => new NeoRune.Assets.ModelAssetAnimation(a.Name, a.Length, a.Loop, a.Frames)).ToList(),
            model.Textures.Count,
            model.Boxes.Select(b => new NeoRune.Assets.ModelAssetBox(b.Bone, b.Center, b.Extent, b.Rotation)).ToList());
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        var path = NeoRune.Assets.ModelAsset.Write(dir, "/Game/Mods/HatMod", "/Game/Mods/HatMod/Models/tophat", data);

        var asset = new UAsset(path, EngineVersion.VER_UE5_6);
        var main = (NormalExport)asset.Exports[0];
        Assert.Equal("tophat", main.ObjectName.ToString());
        Assert.Equal("ModelData_C", asset.Imports[-main.ClassIndex.Index - 1].ObjectName.ToString());
        var props = main.Data.ToDictionary(d => d.Name.ToString());
        Assert.Equal(2, ((ArrayPropertyData)props["BoneNames"]).Value.Length);
        Assert.Equal(2, ((ArrayPropertyData)props["AnimNames"]).Value.Length);
        Assert.Equal(1, ((IntPropertyData)props["TextureCount"]).Value);
        Assert.Equal(3, ((ArrayPropertyData)props["BoxExtents"]).Value.Length);
        Assert.Equal(3, ((ArrayPropertyData)props["BoxRotations"]).Value.Length);
        Assert.Equal(model.Animations.Sum(a => a.Frames.Count), ((ArrayPropertyData)props["FrameRotations"]).Value.Length);
        var meshRef = ((ObjectPropertyData)((ArrayPropertyData)props["Meshes"]).Value[0]).Value;
        var mesh = (NormalExport)asset.Exports[meshRef.Index - 1];
        Assert.Equal(main.ObjectName.ToString(), asset.Exports[mesh.OuterIndex.Index - 1].ObjectName.ToString());
        var meshProps = mesh.Data.ToDictionary(d => d.Name.ToString());
        Assert.Equal(model.Parts[0].Vertices.Count, ((ArrayPropertyData)meshProps["Vertices"]).Value.Length);
        Assert.Equal(model.Parts[0].Triangles.Count, ((ArrayPropertyData)meshProps["Triangles"]).Value.Length);
        Assert.Equal(model.Parts[0].Uvs.Count, ((ArrayPropertyData)meshProps["Uvs"]).Value.Length);
        // Nothing after the tagged properties: the game reads no trailer (4 extra bytes crashed it).
        Assert.All(asset.Exports.Cast<NormalExport>(), e => Assert.Empty(e.Extras));
    }
}
