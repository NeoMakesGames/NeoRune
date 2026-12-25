using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.SlateCore;
using UE.UMG;

namespace HelloScreen;

/// <summary>
/// An empty widget class of the mod: its widget tree gets the banner as root, built in code. ScreenWidget shows it under
/// the game's UI, so the game's fades and dialogs cover it like the game's own widgets.
/// </summary>
public class BannerWidget : ScreenWidget
{
}

/// <summary>
/// Shows "NeoRune mod loaded" on screen for a few seconds after each level loads (the main menu included), so you can
/// see that a mod runs without reading its log. Use it to check your setup, or as a starting point for UI.
/// </summary>
public class ModActor : AActor
{
    const float ShowSeconds = 15f;

    BannerWidget? widget;

    protected override void ReceiveBeginPlay()
    {
        Log.Clear();
        Log.Write($"HelloScreen loaded in {World.LevelName(this)}");
        widget = UWidgetBlueprintLibrary.Create(this, Unreal.ClassOf<BannerWidget>(), World.PlayerController(this)) as BannerWidget;
        if (widget == null) { Log.Write("Could not create the widget"); return; }

        var tree = widget.WidgetTree;
        if (tree == null)
        {
            tree = UGameplayStatics.SpawnObject(Unreal.ClassOf<UWidgetTree>(), widget) as UWidgetTree;
            widget.WidgetTree = tree;
        }
        var banner = tree != null ? MakeBanner(tree) : null;
        if (tree == null || banner == null) { Log.Write("Could not build the banner"); return; }
        tree.RootWidget = banner;

        // Top centre of the screen, 40 px down (shown as soon as the player exists).
        widget.ShowAt(new FVector2D { X = 0, Y = 40 }, new FVector2D { X = 0.5, Y = 0 }, ScreenWidget.UnderGameUI);
        Timer.Start(this, nameof(Hide), ShowSeconds, loop: false);
        Log.Write("Banner shown");
    }

    UBorder? MakeBanner(UObject outer)
    {
        var banner = UGameplayStatics.SpawnObject(Unreal.ClassOf<UBorder>(), outer) as UBorder;
        var text = UGameplayStatics.SpawnObject(Unreal.ClassOf<UTextBlock>(), outer) as UTextBlock;
        if (banner == null || text == null) return null;

        text.SetFont(Ui.DefaultFont(text, 22));
        text.SetText($"NeoRune mod loaded  ({World.LevelName(this)})");
        text.SetColorAndOpacity(new FSlateColor
        {
            SpecifiedColor = new FLinearColor { R = 1, G = 0.85f, B = 0.2f, A = 1 },
            ColorUseRule = ESlateColorStylingMode.UseColor_Specified,
        });
        banner.SetBrushColor(new FLinearColor { R = 0, G = 0, B = 0, A = 0.75f });
        banner.SetPadding(new FMargin { Left = 16, Top = 8, Right = 16, Bottom = 8 });
        banner.AddChild(text);
        return banner;
    }

    void Hide() => widget?.Hide();
}
