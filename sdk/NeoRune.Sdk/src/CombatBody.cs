using System;
using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.InputCore;

namespace NeoRune
{
    /// <summary>The visible, solid body of a player avatar or enemy in a NeoCat-hosted encounter. It only shows and moves what the host simulates: it never deals native game damage or changes the inventory.</summary>
    [NeoRuneExperimental("NeoCat-hosted encounters with a separate avatar (Crystal Arena) are a prototype.")]
    public class CombatBody : ACharacter
    {
        public ModModel? Visual;
        public float Health;
        public float MaxHealth;
        public int Phase;
        public FVector Desired;
        public double DesiredYaw;
        public bool Remote;
        public double LastAttack;
        public double LastInput;
        public double DownAt;
        public double MoveX;
        public double MoveY;
        public int InputSequence;
        public int LastInputSequence;
        public int LastSnapshot;
        public double RespawnAt;
        public bool Predicted;
        public bool AttackPressed;
        public EnemyData? Enemy;
        public CombatBody? AttackTarget;
        public double AttackUntil;
        public double DashUntil;
        public double NextDash;
        UCapsuleComponent? capsule;
        string playing;
        double motionX;
        double motionY;
        float motionSpeed;
        bool downCollision;

        public bool Build(string model, FVector at, float health)
        {
            SetReplicates(false); SetReplicateMovement(false);
            capsule = CapsuleComponent;
            if (capsule == null || CharacterMovement == null) return false;
            CharacterMovement.bRunPhysicsWithNoController = true;
            CharacterMovement.bOrientRotationToMovement = false;
            CharacterMovement.bUseControllerDesiredRotation = false;
            capsule.SetCapsuleSize(30, 70, false);
            capsule.SetCollisionProfileName("Pawn", false);
            capsule.SetMobility(EComponentMobility.Movable);
            K2_SetActorLocation(at, false, out _, true);
            Visual = Models.Spawn(this, model, at);
            if (Visual == null) return false;
            Visual.AttachTo(RootComponent, "None", new FVector { Z = -70 });
            Health = health; MaxHealth = health; Desired = at;
            CharacterMovement.SetMovementMode(EMovementMode.MOVE_Walking, 0);
            return true;
        }
        public void Authority(bool value)
        {
            Remote = !value && !Predicted;
            if (capsule != null) capsule.SetCollisionEnabled((value || Predicted) && Health > 0 ? ECollisionEnabled.QueryAndPhysics : ECollisionEnabled.NoCollision);
            if (CharacterMovement != null) CharacterMovement.SetMovementMode(!Remote && Health > 0 ? EMovementMode.MOVE_Walking : EMovementMode.MOVE_None, 0);
        }
        public void Predict() { Predicted = true; Authority(false); }
        public void Step(double x, double y, float speed, float dt)
        {
            if (Health <= 0) return;
            double length = Math.Sqrt(x * x + y * y);
            if (length > 1) { x /= length; y /= length; }
            motionX = x; motionY = y; motionSpeed = speed;
            if (length > .05) K2_SetActorRotation(new FRotator { Yaw = Math.Atan2(y, x) * 180 / Math.PI }, true);
            if (Phase != 2) Phase = length > .05 ? 1 : 0;
        }
        public void Reposition(FVector position)
        {
            Desired = position; motionX = 0; motionY = 0;
            if (CharacterMovement != null) CharacterMovement.StopMovementImmediately();
            K2_SetActorLocation(position, false, out _, true);
        }
        public override void ReceiveTick(float delta)
        {
            if (CharacterMovement != null)
            {
                if (Remote || Health <= 0) { CharacterMovement.StopMovementImmediately(); CharacterMovement.SetMovementMode(EMovementMode.MOVE_None, 0); }
                else
                {
                    if (CharacterMovement.MovementMode == EMovementMode.MOVE_None) CharacterMovement.SetMovementMode(EMovementMode.MOVE_Walking, 0);
                    CharacterMovement.MaxWalkSpeed = motionSpeed;
                    // Let native braking and gravity run when no movement is requested.
                    if (motionX != 0 || motionY != 0) AddMovementInput(new FVector { X = motionX, Y = motionY }, 1, true);
                }
            }
            if (capsule != null && downCollision != (Health <= 0))
            {
                downCollision = Health <= 0;
                capsule.SetCollisionEnabled(!downCollision && (!Remote || Predicted) ? ECollisionEnabled.QueryAndPhysics : ECollisionEnabled.NoCollision);
            }
            if (Remote)
            {
                var at = K2_GetActorLocation();
                double t = Math.Min(1, delta * 14);
                at.X += (Desired.X - at.X) * t; at.Y += (Desired.Y - at.Y) * t; at.Z += (Desired.Z - at.Z) * t;
                K2_SetActorLocation(at, false, out _, true);
                double yaw = K2_GetActorRotation().Yaw;
                double difference = DesiredYaw - yaw;
                while (difference > 180) difference -= 360;
                while (difference < -180) difference += 360;
                K2_SetActorRotation(new FRotator { Yaw = yaw + difference * t }, true);
            }
            if (Visual == null || Visual.Data == null) return;
            int index = Health <= 0 ? 3 : Phase == 2 ? 2 : Phase == 1 ? 1 : 0;
            var animation = Enemy != null ? Enemy.Animations[index] : index == 0 ? "idle" : index == 1 ? "walk" : index == 2 ? "attack" : "death";
            if (animation != playing && animation.Length > 0 && Visual.Data.AnimNames.Contains(animation))
            {
                playing = animation;
                Visual.Play(animation, index < 2);
            }
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason) { if (Visual != null && UKismetSystemLibrary.IsValid(Visual)) Visual.K2_DestroyActor(); }
    }

    /// <summary>Escapes values for encounter network messages. Internal plumbing.</summary>
    [NeoRuneExperimental("It is internal plumbing for NeoCat and the SDK, not meant for mods.")]
    public static class CombatWire
    {
        public static string Encode(string value) => value.Replace("%", "%25").Replace("|", "%7c").Replace(",", "%2c");
        public static string Decode(string value) => value.Replace("%2c", ",").Replace("%7c", "|").Replace("%25", "%");
        public static bool Number(string text)
        {
            if (text.Length == 0 || text.Length > 24) return false;
            int dots = 0; int digits = 0;
            for (int i = 0; i < text.Length; i++)
            {
                var c = text.Substring(i, 1);
                if (c == "-" && i == 0) continue;
                if (c == ".") { dots++; if (dots > 1) return false; continue; }
                if (!"0123456789".Contains(c)) return false;
                digits++;
            }
            return digits > 0;
        }
        public static bool Input(string epoch, string term, string packet, int lastSequence)
        {
            if (packet.Length > 512) return false;
            var p = packet.Split('|');
            return p.Length == 7 && p[0] == epoch && Decode(p[1]) == term && Integer(p[2]) && int.Parse(p[2]) > lastSequence &&
                Number(p[3]) && Number(p[4]) && Math.Abs(double.Parse(p[3])) <= 1 && Math.Abs(double.Parse(p[4])) <= 1 &&
                (p[5] == "0" || p[5] == "1") && (p[6] == "0" || p[6] == "1");
        }
        public static bool Integer(string text) => Number(text) && !text.Contains(".") && !text.StartsWith("-") && text.Length <= 9;
        public static double Distance(FVector a, FVector b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
        public static bool Position(string x, string y, string z) => Number(x) && Number(y) && Number(z) &&
            Math.Abs(double.Parse(x)) <= 10000000 && Math.Abs(double.Parse(y)) <= 10000000 && Math.Abs(double.Parse(z)) <= 10000000;
        public static bool InWorld(FVector p) => p.X >= -10000000 && p.X <= 10000000 && p.Y >= -10000000 && p.Y <= 10000000 && p.Z >= -10000000 && p.Z <= 10000000;
        public static FVector Vector(string x, string y, string z) => new FVector { X = double.Parse(x), Y = double.Parse(y), Z = double.Parse(z) };
        public static bool Clear(UObject context, CombatBody a, CombatBody b)
        {
            var ignore = new List<AActor> { a, b };
            if (a.Visual != null) ignore.Add(a.Visual);
            if (b.Visual != null) ignore.Add(b.Visual);
            return !UKismetSystemLibrary.LineTraceSingle(context, a.K2_GetActorLocation(), b.K2_GetActorLocation(), ETraceTypeQuery.TraceTypeQuery1, false,
                ignore, EDrawDebugTrace.None, out _, true, new FLinearColor(), new FLinearColor(), 0);
        }
    }
}
