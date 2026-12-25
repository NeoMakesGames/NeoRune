using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.ProceduralMeshComponent;

namespace ModelDemo;

/// <summary>
/// A Blockbench model and the game's materials:
///   the top hat (Models/tophat.bbmodel) sits on your head and wobbles as you run, stop and jump
///   F6  tip the hat (its "tip" animation)
///   F7  idle bob on / off (its looping "idle" animation)
///   F8  a row of cubes 3 m ahead: lit black, lit red, glowing blue
///   F9  a row of solid crates (Models/crate.bbmodel) 5 m ahead: placed copies, you can't walk through them
/// </summary>
public class ModActor : AActor
{
    ModModel? hat;
    KeyListener? tipKey, bobKey, cubesKey, cratesKey;
    bool bobbing;

    protected override void ReceiveBeginPlay()
    {
        tipKey = Input.OnKey(this, "F6"); if (tipKey != null) tipKey.Pressed += Tip;
        bobKey = Input.OnKey(this, "F7"); if (bobKey != null) bobKey.Pressed += ToggleBob;
        cubesKey = Input.OnKey(this, "F8"); if (cubesKey != null) cubesKey.Pressed += Cubes;
        cratesKey = Input.OnKey(this, "F9"); if (cratesKey != null) cratesKey.Pressed += Crates;
        // The hero is spawned a moment after the level starts.
        Timer.Start(this, nameof(PutOnHat), 2f, false);
    }

    void PutOnHat()
    {
        var pawn = World.Player(this) as ACharacter;
        if (pawn == null || pawn.Mesh == null) return;
        hat = Models.Spawn(this, "tophat", pawn.K2_GetActorLocation());
        if (hat == null) return;
        hat.AttachTo(pawn.Mesh, "J_Head_Socket", new FVector { Z = 20 });   // 20 cm above the hero's head socket
        hat.Wobble(1);
    }

    void Tip()
    {
        bobbing = false;
        hat?.Play("tip", false);
    }

    void ToggleBob()
    {
        if (hat == null) return;
        bobbing = !bobbing;
        if (bobbing) hat.Play("idle", true); else hat.Stop();
    }

    void Cubes()
    {
        var pawn = World.Player(this);
        if (pawn == null) return;
        var forward = pawn.GetActorForwardVector();
        var right = pawn.GetActorRightVector();
        var start = pawn.K2_GetActorLocation();
        start.X += forward.X * 300; start.Y += forward.Y * 300; start.Z += 40;
        var materials = new List<UMaterialInterface?>
        {
            Materials.Colour(this, new FLinearColor { R = 0.02f, G = 0.02f, B = 0.02f, A = 1 }),
            Materials.Colour(this, new FLinearColor { R = 0.8f, G = 0.05f, B = 0.05f, A = 1 }),
            Materials.Glowing(this, new FLinearColor { R = 0.2f, G = 0.6f, B = 1, A = 1 }),
        };
        for (int i = 0; i < materials.Count; i++)
        {
            var at = start;
            float offset = (i - 1) * 70f;
            at.X += right.X * offset; at.Y += right.Y * offset;
            var cube = World.Spawn(this, Unreal.ClassOf<Cube>(), at) as Cube;
            cube?.Build(at, materials[i]);
        }
    }

    void Crates()
    {
        var pawn = World.Player(this) as ACharacter;
        if (pawn == null || pawn.CapsuleComponent == null) return;
        var forward = pawn.GetActorForwardVector();
        var right = pawn.GetActorRightVector();
        var feet = pawn.K2_GetActorLocation();
        feet.Z -= pawn.CapsuleComponent.GetScaledCapsuleHalfHeight();
        // Placed copies: no actor each, they share the model's meshes; true = solid.
        for (int i = -3; i <= 3; i++)
        {
            var at = feet;
            at.X += forward.X * 500 + right.X * i * 110;
            at.Y += forward.Y * 500 + right.Y * i * 110;
            Models.Place(this, "crate", at, new FRotator { Yaw = i * 15 }, 1, true);
        }
    }
}

/// <summary>A 40 cm cube built at run time with one material.</summary>
public class Cube : AActor
{
    public void Build(FVector at, UMaterialInterface? material)
    {
        var transform = new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };
        var mesh = AddComponentByClass(Unreal.ClassOf<UProceduralMeshComponent>(), false, transform, false) as UProceduralMeshComponent;
        if (mesh == null) return;
        K2_SetActorLocation(at, false, out _, true);
        var vertices = new List<FVector>();
        var triangles = new List<int>();
        var normals = new List<FVector>();
        var uvs = new List<FVector2D>();
        Face(vertices, triangles, normals, uvs, 1, 0, 0, 0, 1, 0, 0, 0, -1);
        Face(vertices, triangles, normals, uvs, -1, 0, 0, 0, -1, 0, 0, 0, -1);
        Face(vertices, triangles, normals, uvs, 0, 1, 0, -1, 0, 0, 0, 0, -1);
        Face(vertices, triangles, normals, uvs, 0, -1, 0, 1, 0, 0, 0, 0, -1);
        Face(vertices, triangles, normals, uvs, 0, 0, 1, 0, 1, 0, 1, 0, 0);
        Face(vertices, triangles, normals, uvs, 0, 0, -1, 0, 1, 0, -1, 0, 0);
        mesh.CreateMeshSection_LinearColor(0, vertices, triangles, normals, uvs, new List<FVector2D>(), new List<FVector2D>(), new List<FVector2D>(),
            new List<FLinearColor>(), new List<FProcMeshTangent>(), false, false);
        mesh.SetMaterial(0, material);
    }

    // One face: its outward normal (n) and the directions its U and V run (u, v), with u x v = -n: the game draws a
    // triangle from the side where its corners turn clockwise.
    static void Face(List<FVector> vertices, List<int> triangles, List<FVector> normals, List<FVector2D> uvs,
        float nx, float ny, float nz, float ux, float uy, float uz, float vx, float vy, float vz)
    {
        int first = vertices.Count;
        for (int corner = 0; corner < 4; corner++)
        {
            float su = corner == 1 || corner == 2 ? 1 : 0;
            float sv = corner >= 2 ? 1 : 0;
            vertices.Add(new FVector { X = 20 * nx + 20 * (2 * su - 1) * ux + 20 * (2 * sv - 1) * vx, Y = 20 * ny + 20 * (2 * su - 1) * uy + 20 * (2 * sv - 1) * vy, Z = 20 * nz + 20 * (2 * su - 1) * uz + 20 * (2 * sv - 1) * vz });
            normals.Add(new FVector { X = nx, Y = ny, Z = nz });
            uvs.Add(new FVector2D { X = su, Y = sv });
        }
        triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2); triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
    }
}
