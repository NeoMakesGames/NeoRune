using NeoRune;
using UE.Engine;
using UE.InputCore;
using UE.UMG;

namespace GameUIDemo;

/// <summary>A box in the HUD, under the quest tracker. The slot creates it from its class, so it builds its own content.</summary>
public class TrackerNote : ModWidget
{
    protected override UWidget? Build(UWidgetTree tree) =>
        Ui.Panel(tree, Ui.Text(tree, "GameUIDemo: press F7", 18), Ui.Color(0, 0, 0, 0.6f), 6);
}

/// <summary>A line in the game's pause menu.</summary>
public class PauseNote : ModWidget
{
    protected override UWidget? Build(UWidgetTree tree) => Ui.Text(tree, "GameUIDemo is installed", 18);
}

/// <summary>The mod's own screen, on the game's menu layer: it takes the mouse and menu input, Esc / B closes it.</summary>
public class DemoMenu : ModMenu
{
    protected override UWidget? Build(UWidgetTree tree)
    {
        var column = Ui.Column(tree);
        if (column == null) return null;
        column.AddChildToVerticalBox(Ui.Text(tree, "A NeoRune menu", 28));
        // A picture from the Images folder next to the .csproj.
        column.AddChildToVerticalBox(Ui.Image(tree, Images.Load(this, "picture.png"), 128, 128))?.SetPadding(Ui.Margin(12));
        column.AddChildToVerticalBox(Ui.Text(tree, "Esc (B on a gamepad) closes it, like the game's own screens.", 18));
        // WithSounds: the game's own click and hover sounds.
        var close = WithSounds(Ui.Button(tree, "Close", 20));
        if (close != null)
        {
            close.OnClicked += Close;
            column.AddChildToVerticalBox(close)?.SetPadding(Ui.Margin(12));
        }
        // In the middle of the screen, 420 wide.
        return Ui.Center(tree, Ui.Panel(tree, column, Ui.Color(0, 0, 0, 0.85f), 24), 420);
    }
}

/// <summary>
/// Adds to the game's own UI: a note under the quest tracker and in the pause menu, and a menu on F7 (in a level).
/// </summary>
public class ModActor : AActor
{
    KeyListener? menuKey;

    protected override void ReceiveBeginPlay()
    {
        if (World.LevelName(this).StartsWith("Menu")) return;
        GameUI.AddToSlot(this, GameSlots.QuestTracker, Unreal.ClassOf<TrackerNote>(), 0);
        GameUI.AddToSlot(this, GameSlots.SystemMenu, Unreal.ClassOf<PauseNote>(), 0);
        // F7 calls OpenMenu when it's pressed: nothing checks the key every frame.
        menuKey = Input.OnKey(this, "F7");
        if (menuKey != null) menuKey.Pressed += OpenMenu;
    }

    void OpenMenu() => GameUI.Open(this, GameLayers.InGameMenu, Unreal.ClassOf<DemoMenu>());
}
