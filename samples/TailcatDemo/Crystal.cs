using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.ProceduralMeshComponent;

namespace TailcatDemo;

// An eight-triangle crystal with a real movable mesh root, independent of the model import/cache path.
public class Crystal : AActor
{
    UProceduralMeshComponent? mesh;
    public void Build()
    {
        var identity = new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };
        mesh = AddComponentByClass(Unreal.ClassOf<UProceduralMeshComponent>(), false, identity, false) as UProceduralMeshComponent;
        if (mesh == null) { Log.Write("[star] failed to create crystal mesh"); return; }
        mesh.SetMobility(EComponentMobility.Movable);
        mesh.SetCollisionEnabled(ECollisionEnabled.NoCollision);
        var vertices = new List<FVector>(); var triangles = new List<int>();
        var normals = new List<FVector>(); var uvs = new List<FVector2D>();
        for (int side = 0; side < 4; side++)
        {
            var a = new FVector { X = side == 0 ? 12 : side == 2 ? -12 : 0, Y = side == 1 ? 12 : side == 3 ? -12 : 0 };
            int next = (side + 1) % 4;
            var b = new FVector { X = next == 0 ? 12 : next == 2 ? -12 : 0, Y = next == 1 ? 12 : next == 3 ? -12 : 0 };
            Face(vertices, triangles, normals, uvs, new FVector { Z = 22 }, a, b);
            Face(vertices, triangles, normals, uvs, new FVector { Z = -22 }, b, a);
        }
        var colours = new List<FLinearColor>();
        foreach (var vertex in vertices) colours.Add(new FLinearColor { R = 1, G = 1, B = 1, A = 1 });
        mesh.CreateMeshSection_LinearColor(0, vertices, triangles, normals, uvs, new List<FVector2D>(), new List<FVector2D>(), new List<FVector2D>(), colours, new List<FProcMeshTangent>(), false, false);
    }
    static void Face(List<FVector> vertices, List<int> triangles, List<FVector> normals, List<FVector2D> uvs, FVector a, FVector b, FVector c)
    {
        int first = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c);
        var n = new FVector { X = (b.X + c.X) / 24, Y = (b.Y + c.Y) / 24, Z = a.Z > 0 ? 0.5 : -0.5 };
        normals.Add(n); normals.Add(n); normals.Add(n);
        uvs.Add(new FVector2D { X = 0.5, Y = 0 }); uvs.Add(new FVector2D { X = 0, Y = 1 }); uvs.Add(new FVector2D { X = 1, Y = 1 });
        // Clockwise fronts in Unreal, without duplicate reverse faces.
        triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 1);
    }
    public void SetMaterial(UMaterialInterface? material) { if (mesh != null) mesh.SetMaterial(0, material); }
}
