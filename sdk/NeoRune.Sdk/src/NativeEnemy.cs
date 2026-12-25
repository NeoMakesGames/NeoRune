using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.SpicewoodGAS;
using UE.SWCoreGameplay;

namespace NeoRune
{
    /// <summary>Read-only observation of game-owned combat. Unloading or a missing attribute is never a kill.</summary>
    [NeoRuneExperimental("Native levels, enemies and combat for the real hero haven't passed in-game co-op testing.")]
    public class NativeEnemy : AActor
    {
        public AMobCharacter? Entity;
        public string Id;
        public float Health;
        public float MaxHealth;
        public bool KnownHealth;
        public bool SeenAlive;
        public bool Depleted;
        public bool Dead;
        public bool Missing;
        public bool Ended;
        public EEndPlayReason EndReason;
        public bool HasNetworkIdentity => Id != "0" && NativeCombatWire.Id(Id);
        public event TimerEvent Damaged;
        public event TimerEvent Died;
        public bool Bind(AMobCharacter entity)
            => BeginObservation(entity, false);
        public bool BindLocal(AMobCharacter entity)
            => UKismetSystemLibrary.IsServer(this) && BeginObservation(entity, true);
        bool BeginObservation(AMobCharacter entity, bool local)
        {
            if (!NativeEnemies.IsGameOwned(this, entity)) return false;
            Entity = entity; Id = NativeEnemies.Id(entity);
            if (Id == "0" && !local) return false;
            entity.OnEndPlay += EntityEnded;
            Sample(); return true;
        }
        public override void ReceiveTick(float delta) => Sample();
        void Sample()
        {
            var entity = Entity;
            if (entity == null || !UKismetSystemLibrary.IsValid(entity) || !NativeEnemies.IsGameOwned(this, entity))
            { Missing = true; KnownHealth = false; return; }
            Missing = false;
            if (Id == "0") Id = NativeEnemies.Id(entity);
            var asc = entity.AbilitySystemComponent;
            var health = asc != null ? asc.GetAttributeSet(Unreal.ClassOf<UATR_Health>()) as UATR_Health : null;
            if (health == null) { KnownHealth = false; return; }
            float value = health.Health.CurrentValue; float max = health.HealthMax.CurrentValue;
            // A missing/uninitialized attribute set commonly reads zero. It cannot establish a death.
            if (!(max > 0 && max <= 1000000000 && value >= 0 && value <= max)) { KnownHealth = false; return; }
            bool damaged = KnownHealth && value < Health;
            KnownHealth = true; Health = value; MaxHealth = max;
            if (value > 0) SeenAlive = true;
            Depleted = SeenAlive && value == 0;
            if (damaged) Damaged();
        }
        void EntityEnded(AActor? actor, EEndPlayReason reason)
        {
            // Take one last health sample: the final hit and destruction can land between two ticks.
            if (!Dead && reason == EEndPlayReason.Destroyed) Sample();
            // Zero health alone can be a phase transition. A streamed-out actor is not a defeated enemy.
            bool died = !Dead && SeenAlive && Depleted && reason == EEndPlayReason.Destroyed;
            Ended = true; EndReason = reason;
            Missing = true; KnownHealth = false;
            if (died) { Dead = true; Died(); }
        }
        protected override void ReceiveEndPlay(EEndPlayReason reason)
        {
            if (Entity != null && UKismetSystemLibrary.IsValid(Entity)) Entity.OnEndPlay -= EntityEnded;
        }
    }
    /// <summary>Lossless signed decimal wire form of a uint64 session UID (bit-preserving, not a float conversion).</summary>
    [NeoRuneExperimental("It is internal plumbing for NeoCat and the SDK, not meant for mods.")]
    public static class NativeCombatWire
    {
        public static bool Tag(string text)
        {
            if (text.Length == 0 || text.Length > 160 || text.ToLower() == "none") return false;
            foreach (var part in text.Split('.'))
            {
                if (part.Length == 0) return false;
                for (int i = 0; i < part.Length; i++)
                    if (!"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_".Contains(part.Substring(i, 1))) return false;
            }
            return true;
        }
        public static bool Id(string text)
        {
            if (text.Length == 0 || text.Length > 20) return false;
            bool negative = text.StartsWith("-");
            var digits = negative ? text.Substring(1) : text;
            if (digits.Length == 0 || digits.Length > 19 || (digits.Length > 1 && digits.StartsWith("0")) || (negative && digits == "0")) return false;
            var limit = negative ? "9223372036854775808" : "9223372036854775807";
            int comparison = 0;
            for (int i = 0; i < digits.Length; i++)
            {
                int digit = "0123456789".IndexOf(digits.Substring(i, 1));
                if (digit < 0) return false;
                if (digits.Length == 19 && comparison == 0)
                {
                    int bound = "0123456789".IndexOf(limit.Substring(i, 1));
                    if (digit < bound) comparison = -1; else if (digit > bound) comparison = 1;
                }
            }
            return comparison <= 0;
        }
    }
}
