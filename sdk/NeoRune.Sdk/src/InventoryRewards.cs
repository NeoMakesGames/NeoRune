using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;
using UE.Dungeons;
using UE.GameplayTags;
using UE.InventorySystem;
using UE.SWCoreGameplay;

namespace NeoRune
{
    /// <summary>How far a reward request got. Only <c>InventoryObserved</c> means the item was seen in the inventory.</summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public enum InventoryRewardStatus { Queued, Requested, InventoryObserved, Unconfirmed, Failed }
    /// <summary>The result of one <see cref="InventoryRewards.Request"/>: its token, item tag, status and details.</summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public class InventoryRewardReceipt : UObject
    {
        public string Token;
        public string ItemTag;
        public InventoryRewardStatus Status;
        public string Detail;
        public FSWSessionUID ItemId;
    }
    /// <summary>Saved record of the reward tokens already requested, so a reward is never requested twice, even after a restart.</summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public class InventoryRewardJournal : USaveGame
    {
        public List<string> Attempted;
        public List<string> Observed;
    }
    /// <summary>
    /// Requests existing game items through the game's inventory API. A void native call is never reported as proof of a grant.
    /// Repeated tokens do not reissue the native operation, including after a restart. Custom item registration belongs to 2.1.
    /// </summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public static class InventoryRewards
    {
        /// <summary>Lists existing inventory type tags so authors can configure real rewards instead of guessing tags.</summary>
        public static void LogInventory(UObject context)
        {
            var player = World.Player(context);
            if (player == null) return;
            var inventory = UInventoryManagerComponent.GetComponent(player);
            if (inventory == null) return;
            var seen = new List<string>();
            foreach (var entry in inventory.GetInventoryItems())
            {
                var tag = entry.ItemData.TypeTag.TagName.ToString();
                if (seen.Contains(tag)) continue;
                seen.Add(tag); Log.Write("Inventory reward tag: " + tag);
            }
        }
        public static InventoryRewardReceipt? Request(UObject context, string token, string itemTag)
        {
            if (token.Length == 0 || token.Length > 240 || itemTag.Length == 0 || itemTag.ToLower() == "none" || itemTag.Length > 160 || token.Contains("\n") || itemTag.Contains("\n")) return null;
            var instance = UGameplayStatics.GetGameInstance(context);
            if (instance == null) return null;
            InventoryRewardLedger? ledger = null;
            foreach (var kept in instance.ReferencedObjects) if (kept is InventoryRewardLedger found) ledger = found;
            if (ledger == null)
            {
                ledger = UGameplayStatics.SpawnObject(Unreal.ClassOf<InventoryRewardLedger>(), instance) as InventoryRewardLedger;
                if (ledger == null) return null;
                ledger.LoadJournal();
                var kept = instance.ReferencedObjects; kept.Add(ledger); instance.ReferencedObjects = kept;
            }
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<InventoryRewardDriver>(), out var drivers);
            if (drivers.Count == 0)
            {
                var driver = World.Spawn(context, Unreal.ClassOf<InventoryRewardDriver>(), new FVector()) as InventoryRewardDriver;
                if (driver != null) driver.Start(ledger);
            }
            return ledger.Request(token, itemTag);
        }
    }
    /// <summary>Drives pending reward requests on a timer. Internal plumbing for <see cref="InventoryRewards"/>.</summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public class InventoryRewardDriver : AActor
    {
        InventoryRewardLedger? ledger;
        public void Start(InventoryRewardLedger value) { ledger = value; Timer.Start(this, nameof(Pump), .25f, true); }
        void Pump() => ledger?.Pump(this);
        protected override void ReceiveEndPlay(EEndPlayReason reason) { ledger?.LevelEnded(); }
    }
    /// <summary>The pending and finished reward requests of this game session, backed by the <see cref="InventoryRewardJournal"/>.</summary>
    [NeoRuneExperimental("Rewards are requested from the game, but delivery and persistence aren't confirmed.")]
    public class InventoryRewardLedger : UObject
    {
        InventoryRewardJournal journal;
        bool usable;
        Dictionary<string, InventoryRewardReceipt> receipts = new Dictionary<string, InventoryRewardReceipt>();
        List<InventoryRewardReceipt> queue = new List<InventoryRewardReceipt>();
        List<FInventoryEntry> before = new List<FInventoryEntry>();
        InventoryRewardReceipt? active;
        double issuedAt;
#if NEORUNE_TESTS
        public void TestJournal(InventoryRewardJournal value) { journal = value; usable = true; }
#endif
        public void LoadJournal()
        {
            var slot = ModSave.Slot("inventory_reward_receipts");
            var saved = UGameplayStatics.LoadGameFromSlot(slot, 0) as InventoryRewardJournal;
            if (saved == null)
            {
                if (ModSave.Exists("inventory_reward_receipts")) { usable = false; return; }
                saved = UGameplayStatics.CreateSaveGameObject(Unreal.ClassOf<InventoryRewardJournal>()) as InventoryRewardJournal;
                if (saved == null) { usable = false; return; }
                saved.Attempted = new List<string>(); saved.Observed = new List<string>();
            }
            journal = saved;
            usable = true; // Unreal arrays deserialize as empty arrays when fields are absent.
        }
        bool SaveJournal() => UGameplayStatics.SaveGameToSlot(journal, ModSave.Slot("inventory_reward_receipts"), 0);
        public InventoryRewardReceipt? Request(string token, string itemTag)
        {
            if (receipts.TryGetValue(token, out var existing)) return existing.ItemTag == itemTag ? existing : null;
#if NEORUNE_TESTS
            var receipt = new InventoryRewardReceipt();
#else
            var receipt = UGameplayStatics.SpawnObject(Unreal.ClassOf<InventoryRewardReceipt>(), this) as InventoryRewardReceipt;
#endif
            if (receipt == null) return null;
            receipt.Token = token; receipt.ItemTag = itemTag; receipt.Status = InventoryRewardStatus.Queued;
            receipts[token] = receipt;
            if (!usable) { receipt.Status = InventoryRewardStatus.Failed; receipt.Detail = "Reward receipt storage is unavailable; no grant requested."; return receipt; }
            if (journal.Observed.Contains(token)) { receipt.Status = InventoryRewardStatus.InventoryObserved; receipt.Detail = "Previously observed in inventory; native grant not repeated."; return receipt; }
            if (journal.Attempted.Contains(token)) { receipt.Status = InventoryRewardStatus.Unconfirmed; receipt.Detail = "Previously attempted. No automatic retry because the native operation has no transaction result."; return receipt; }
            if (queue.Count >= 512 || journal.Attempted.Count >= 16384) { receipt.Status = InventoryRewardStatus.Failed; receipt.Detail = "Reward receipt or queue limit reached; no grant requested."; return receipt; }
            queue.Add(receipt);
            return receipt;
        }
        public void Pump(UObject context)
        {
            var player = World.Player(context);
            if (player == null) return;
            var inventory = UInventoryManagerComponent.GetComponent(player);
            if (inventory == null || !inventory.IsItemAssetsLoadComplete()) return;
            if (active != null)
            {
                foreach (var entry in inventory.GetInventoryItems())
                {
                    if (entry.ItemData.TypeTag.TagName.ToString().ToLower() != active.ItemTag.ToLower()) continue;
                    bool changed = true;
                    foreach (var previous in before)
                        if (previous.ItemData.SessionUID.UID == entry.ItemData.SessionUID.UID && previous.StackCount >= entry.StackCount) changed = false;
                    if (!changed) continue;
                    active.ItemId = entry.ItemData.SessionUID;
                    journal.Observed.Add(active.Token);
                    if (SaveJournal())
                    {
                        active.Status = InventoryRewardStatus.InventoryObserved;
                        active.Detail = "Matching new item/stack observed locally. Server acceptance and persistence require later verification.";
                        Log.Write("Rewards: matching inventory addition observed: " + active.ItemTag);
                    }
                    else { active.Status = InventoryRewardStatus.Unconfirmed; active.Detail = "Item observed but receipt could not be saved; grant will not be repeated automatically."; }
                    active = null; before.Clear(); return;
                }
                if (World.RealTime(context) - issuedAt >= 10)
                {
                    active.Status = InventoryRewardStatus.Unconfirmed;
                    active.Detail = "Native grant requested, but no matching inventory change observed. No automatic retry.";
                    Log.Write("Rewards: native grant remains unconfirmed: " + active.ItemTag);
                    active = null; before.Clear();
                }
                return;
            }
            if (queue.Count == 0) return;
            active = queue[0]; queue.RemoveAt(0);
            if (!usable || journal.Attempted.Count >= 16384)
            {
                active.Status = InventoryRewardStatus.Failed;
                active.Detail = "Reward receipt storage is unavailable or full; no native grant requested.";
                active = null; return;
            }
            before = inventory.GetInventoryItems();
            journal.Attempted.Add(active.Token);
            if (!SaveJournal())
            {
                active.Status = InventoryRewardStatus.Failed; active.Detail = "Cannot persist attempt receipt; no native grant requested.";
                active = null; before.Clear(); usable = false; return;
            }
            active.Status = InventoryRewardStatus.Requested; issuedAt = World.RealTime(context);
            Log.Write("Rewards: requesting native inventory addition (not yet confirmed): " + active.ItemTag);
            UActorUtil.SpawnAndAddItem(player, new FGameplayTag { TagName = active.ItemTag }, new List<FGameplayTag>());
        }
        public void LevelEnded()
        {
            if (active != null)
            {
                active.Status = InventoryRewardStatus.Unconfirmed; active.Detail = "Level ended during inventory confirmation; no automatic retry.";
                active = null; before.Clear();
            }
        }
    }
}
