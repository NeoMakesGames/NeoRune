using System.Numerics;
using System.Text.Json;
using NeoRune.Packaging;
using Xunit;

namespace NeoRune.Tests;

public class ModelFormatTests
{
    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Builds a glTF buffer: float and index arrays packed one after another, with views and accessors.</summary>
    sealed class Buffer
    {
        readonly MemoryStream bytes = new();
        public readonly List<object> Views = new();
        public readonly List<object> Accessors = new();

        public int Floats(string type, params float[] values)
        {
            int offset = (int)bytes.Length;
            foreach (var v in values) bytes.Write(BitConverter.GetBytes(v));
            Views.Add(new { buffer = 0, byteOffset = offset, byteLength = values.Length * 4 });
            int components = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 16 };
            Accessors.Add(new { bufferView = Views.Count - 1, componentType = 5126, count = values.Length / components, type });
            return Accessors.Count - 1;
        }

        public int Bytes(string type, params byte[] values)
        {
            int offset = (int)bytes.Length;
            bytes.Write(values);
            while (bytes.Length % 4 != 0) bytes.WriteByte(0);
            Views.Add(new { buffer = 0, byteOffset = offset, byteLength = values.Length });
            int components = type == "VEC4" ? 4 : 1;
            Accessors.Add(new { bufferView = Views.Count - 1, componentType = 5121, count = values.Length / components, type });
            return Accessors.Count - 1;
        }

        public int Shorts(params ushort[] values)
        {
            int offset = (int)bytes.Length;
            foreach (var v in values) bytes.Write(BitConverter.GetBytes(v));
            while (bytes.Length % 4 != 0) bytes.WriteByte(0);
            Views.Add(new { buffer = 0, byteOffset = offset, byteLength = values.Length * 2 });
            Accessors.Add(new { bufferView = Views.Count - 1, componentType = 5123, count = values.Length, type = "SCALAR" });
            return Accessors.Count - 1;
        }

        public object Json => new { byteLength = bytes.Length, uri = "data:application/octet-stream;base64," + Convert.ToBase64String(bytes.ToArray()) };
    }

    static void AssertFacesOut(ModelPart part)
    {
        for (int t = 0; t < part.Triangles.Count; t += 3)
        {
            var a = part.Vertices[part.Triangles[t]];
            var b = part.Vertices[part.Triangles[t + 1]];
            var c = part.Vertices[part.Triangles[t + 2]];
            Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), part.Normals[part.Triangles[t]]) < 0, $"triangle {t / 3} faces out");
        }
    }

    [Fact]
    public void GltfConverts()
    {
        var buf = new Buffer();
        // A triangle facing glTF's front (+Z), counter-clockwise seen from there, no normals; a collision triangle.
        int pos = buf.Floats("VEC3", 0, 0, 0, 1, 0, 0, 0, 1, 0);
        int idx = buf.Shorts(0, 1, 2);
        int box = buf.Floats("VEC3", -1, 0, -1, 1, 2, 1, 1, 0, -1);
        // A quarter turn about glTF's up axis (Y) over a second.
        float s = MathF.Sin(MathF.PI / 4), c = MathF.Cos(MathF.PI / 4);
        int times = buf.Floats("SCALAR", 0, 1);
        int turns = buf.Floats("VEC4", 0, 0, 0, 1, 0, s, 0, c);
        var gltf = new
        {
            asset = new { version = "2.0" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            nodes = new object[]
            {
                new { name = "base", translation = new[] { 0f, 1, 0 }, mesh = 0, children = new[] { 1 } },
                new { name = "Collision", mesh = 1 },
            },
            meshes = new object[]
            {
                new { primitives = new[] { new { attributes = new { POSITION = pos }, indices = idx, material = 0 } } },
                new { primitives = new[] { new { attributes = new { POSITION = box } } } },
            },
            materials = new[] { new { pbrMetallicRoughness = new { baseColorFactor = new[] { 1f, 0, 0, 1 } } } },
            animations = new[] { new { name = "spin", channels = new[] { new { sampler = 0, target = new { node = 0, path = "rotation" } } }, samplers = new[] { new { input = times, output = turns, interpolation = "LINEAR" } } } },
            buffers = new[] { buf.Json },
            bufferViews = buf.Views,
            accessors = buf.Accessors,
        };
        var path = Path.Combine(TempDir(), "thing.gltf");
        File.WriteAllText(path, JsonSerializer.Serialize(gltf));
        var model = ModelFiles.Load(path);

        Assert.Empty(model.Warnings);
        Assert.Equal(new[] { "root", "base", "Collision" }, model.Bones.Select(b => b.Name));
        // 1 m up in glTF is 100 cm up in Unreal.
        Assert.Equal(new Vector3(0, 0, 100), model.Bones[1].Location);
        var part = Assert.Single(model.Parts);
        Assert.Equal(1, part.Bone);
        // glTF +X (the model's left) is Unreal -Y; glTF up is Unreal up.
        Assert.Equal(new[] { Vector3.Zero, new Vector3(0, -100, 0), new Vector3(0, 0, 100) }, part.Vertices);
        // It faces the model's front: Unreal +X.
        Assert.All(part.Normals, n => Assert.Equal(1f, n.X, 3));
        AssertFacesOut(part);
        Assert.Single(model.Textures);

        // Collision: only the "Collision" node's bounds (2 x 2 x 2 m around its middle), on its bone.
        var collision = Assert.Single(model.Boxes);
        Assert.Equal(2, collision.Bone);
        Assert.Equal(new Vector3(100, 100, 100), collision.Extent);
        Assert.Equal(new Vector3(0, 0, 100), collision.Center);

        var spin = Assert.Single(model.Animations);
        Assert.Equal(ConvertedModel.FramesPerSecond + 1, spin.Frames.Count / model.Bones.Count);
        var end = spin.Frames[^2].Rotation;   // the last frame, bone "base"
        // A left turn seen from above: about Unreal's -Z (a positive yaw turns right).
        Assert.Equal(90f, 2 * MathF.Acos(MathF.Abs(end.W)) * 180 / MathF.PI, 1);
        Assert.True(end.Z * end.W < 0, "turns about -Z");
        Assert.Equal(new Vector3(0, 0, 100), spin.Frames[^2].Location);
    }

    [Fact]
    public void GltfSkinIsRigid()
    {
        var buf = new Buffer();
        // Two triangles, one around each joint: the lower one moved by joint 0, the upper one by joint 1 (1 m up).
        int pos = buf.Floats("VEC3", 0, 0, 0, 1, 0, 0, 0, 0.5f, 0, 0, 1, 0, 1, 1, 0, 0, 1.5f, 0);
        int nor = buf.Floats("VEC3", 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1);
        int joints = buf.Bytes("VEC4", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);
        int weights = buf.Floats("VEC4", 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);
        // Inverse bind matrices (column-major): joint 0 at the origin, joint 1 one metre up.
        int ibm = buf.Floats("MAT4", 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1,
                                     1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, -1, 0, 1);
        var gltf = new
        {
            asset = new { version = "2.0" },
            scenes = new[] { new { nodes = new[] { 0, 2 } } },
            nodes = new object[]
            {
                new { name = "hip", children = new[] { 1 } },
                new { name = "chest", translation = new[] { 0f, 1, 0 } },
                new { name = "body", mesh = 0, skin = 0 },
            },
            skins = new[] { new { joints = new[] { 0, 1 }, inverseBindMatrices = ibm } },
            meshes = new[] { new { primitives = new[] { new { attributes = new { POSITION = pos, NORMAL = nor, JOINTS_0 = joints, WEIGHTS_0 = weights } } } } },
            buffers = new[] { buf.Json },
            bufferViews = buf.Views,
            accessors = buf.Accessors,
        };
        var path = Path.Combine(TempDir(), "body.glb.gltf");
        File.WriteAllText(path, JsonSerializer.Serialize(gltf));
        var model = ModelFiles.Load(path);

        Assert.Equal(new[] { "root", "hip", "chest", "body" }, model.Bones.Select(b => b.Name));
        Assert.Equal(2, model.Parts.Count);
        var hip = model.Parts.Single(p => p.Bone == 1);
        var chest = model.Parts.Single(p => p.Bone == 2);
        // Each triangle is in its joint's space: the upper one starts at the chest joint.
        Assert.Equal(new[] { Vector3.Zero, new Vector3(0, -100, 0), new Vector3(0, 0, 50) }, hip.Vertices);
        Assert.Equal(new[] { Vector3.Zero, new Vector3(0, -100, 0), new Vector3(0, 0, 50) }, chest.Vertices);
        AssertFacesOut(hip);
        AssertFacesOut(chest);
    }

    [Fact]
    public void ObjConverts()
    {
        var dir = TempDir();
        File.WriteAllText(Path.Combine(dir, "crate.mtl"), "newmtl wood\nKd 0.6 0.4 0.2\n");
        File.WriteAllText(Path.Combine(dir, "crate.obj"), """
            # a square facing the front (+Z), counter-clockwise from there
            mtllib crate.mtl
            o crate
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
            vt 0 0
            vt 1 0
            vt 1 1
            vt 0 1
            vn 0 0 1
            usemtl wood
            f 1/1/1 2/2/1 3/3/1 4/4/1
            o collision_box
            v 0 0 -1
            v 2 0 -1
            v 2 3 -1
            f 5 6 7
            """);
        var model = ModelFiles.Load(Path.Combine(dir, "crate.obj"));

        Assert.Empty(model.Warnings);
        var part = Assert.Single(model.Parts);
        Assert.Equal(6, part.Vertices.Count);
        Assert.All(part.Normals, n => Assert.Equal(new Vector3(1, 0, 0), n));
        AssertFacesOut(part);
        // .obj's v runs up, Unreal's down.
        Assert.Equal(new Vector2(0, 1), part.Uvs[0]);
        Assert.Single(model.Textures);
        var box = Assert.Single(model.Boxes);
        Assert.Equal(new Vector3(-100, -100, 150), box.Center);
        Assert.Equal(new Vector3(0, 100, 150), box.Extent);
    }
}
