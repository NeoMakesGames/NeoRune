using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.MeshDescription;
using UE.ProceduralMeshComponent;
using UE.StaticMeshDescription;

namespace NeoRune
{
    /// <summary>
    /// 3D models: put Blockbench (.bbmodel), glTF (.gltf/.glb) or .obj files in a <c>Models</c> folder next to the .csproj. The build converts
    /// each (cubes, mesh elements, bones, textures, animations, collision boxes) and the game builds it the first time
    /// it's used; later copies share it:
    /// <code>
    /// var hat = Models.Spawn(this, "tophat", location);
    /// hat?.AttachTo(pawn.Mesh, "J_Head");            // follows the head bone
    /// hat?.Play("idle", true);                       // a Blockbench animation, looping
    /// hat?.Wobble(1f);                               // bounces as it moves
    /// Models.Place(this, "crate", location, new FRotator(), 1, true);   // a still copy you can't walk through
    /// </code>
    /// Textures are drawn with the game's character material (lit like its mobs) and stay pixel-sharp.
    /// </summary>
    public static class Models
    {
        /// <summary>The converted data of one of the mod's models ("tophat" for Models/tophat.bbmodel), or null.</summary>
        public static ModelData? Data(string model)
        {
            int slash = model.LastIndexOf("/");
            var leaf = model.Substring(slash + 1);
            var path = $"/Game/Mods/{Unreal.ModName}/Models/{model}.{leaf}";
            var data = UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(path))) as ModelData;
            if (data == null) Log.Write($"Models: the mod has no model {model} (put .bbmodel, .gltf, .glb or .obj files in the Models folder next to the .csproj)");
            return data;
        }

        /// <summary>
        /// A model built for the game (its meshes and materials), made the first time it's asked for and kept for the
        /// whole game session. Null if there's no such model.
        /// </summary>
        public static ModelKit? Kit(UObject context, string model)
        {
            var library = ModelLibrary.Get(context);
            return library != null ? library.Kit(model) : null;
        }

        /// <summary>Spawns one of the mod's models at a place. Null if there's no such model.</summary>
        public static ModModel? Spawn(UObject context, string model, FVector location)
        {
            var kit = Kit(context, model);
            if (kit == null) return null;
            var actor = World.Spawn(context, Unreal.ClassOf<ModModel>(), location) as ModModel;
            if (actor == null) return null;
            actor.Build(kit, location);
            return actor;
        }

        /// <summary>
        /// Places a still copy of a model (no animations): cheaper than <see cref="Spawn"/> (no actor of its own; every
        /// copy shares the model's meshes), so a level can hold hundreds. <paramref name="collide"/> makes it solid
        /// (players stop at its boxes and enemies walk around them). Returns the copy's number in the level, or -1.
        /// </summary>
        public static int Place(UObject context, string model, FVector location, FRotator rotation, float scale, bool collide) =>
            Place(context, model, UKismetMathLibrary.MakeTransform(location, rotation, new FVector { X = scale, Y = scale, Z = scale }), collide);

        /// <summary>Places a still copy of a model at a transform (see the other overload).</summary>
        public static int Place(UObject context, string model, FTransform at, bool collide)
        {
            var kit = Kit(context, model);
            if (kit == null) return -1;
            var set = PropSet(context, kit);
            return set != null ? set.Add(at, collide) : -1;
        }

        /// <summary>Removes every copy of every model placed with <see cref="Place"/> in this level.</summary>
        public static void ClearPlaced(UObject context)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<ModPropSet>(), out var sets);
            foreach (var actor in sets) if (actor is ModPropSet set && !set.OwnedByMap) set.K2_DestroyActor();
        }

        static ModPropSet? PropSet(UObject context, ModelKit kit)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<ModPropSet>(), out var sets);
            foreach (var actor in sets)
                if (actor is ModPropSet existing && !existing.OwnedByMap && existing.Model == kit.Model) return existing;
            var set = World.Spawn(context, Unreal.ClassOf<ModPropSet>(), new FVector()) as ModPropSet;
            if (set != null) set.Setup(kit);
            return set;
        }
    }

    /// <summary>A converted Blockbench model (made by the build; see <see cref="Models"/>).</summary>
    public class ModelData : UObject
    {
        public List<string> BoneNames;
        public List<int> BoneParents;
        public List<FVector> BoneLocations;
        public List<FQuat> BoneRotations;
        /// <summary>Each bone's rest scale.</summary>
        public List<FVector> BoneScales;
        public List<ModelMesh> Meshes;
        public int TextureCount;
        public List<string> AnimNames;
        public List<float> AnimLengths;
        /// <summary>0 = once, 1 = loop, 2 = hold the last frame (as set in Blockbench).</summary>
        public List<int> AnimLoops;
        public List<int> AnimFirstFrames;
        public List<int> AnimFrameCounts;
        /// <summary>Baked at 30 frames a second: index (first frame + frame) * bone count + bone.</summary>
        public List<FVector> FrameLocations;
        public List<FQuat> FrameRotations;
        public List<FVector> FrameScales;
        /// <summary>Collision boxes: the bone each is on, its centre and rotation relative to the bone, half its size.</summary>
        public List<int> BoxBones;
        public List<FVector> BoxCenters;
        public List<FVector> BoxExtents;
        public List<FQuat> BoxRotations;
        /// <summary>Frames of each texture (1 for a still one; the others are &lt;n&gt;_&lt;frame&gt;.png) and seconds per frame.</summary>
        public List<int> TextureFrames;
        public List<float> TextureFrameSeconds;
        /// <summary>How each texture is drawn: 0 lit, 1 glowing, 2 cut out where clear, 3 see-through.</summary>
        public List<int> TextureLooks;
        /// <summary>Named points on bones (Blockbench locators).</summary>
        public List<string> LocatorNames;
        public List<int> LocatorBones;
        public List<FVector> LocatorLocations;
        public List<FQuat> LocatorRotations;
        /// <summary>Things that happen in animations: the animation, the time, the kind (0 the mod's sound, 1 a marker, 2 a game sound) and the name.</summary>
        public List<int> EventAnims;
        public List<float> EventTimes;
        public List<int> EventKinds;
        public List<string> EventValues;
    }


    /// <summary>The faces of one bone of a model that use one texture.</summary>
    public class ModelMesh : UObject
    {
        public int Bone;
        public int Texture;
        public List<FVector> Vertices;
        public List<FVector> Normals;
        public List<FVector2D> Uvs;
        public List<int> Triangles;
    }

    /// <summary>The mod's built models, kept for the whole game session (one per mod).</summary>
    public class ModelLibrary : UObject
    {
        public Dictionary<string, ModelKit> Kits = new Dictionary<string, ModelKit>();

        /// <summary>The mod's library, made the first time.</summary>
        public static ModelLibrary? Get(UObject context)
        {
            var instance = UGameplayStatics.GetGameInstance(context);
            if (instance == null) return null;
            foreach (var kept in instance.ReferencedObjects)
                if (kept is ModelLibrary existing) return existing;
            var library = UGameplayStatics.SpawnObject(Unreal.ClassOf<ModelLibrary>(), instance) as ModelLibrary;
            if (library == null) return null;
            var list = instance.ReferencedObjects;
            list.Add(library);
            instance.ReferencedObjects = list;
            return library;
        }

        public ModelKit? Kit(string model)
        {
            if (Kits.ContainsKey(model)) return Kits[model];
            var data = Models.Data(model);
            if (data == null) return null;
            var kit = UGameplayStatics.SpawnObject(Unreal.ClassOf<ModelKit>(), this) as ModelKit;
            if (kit == null) return null;
            kit.Build(data, model);
            Kits[model] = kit;
            return kit;
        }
    }

    /// <summary>
    /// One model built for the game: a static mesh per part (made at run time from the model's data, shared by every
    /// copy) and a material per texture.
    /// </summary>
    public class ModelKit : UObject
    {
        public ModelData? Data;
        public string Model;
        /// <summary>A static mesh per part of <see cref="ModelData.Meshes"/>; empty when the game couldn't build them (then each copy builds its own meshes).</summary>
        public List<UStaticMesh> Meshes = new List<UStaticMesh>();
        /// <summary>The material of each texture of the model (Materials.Textured).</summary>
        public List<UMaterialInstanceDynamic> Materials = new List<UMaterialInstanceDynamic>();
        /// <summary>Each bone's rest pose relative to the model's root.</summary>
        public List<FTransform> BoneRest = new List<FTransform>();
        /// <summary>Every texture frame (a still texture has one); a texture's first frame is at FirstFrame[texture].</summary>
        public List<UTexture2D> Frames = new List<UTexture2D>();
        public List<int> FirstFrame = new List<int>();
        List<int> shown = new List<int>();
        bool animatedTextures;

        public bool UsesStaticMeshes => Data != null && Meshes.Count == Data.Meshes.Count && Meshes.Count > 0;

        public void Build(ModelData data, string model)
        {
            Data = data;
            Model = model;
            var folder = $"{UKismetSystemLibrary.GetProjectContentDirectory()}Mods/{Unreal.ModName}/Models/{model}";
            for (int t = 0; t < data.TextureCount; t++)
            {
                var texture = UKismetRenderingLibrary.ImportFileAsTexture2D(this, $"{folder}/{t}.png");
                int look = t < data.TextureLooks.Count ? data.TextureLooks[t] : 0;
                var material = look == 1 ? NeoRune.Materials.GlowingTexture(this, texture)
                    : look == 2 ? NeoRune.Materials.Cutout(this, texture)
                    : look == 3 ? NeoRune.Materials.SeeThrough(this, texture)
                    : NeoRune.Materials.Textured(this, texture);
                if (material != null) Materials.Add(material);
                FirstFrame.Add(Frames.Count);
                shown.Add(0);
                if (texture != null) Frames.Add(texture);
                int count = t < data.TextureFrames.Count ? data.TextureFrames[t] : 1;
                for (int f = 1; f < count; f++)
                {
                    var frame = UKismetRenderingLibrary.ImportFileAsTexture2D(this, $"{folder}/{t}_{f}.png");
                    if (frame != null) Frames.Add(frame);
                    animatedTextures = true;
                }
            }
            for (int i = 0; i < data.BoneNames.Count; i++)
            {
                var local = RestPose(data, i);
                int parent = data.BoneParents[i];
                BoneRest.Add(parent >= 0 && parent < BoneRest.Count ? UKismetMathLibrary.ComposeTransforms(local, BoneRest[parent]) : local);
            }
            foreach (var part in data.Meshes)
            {
                var mesh = part != null ? BuildMesh(part) : null;
                if (mesh == null) { Meshes.Clear(); break; }
                Meshes.Add(mesh);
            }
            Log.Write($"Models: {model}: {data.Meshes.Count} parts ({(UsesStaticMeshes ? "static meshes" : "procedural meshes")}), {data.BoneNames.Count} bones, {Materials.Count} textures, {data.AnimNames.Count} animations, {data.BoxBones.Count} collision boxes");
        }

        /// <summary>
        /// Shows the frame of each animated texture for the current time. Every copy of the model shares the materials,
        /// so they all animate together; models call this as they tick.
        /// </summary>
        public void Flip(UObject context)
        {
            if (!animatedTextures || Data == null) return;
            double now = UGameplayStatics.GetTimeSeconds(context);
            for (int t = 0; t < Materials.Count && t < Data.TextureFrames.Count; t++)
            {
                int count = Data.TextureFrames[t];
                float seconds = Data.TextureFrameSeconds[t];
                if (count < 2 || seconds <= 0) continue;
                int frame = (int)(now / seconds) % count;
                if (frame == shown[t] || FirstFrame[t] + frame >= Frames.Count) continue;
                shown[t] = frame;
                int look = t < Data.TextureLooks.Count ? Data.TextureLooks[t] : 0;
                Materials[t].SetTextureParameterValue(look == 0 ? "BaseColour" : "SlateUI", Frames[FirstFrame[t] + frame]);
            }
        }

        /// <summary>A bone's rest transform relative to its parent.</summary>
        public static FTransform RestPose(ModelData data, int bone) => new FTransform
        {
            Translation = data.BoneLocations[bone],
            Rotation = data.BoneRotations[bone],
            Scale3D = bone < data.BoneScales.Count ? data.BoneScales[bone] : new FVector { X = 1, Y = 1, Z = 1 },
        };

        /// <summary>The material of a part's texture (null if it has none).</summary>
        public UMaterialInterface? Material(int texture) => texture >= 0 && texture < Materials.Count ? Materials[texture] : null;

        UStaticMesh? BuildMesh(ModelMesh part)
        {
            var description = UStaticMesh.CreateStaticMeshDescription(this);
            var mesh = UGameplayStatics.SpawnObject(Unreal.ClassOf<UStaticMesh>(), this) as UStaticMesh;
            if (description == null || mesh == null) return null;
            var group = description.CreatePolygonGroup();
            description.SetPolygonGroupMaterialSlotName(group, mesh.AddMaterial(Material(part.Texture)));
            description.ReserveNewVertices(part.Vertices.Count);
            description.ReserveNewVertexInstances(part.Vertices.Count);
            description.ReserveNewTriangles(part.Triangles.Count / 3);
            var corners = new List<FVertexInstanceID>();
            for (int i = 0; i < part.Vertices.Count; i++)
            {
                var vertex = description.CreateVertex();
                description.SetVertexPosition(vertex, part.Vertices[i]);
                var corner = description.CreateVertexInstance(vertex);
                description.SetVertexInstanceUV(corner, part.Uvs[i], 0);
                corners.Add(corner);
            }
            for (int t = 0; t + 2 < part.Triangles.Count; t += 3)
            {
                var triangle = new List<FVertexInstanceID> { corners[part.Triangles[t]], corners[part.Triangles[t + 1]], corners[part.Triangles[t + 2]] };
                description.CreateTriangle(group, triangle, out _);
            }
            // Not a fast build: the game works out the normals and tangents (a mesh description has no setter for them).
            mesh.BuildFromStaticMeshDescriptions(new List<UStaticMeshDescription> { description }, false, false);
            return mesh.GetBounds().SphereRadius > 0 ? mesh : null;
        }
    }

    /// <summary>A spawned model: a component per bone, a mesh per part. Remove it with K2_DestroyActor.</summary>
    public class ModModel : AActor
    {
        public ModelData? Data;
        public ModelKit? Kit;
        public string Model;
        /// <summary>The bones' components (index as in Data.BoneNames). Bone 0 is the model's root.</summary>
        public List<USceneComponent> Bones = new List<USceneComponent>();
        /// <summary>The mesh of each part (static mesh components, or procedural meshes when the game couldn't build static ones).</summary>
        public List<UMeshComponent> Meshes = new List<UMeshComponent>();
        /// <summary>The collision boxes, while <see cref="Collide"/> is on.</summary>
        public List<UBoxComponent> Boxes = new List<UBoxComponent>();
        /// <summary>A timeline keyframe of the playing animation was reached: (the keyframe's text, the model's name).</summary>
        public event ModMessage Marker;
        /// <summary>An animation that doesn't loop ended: (the animation's name, the model's name).</summary>
        public event ModMessage Finished;
        USceneComponent? wobbler;
        Dictionary<string, USceneComponent> locators = new Dictionary<string, USceneComponent>();

        int animation;
        float animTime;
        float eventTime;
        bool animLoop;
        bool playing;
        // Blending: the bones' transforms when the change started, how long it takes, how far it is.
        List<FTransform> blendFrom = new List<FTransform>();
        float blendLength;
        float blendTime;
        bool returning;

        float wobbleAmount;
        FVector lastLocation;
        FVector velocity;
        FVector tilt;
        FVector tiltSpeed;
        bool wobbleStarted;

        static FTransform Identity() => new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };

        public void Build(ModelKit kit, FVector location)
        {
            var data = kit.Data;
            if (data == null) return;
            Kit = kit;
            Data = data;
            Model = kit.Model;
            animation = -1;
            // The actor's root, then a component the wobble turns, then the bones.
            AddComponentByClass(Unreal.ClassOf<USceneComponent>(), false, Identity(), false);
            K2_SetActorLocation(location, false, out _, true);
            wobbler = AddComponentByClass(Unreal.ClassOf<USceneComponent>(), true, Identity(), false) as USceneComponent;
            if (wobbler != null) wobbler.K2_AttachToComponent(RootComponent, "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);

            for (int i = 0; i < data.BoneNames.Count; i++)
            {
                var bone = AddComponentByClass(Unreal.ClassOf<USceneComponent>(), true, Identity(), false) as USceneComponent;
                if (bone == null) return;
                int parent = data.BoneParents[i];
                var attachTo = parent >= 0 && parent < Bones.Count ? Bones[parent] : wobbler;
                if (attachTo != null) bone.K2_AttachToComponent(attachTo, "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
                bone.K2_SetRelativeTransform(ModelKit.RestPose(data, i), false, out _, false);
                Bones.Add(bone);
            }

            bool shared = kit.UsesStaticMeshes;
            for (int p = 0; p < data.Meshes.Count; p++)
            {
                var part = data.Meshes[p];
                if (part == null || part.Bone < 0 || part.Bone >= Bones.Count) continue;
                UMeshComponent? mesh = null;
                if (shared)
                {
                    var still = AddComponentByClass(Unreal.ClassOf<UStaticMeshComponent>(), true, Identity(), false) as UStaticMeshComponent;
                    if (still != null) still.SetStaticMesh(kit.Meshes[p]);
                    mesh = still;
                }
                else
                {
                    var built = AddComponentByClass(Unreal.ClassOf<UProceduralMeshComponent>(), true, Identity(), false) as UProceduralMeshComponent;
                    if (built != null)
                        built.CreateMeshSection_LinearColor(0, part.Vertices, part.Triangles, part.Normals, part.Uvs, new List<FVector2D>(), new List<FVector2D>(), new List<FVector2D>(),
                            new List<FLinearColor>(), new List<FProcMeshTangent>(), false, false);
                    mesh = built;
                }
                if (mesh == null) continue;
                mesh.K2_AttachToComponent(Bones[part.Bone], "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
                var material = kit.Material(part.Texture);
                if (material != null) mesh.SetMaterial(0, material);
                mesh.SetCollisionEnabled(ECollisionEnabled.NoCollision);
                Meshes.Add(mesh);
            }
        }

        /// <summary>A bone's component by its Blockbench name (null if there's none): move or turn it yourself.</summary>
        public USceneComponent? Bone(string name)
        {
            if (Data == null) return null;
            int i = Data.BoneNames.IndexOf(name);
            return i >= 0 && i < Bones.Count ? Bones[i] : null;
        }

        /// <summary>
        /// A named point of the model (a Blockbench locator), as a component that moves with its bone: attach things to
        /// it. Null if there's no such locator.
        /// </summary>
        public USceneComponent? Locator(string name)
        {
            if (locators.ContainsKey(name)) return locators[name];
            if (Data == null) return null;
            int i = Data.LocatorNames.IndexOf(name);
            if (i < 0 || Data.LocatorBones[i] < 0 || Data.LocatorBones[i] >= Bones.Count) { Log.Write($"Models: {Model} has no locator {name}"); return null; }
            var point = AddComponentByClass(Unreal.ClassOf<USceneComponent>(), true, Identity(), false) as USceneComponent;
            if (point == null) return null;
            point.K2_AttachToComponent(Bones[Data.LocatorBones[i]], "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
            point.K2_SetRelativeTransform(new FTransform { Translation = Data.LocatorLocations[i], Rotation = Data.LocatorRotations[i], Scale3D = new FVector { X = 1, Y = 1, Z = 1 } }, false, out _, false);
            locators[name] = point;
            return point;
        }

        /// <summary>
        /// Makes the model solid (players, enemies and shots stop at it) or not. Its collision is a box per cube (only
        /// the cubes of a group named "collision", when it has one); the boxes move with its animations.
        /// </summary>
        public void Collide(bool solid)
        {
            if (!solid)
            {
                foreach (var old in Boxes) old.K2_DestroyComponent(old);
                Boxes.Clear();
                return;
            }
            if (Boxes.Count > 0 || Data == null) return;
            for (int i = 0; i < Data.BoxBones.Count; i++)
            {
                int bone = Data.BoxBones[i];
                if (bone < 0 || bone >= Bones.Count) continue;
                var box = AddComponentByClass(Unreal.ClassOf<UBoxComponent>(), true, Identity(), false) as UBoxComponent;
                if (box == null) continue;
                box.K2_AttachToComponent(Bones[bone], "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
                box.K2_SetRelativeTransform(new FTransform { Translation = Data.BoxCenters[i], Rotation = Data.BoxRotations[i], Scale3D = new FVector { X = 1, Y = 1, Z = 1 } }, false, out _, false);
                box.SetBoxExtent(Data.BoxExtents[i], false);
                box.SetCollisionProfileName("BlockAll", false);
                Boxes.Add(box);
            }
        }

        /// <summary>Follows a component (a mesh, optionally at one of its sockets or bones, e.g. "J_Head").</summary>
        public void AttachTo(USceneComponent? parent, string socket) => AttachTo(parent, socket, new FVector());

        /// <summary>
        /// Follows a component at a socket or bone, moved by <paramref name="offset"/> (world space, cm: Z is up). The
        /// model goes to the socket's place but keeps standing the way it was spawned (bones' axes are often sideways),
        /// then turns with it.
        /// </summary>
        public void AttachTo(USceneComponent? parent, string socket, FVector offset)
        {
            if (parent == null || RootComponent == null) return;
            RootComponent.K2_AttachToComponent(parent, socket, EAttachmentRule.SnapToTarget, EAttachmentRule.KeepWorld, EAttachmentRule.KeepWorld, false);
            RootComponent.K2_AddWorldOffset(offset, false, out _, false);
            wobbleStarted = false;
        }

        /// <summary>Puts one material on every part of the model (e.g. Materials.Colour).</summary>
        public void SetMaterial(UMaterialInterface? material)
        {
            foreach (var mesh in Meshes) mesh.SetMaterial(0, material);
        }

        /// <summary>
        /// Plays an animation by name, blending into it over 0.15 s. Looping animations loop; loop = true makes any
        /// animation loop.
        /// </summary>
        public bool Play(string name, bool loop) => Play(name, loop, 0.15f);

        /// <summary>Plays an animation by name, blending from the current pose over <paramref name="blendSeconds"/> (0 = at once).</summary>
        public bool Play(string name, bool loop, float blendSeconds)
        {
            if (Data == null) return false;
            int i = Data.AnimNames.IndexOf(name);
            if (i < 0) { Log.Write($"Models: {Model} has no animation {name}"); return false; }
            StartBlend(blendSeconds);
            animation = i;
            animTime = 0;
            eventTime = -1;
            animLoop = loop || Data.AnimLoops[i] == 1;
            playing = true;
            returning = false;
            Pose(0);
            FireEvents(0);
            return true;
        }

        /// <summary>Stops the animation and blends back to the rest pose over 0.15 s.</summary>
        public void Stop() => Stop(0.15f);

        /// <summary>Stops the animation and returns to the rest pose over <paramref name="blendSeconds"/> (0 = at once).</summary>
        public void Stop(float blendSeconds)
        {
            playing = false;
            animation = -1;
            if (Data == null) return;
            StartBlend(blendSeconds);
            returning = true;
            RestPose();
        }

        void StartBlend(float seconds)
        {
            blendFrom.Clear();
            blendLength = seconds;
            blendTime = 0;
            if (seconds <= 0) return;
            foreach (var bone in Bones) blendFrom.Add(bone.GetRelativeTransform());
        }

        void SetBone(int i, FTransform target)
        {
            if (blendLength > 0 && blendTime < blendLength && i < blendFrom.Count)
                target = UKismetMathLibrary.TLerp(blendFrom[i], target, blendTime / blendLength, ELerpInterpolationMode.QuatInterp);
            Bones[i].K2_SetRelativeTransform(target, false, out _, false);
        }

        void RestPose()
        {
            if (Data == null) return;
            for (int i = 0; i < Bones.Count; i++) SetBone(i, ModelKit.RestPose(Data, i));
            if (blendTime >= blendLength) returning = false;
        }

        /// <summary>Plays the sounds and sends the markers between the last time and <paramref name="time"/>.</summary>
        void FireEvents(float time)
        {
            if (Data == null || animation < 0) return;
            for (int e = 0; e < Data.EventAnims.Count; e++)
            {
                if (Data.EventAnims[e] != animation) continue;
                float at = Data.EventTimes[e];
                if (at <= eventTime || at > time) continue;
                int kind = Data.EventKinds[e];
                if (kind == 0) ModSounds.PlayFileOn(this, Data.EventValues[e], this);
                else if (kind == 2) ModSounds.PlayGameOn(this, Data.EventValues[e], this);
                else Marker(Data.EventValues[e], Model);
            }
            eventTime = time;
        }

        public bool IsPlaying => playing;

        /// <summary>Makes the model sway and bounce as it moves (0 = off, 1 = normal, 2 = a lot): like a hat on a running head.</summary>
        public void Wobble(float amount)
        {
            wobbleAmount = amount;
            wobbleStarted = false;
        }

        public override void ReceiveTick(float DeltaSeconds)
        {
            blendTime += DeltaSeconds;
            if (playing) Animate(DeltaSeconds);
            else if (returning) RestPose();
            if (wobbleAmount > 0) Sway(DeltaSeconds);
            if (Kit != null) Kit.Flip(this);
        }

        void Animate(float dt)
        {
            if (Data == null || animation < 0) return;
            animTime += dt;
            float length = Data.AnimLengths[animation];
            if (animTime > length)
            {
                FireEvents(length);
                if (animLoop && length > 0)
                {
                    animTime -= length * (int)(animTime / length);
                    eventTime = -1;
                }
                else
                {
                    int ended = animation;
                    animTime = length;
                    playing = false;
                    if (Data.AnimLoops[animation] == 0) Stop();
                    Finished(Data.AnimNames[ended], Model);
                    return;
                }
            }
            FireEvents(animTime);
            int frame = (int)(animTime * 30);
            if (frame >= Data.AnimFrameCounts[animation]) frame = Data.AnimFrameCounts[animation] - 1;
            Pose(frame);
        }

        void Pose(int frame)
        {
            if (Data == null || animation < 0) return;
            int boneCount = Data.BoneNames.Count;
            int at = (Data.AnimFirstFrames[animation] + frame) * boneCount;
            for (int i = 0; i < Bones.Count && i < boneCount; i++)
                SetBone(i, new FTransform { Translation = Data.FrameLocations[at + i], Rotation = Data.FrameRotations[at + i], Scale3D = Data.FrameScales[at + i] });
        }

        /// <summary>
        /// A spring: the model leans against its acceleration (starting to move tips it back, stopping tips it forward)
        /// and swings back, overshooting a little.
        /// </summary>
        void Sway(float dt)
        {
            if (wobbler == null || dt <= 0) return;
            var here = K2_GetActorLocation();
            if (!wobbleStarted) { lastLocation = here; velocity = new FVector(); wobbleStarted = true; return; }
            var newVelocity = new FVector { X = (here.X - lastLocation.X) / dt, Y = (here.Y - lastLocation.Y) / dt, Z = (here.Z - lastLocation.Z) / dt };
            var accel = new FVector { X = (newVelocity.X - velocity.X) / dt, Y = (newVelocity.Y - velocity.Y) / dt, Z = (newVelocity.Z - velocity.Z) / dt };
            velocity = newVelocity;
            lastLocation = here;
            // Target tilt (degrees about world X and Y) from the horizontal acceleration; a bounce from the vertical one.
            double k = 0.004 * wobbleAmount;
            double targetX = Clamp(accel.Y * k, 25), targetY = Clamp(-accel.X * k, 25), targetZ = Clamp(-accel.Z * k * 0.5, 15);
            // Damped spring toward the target.
            double stiffness = 120, damping = 9;
            tiltSpeed.X += ((targetX - tilt.X) * stiffness - tiltSpeed.X * damping) * dt;
            tiltSpeed.Y += ((targetY - tilt.Y) * stiffness - tiltSpeed.Y * damping) * dt;
            tiltSpeed.Z += ((targetZ - tilt.Z) * stiffness - tiltSpeed.Z * damping) * dt;
            tilt.X += tiltSpeed.X * dt;
            tilt.Y += tiltSpeed.Y * dt;
            tilt.Z += tiltSpeed.Z * dt;
            // Lean about world axes, so it's right whichever way the wearer faces; the bounce squashes a little.
            var world = new FRotator { Pitch = tilt.Y, Yaw = 0, Roll = tilt.X };
            wobbler.K2_SetWorldRotation(UKismetMathLibrary.ComposeRotators(K2_GetActorRotation(), world), false, out _, false);
            double squash = 1 + tilt.Z / 100;
            wobbler.SetRelativeScale3D(new FVector { X = 2 - squash, Y = 2 - squash, Z = squash });
        }

        static double Clamp(double v, double limit) => v > limit ? limit : v < -limit ? -limit : v;
    }

    /// <summary>
    /// Every copy of one model placed in a level with <see cref="Models.Place"/>: a static mesh component per part of
    /// each copy, all sharing the model's meshes and materials (the engine draws identical meshes together), and the
    /// collision boxes of the solid ones. Sits at the world's origin.
    /// </summary>
    public class ModPropSet : AActor
    {
        public string Model;
        public bool OwnedByMap;
        public ModelKit? Kit;
        /// <summary>The meshes of every copy (empty when the game couldn't build static meshes: then each copy is a <see cref="ModModel"/>).</summary>
        public List<UStaticMeshComponent> Parts = new List<UStaticMeshComponent>();
        public List<ModModel> Copies = new List<ModModel>();
        public List<UBoxComponent> Boxes = new List<UBoxComponent>();
        public int Count;

        static FTransform Identity() => new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };

        public void Setup(ModelKit kit)
        {
            Kit = kit;
            Model = kit.Model;
            AddComponentByClass(Unreal.ClassOf<USceneComponent>(), false, Identity(), false);
        }

        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            foreach (var copy in Copies) if (UKismetSystemLibrary.IsValid(copy)) copy.K2_DestroyActor();
            Copies.Clear();
        }

        public override void ReceiveTick(float DeltaSeconds)
        {
            if (Kit != null && Parts.Count > 0) Kit.Flip(this);
        }

        /// <summary>Adds a copy at a world transform. Returns its number.</summary>
        public int Add(FTransform at, bool collide)
        {
            if (Kit == null || Kit.Data == null || RootComponent == null) return -1;
            var data = Kit.Data;
            if (!Kit.UsesStaticMeshes)
            {
                var copy = World.Spawn(this, Unreal.ClassOf<ModModel>(), at.Translation) as ModModel;
                if (copy == null) return -1;
                copy.Build(Kit, at.Translation);
                copy.K2_SetActorTransform(at, false, out _, true);
                if (collide) copy.Collide(true);
                Copies.Add(copy);
                return Count++;
            }
            // Not instanced static meshes: the game's character material isn't made for them (they draw black).
            for (int p = 0; p < Kit.Meshes.Count; p++)
            {
                var part = AddComponentByClass(Unreal.ClassOf<UStaticMeshComponent>(), true, Identity(), false) as UStaticMeshComponent;
                if (part == null) return -1;
                part.K2_AttachToComponent(RootComponent, "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
                part.SetStaticMesh(Kit.Meshes[p]);
                var material = Kit.Material(data.Meshes[p].Texture);
                if (material != null) part.SetMaterial(0, material);
                part.SetCollisionEnabled(ECollisionEnabled.NoCollision);
                int bone = data.Meshes[p].Bone;
                var rest = bone >= 0 && bone < Kit.BoneRest.Count ? Kit.BoneRest[bone] : Identity();
                part.K2_SetWorldTransform(UKismetMathLibrary.ComposeTransforms(rest, at), false, out _, true);
                Parts.Add(part);
            }
            if (collide)
                for (int i = 0; i < data.BoxBones.Count; i++)
                {
                    int bone = data.BoxBones[i];
                    var rest = bone >= 0 && bone < Kit.BoneRest.Count ? Kit.BoneRest[bone] : Identity();
                    var local = new FTransform { Translation = data.BoxCenters[i], Rotation = data.BoxRotations[i], Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };
                    var box = AddComponentByClass(Unreal.ClassOf<UBoxComponent>(), true, Identity(), false) as UBoxComponent;
                    if (box == null) return -1;
                    box.K2_AttachToComponent(RootComponent, "None", EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, EAttachmentRule.KeepRelative, false);
                    box.K2_SetWorldTransform(UKismetMathLibrary.ComposeTransforms(UKismetMathLibrary.ComposeTransforms(local, rest), at), false, out _, true);
                    box.SetBoxExtent(data.BoxExtents[i], false);
                    box.SetCollisionProfileName("BlockAll", false);
                    Boxes.Add(box);
                }
            return Count++;
        }
    }
}
