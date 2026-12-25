using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.InputCore;
using UE.UMG;
using UE.AngelscriptCode;

namespace NeoRune
{
    /// <summary>The status line shown during a NeoCat-hosted encounter.</summary>
    [NeoRuneExperimental("NeoCat-hosted encounters with a separate avatar (Crystal Arena) are a prototype.")]
    public class CombatHud : ScreenWidget
    {
        UTextBlock? text;
        public bool Build()
        {
            var tree = Ui.Tree(this);
            if (tree == null) return false;
            text = Ui.Text(tree, "Connecting encounter...", 20);
            if (text == null) return false;
            var panel = Ui.Panel(tree, text, new FLinearColor { A = .8f }, 12);
            if (panel == null) return false;
            tree.RootWidget = panel;
            SetVisibility(ESlateVisibility.HitTestInvisible);
            ShowAt(new FVector2D { X = 20, Y = 100 });
            return true;
        }
        public void Status(string value) { if (text != null) text.SetText(value); }
    }
    /// <summary>The local player's camera, input and HUD for a <see cref="CombatBody"/> avatar in a NeoCat-hosted encounter. It only reads input: the host simulation owns the body's movement and health.</summary>
    [NeoRuneExperimental("NeoCat-hosted encounters with a separate avatar (Crystal Arena) are a prototype.")]
    public class CombatView : AActor
    {
        public CombatBody? Body;
        APlayerController? controller;
        AActor? oldView;
        CombatHud? hud;
        List<APawn> hidden = new List<APawn>();
        List<bool> wasHidden = new List<bool>();
        List<bool> hadCollision = new List<bool>();
        bool grabbed;
        public event TimerEvent ExitRequested;
        bool up, down, left, right, attacking, dodging;
        public bool Begin(CombatBody body)
        {
            controller = World.PlayerController(this);
            if (controller == null) return false;
            Body = body; oldView = controller.GetViewTarget();
            InputPriority = 10000; bBlockInput = true;
            EnableInput(controller);
            if (InputComponent == null) return false;
            Bind("W"); Bind("S"); Bind("A"); Bind("D"); Bind("LeftMouseButton"); Bind("SpaceBar"); Bind("Escape"); Bind("F7");
            var identity = new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } };
            AddComponentByClass(Unreal.ClassOf<USceneComponent>(), false, identity, false);
            K2_SetActorLocation(body.K2_GetActorLocation(), false, out _, true);
            var camera = AddComponentByClass(Unreal.ClassOf<UCameraComponent>(), false, identity, false) as UCameraComponent;
            if (camera == null) return false;
            camera.K2_SetRelativeLocation(new FVector { X = -650, Y = -650, Z = 850 }, false, out _, true);
            camera.K2_SetRelativeRotation(new FRotator { Pitch = -43, Yaw = 45 }, false, out _, true);
            controller.SetIgnoreMoveInput(true); controller.SetIgnoreLookInput(true); grabbed = true;
            controller.SetViewTargetWithBlend(this, .2f, EViewTargetBlendFunction.VTBlend_Linear, 0, false);
            hud = Ui.Create(this, Unreal.ClassOf<CombatHud>()) as CombatHud;
            return hud != null && hud.Build();
        }
        void Bind(string key)
        {
            UInputComponentScriptMixinLibrary.BindKey(InputComponent, new FKey { KeyName = key }, EInputEvent.IE_Pressed, KeyDown, true);
            UInputComponentScriptMixinLibrary.BindKey(InputComponent, new FKey { KeyName = key }, EInputEvent.IE_Released, KeyUp, true);
        }
        void KeyDown(FKey key)
        {
            var name = key.KeyName.ToString();
            if (name == "W") up = true; else if (name == "S") down = true; else if (name == "A") left = true; else if (name == "D") right = true;
            else if (name == "LeftMouseButton") attacking = true; else if (name == "SpaceBar") dodging = true;
            else if (name == "Escape" || name == "F7") ExitRequested();
        }
        void KeyUp(FKey key)
        {
            var name = key.KeyName.ToString();
            if (name == "W") up = false; else if (name == "S") down = false; else if (name == "A") left = false; else if (name == "D") right = false;
            else if (name == "LeftMouseButton") attacking = false; else if (name == "SpaceBar") dodging = false;
        }
        public double MoveX()
        {
            int f = (up ? 1 : 0) - (down ? 1 : 0); int r = (right ? 1 : 0) - (left ? 1 : 0);
            return (f - r) * (f != 0 && r != 0 ? .5 : .70710678);
        }
        public double MoveY()
        {
            int f = (up ? 1 : 0) - (down ? 1 : 0); int r = (right ? 1 : 0) - (left ? 1 : 0);
            return (f + r) * (f != 0 && r != 0 ? .5 : .70710678);
        }
        public bool Attack() => attacking;
        public bool Dodge() => dodging;
        public void Status(string value) { hud?.Status(value); }
        public void HideNativePlayers()
        {
            var state = UGameplayStatics.GetGameState(this);
            if (state == null) return;
            foreach (var player in state.PlayerArray)
            {
                if (player == null) continue;
                var pawn = player.GetPawn();
                if (pawn == null || hidden.Contains(pawn)) continue;
                hidden.Add(pawn); wasHidden.Add(pawn.bHidden); hadCollision.Add(pawn.GetActorEnableCollision());
                pawn.SetActorHiddenInGame(true); pawn.SetActorEnableCollision(false);
            }
        }
        public override void ReceiveTick(float delta)
        {
            if (Body == null || !UKismetSystemLibrary.IsValid(Body)) return;
            K2_SetActorLocation(Body.K2_GetActorLocation(), false, out _, true);
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (hud != null) hud.Hide();
            for (int i = 0; i < hidden.Count; i++) if (UKismetSystemLibrary.IsValid(hidden[i])) { hidden[i].SetActorHiddenInGame(wasHidden[i]); hidden[i].SetActorEnableCollision(hadCollision[i]); }
            if (controller != null && UKismetSystemLibrary.IsValid(controller) && grabbed)
            {
                controller.SetIgnoreMoveInput(false); controller.SetIgnoreLookInput(false);
                if (oldView != null && UKismetSystemLibrary.IsValid(oldView)) controller.SetViewTargetWithBlend(oldView, .2f, EViewTargetBlendFunction.VTBlend_Linear, 0, false);
            }
        }
    }
}
