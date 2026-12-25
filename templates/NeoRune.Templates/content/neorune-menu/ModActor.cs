using NeoRune;
using UE.Engine;
using UE.UMG;

namespace MyMod;

/// <summary>The mod's own screen on the game's menu layer: it takes the mouse and menu input; Esc (B on a gamepad) closes it.</summary>
public class MyMenu : ModMenu
{
    protected override UWidget? Build(UWidgetTree tree)
    {
        var column = Ui.Column(tree);
        if (column == null) return null;
        column.AddChildToVerticalBox(Ui.Text(tree, "MyMod", 28));
        // WithSounds: the game's own click and hover sounds.
        var hello = WithSounds(Ui.Button(tree, "Say hello", 20));
        if (hello != null)
        {
            hello.OnClicked += SayHello;
            column.AddChildToVerticalBox(hello)?.SetPadding(Ui.Margin(8));
        }
        var close = WithSounds(Ui.Button(tree, "Close", 20));
        if (close != null)
        {
            close.OnClicked += Close;
            column.AddChildToVerticalBox(close)?.SetPadding(Ui.Margin(8));
        }
        // In the middle of the screen, 420 wide.
        return Ui.Center(tree, Ui.Panel(tree, column, Ui.Color(0, 0, 0, 0.85f), 24), 420);
    }

    void SayHello() => GameUI.Toast(this, "Hello from MyMod!");
}

/// <summary>Opens the menu with F7 while playing. The key calls OpenMenu when it's pressed: nothing runs every frame.</summary>
public class ModActor : AActor
{
    KeyListener? menuKey;

    protected override void ReceiveBeginPlay()
    {
        menuKey = Input.OnKey(this, "F7");
        if (menuKey != null) menuKey.Pressed += OpenMenu;
    }

    void OpenMenu() => GameUI.Open(this, GameLayers.InGameMenu, Unreal.ClassOf<MyMenu>());
}
