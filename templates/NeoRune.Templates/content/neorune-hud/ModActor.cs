using NeoRune;
using UE.Engine;
using UE.UMG;

namespace MyMod;

/// <summary>A box in the game's HUD, under the quest tracker. The slot creates it from its class, so it builds itself.</summary>
public class StatusBox : ModWidget
{
    protected override UWidget? Build(UWidgetTree tree) =>
        Ui.Panel(tree, Ui.Text(tree, "MyMod is running", 18), Ui.Color(0, 0, 0, 0.6f), 6);
}

/// <summary>
/// Blueprint Loader spawns ModActor every time a level loads. This adds a widget to the game's HUD in every level
/// (not on the main menu, which has no HUD). Other slots: GameSlots.Minimap, GameSlots.SystemMenu (the pause menu)...
/// </summary>
public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        if (World.LevelName(this).StartsWith("Menu")) return;
        GameUI.AddToSlot(this, GameSlots.QuestTracker, Unreal.ClassOf<StatusBox>(), 0);
    }
}
