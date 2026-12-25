using NeoRune;
using UE.CoreUObject;
using UE.Engine;
using UE.InputCore;
using UE.SlateCore;
using UE.UMG;

namespace SettingsDemo;

public class BannerWidget : ScreenWidget
{
}

/// <summary>
/// A banner you set up from the Mods tab of the game's settings (Blueprint Loader 2.0): its text, colour, size and
/// position, whether it shows, and a key that toggles it while playing. The attributes build the settings page; the
/// values arrive in OnSettingChanged and OnKeybindChanged.
/// </summary>
[ModSetting.Heading("Banner")]
[ModSetting.Toggle("show", "Show the banner", Default = true)]
[ModSetting.TextInput("text", "Text", Default = "Hello from NeoRune!", Placeholder = "What the banner says")]
[ModSetting.Colour("colour", "Text colour", Default = "#FFD933", HexInput = true)]
[ModSetting.Slider("size", "Text size", Default = 22, Min = 12, Max = 40, Step = 1)]
[ModSetting.Select("position", "Position", "Top", "Bottom")]
[ModSetting.Heading("Controls")]
[ModSetting.Keybind("toggle_key", "Show or hide", Default = "F8", Description = "Shows or hides the banner while playing.")]
[ModSetting.EventButton("bigger", "Make it bigger", ButtonText = "+4")]
public class ModActor : AActor, IModSettings
{
    // The same defaults as the settings: Blueprint Loader only sends the ones the player changed.
    bool show = true;
    string text = "Hello from NeoRune!";
    FLinearColor colour = ModSettings.ToColour("#FFD933");
    double size = 22;
    int position;
    FKey toggleKey = new FKey { KeyName = "F8" };

    BannerWidget? widget;
    UTextBlock? label;

    protected override void ReceiveBeginPlay()
    {
        widget = UWidgetBlueprintLibrary.Create(this, Unreal.ClassOf<BannerWidget>(), World.PlayerController(this)) as BannerWidget;
        if (widget == null) return;
        var tree = widget.WidgetTree;
        if (tree == null)
        {
            tree = UGameplayStatics.SpawnObject(Unreal.ClassOf<UWidgetTree>(), widget) as UWidgetTree;
            widget.WidgetTree = tree;
        }
        var banner = tree != null ? UGameplayStatics.SpawnObject(Unreal.ClassOf<UBorder>(), tree) as UBorder : null;
        label = tree != null ? UGameplayStatics.SpawnObject(Unreal.ClassOf<UTextBlock>(), tree) as UTextBlock : null;
        if (tree == null || banner == null || label == null) return;
        banner.SetBrushColor(new FLinearColor { R = 0, G = 0, B = 0, A = 0.75f });
        banner.SetPadding(new FMargin { Left = 16, Top = 8, Right = 16, Bottom = 8 });
        banner.AddChild(label);
        tree.RootWidget = banner;
        Apply();
    }

    public void OnSettingChanged(string id, string value)
    {
        if (id == "show") show = ModSettings.ToBool(value);
        else if (id == "text") text = value;
        else if (id == "colour") colour = ModSettings.ToColour(value);
        else if (id == "size") size = ModSettings.ToNumber(value);
        else if (id == "position") position = ModSettings.ToInt(value);
        Apply();
    }

    public void OnKeybindChanged(string id, FKey key, FKey secondaryKey)
    {
        if (id == "toggle_key") toggleKey = key;
    }

    public void OnButtonPressed(string id)
    {
        if (id != "bigger") return;
        size = UKismetMathLibrary.FMin(size + 4, 40);
        Apply();
        // Saving under a setting's id changes that setting, so the slider shows the new size too.
        ModSettings.SetNumber(this, "size", size);
    }

    public void OnSettingsReset()
    {
        show = true;
        text = "Hello from NeoRune!";
        colour = ModSettings.ToColour("#FFD933");
        size = 22;
        position = 0;
        toggleKey = new FKey { KeyName = "F8" };
        Apply();
    }

    public override void ReceiveTick(float deltaSeconds)
    {
        var player = World.PlayerController(this);
        if (player == null || !player.WasInputKeyJustPressed(toggleKey)) return;
        show = !show;
        Apply();
        ModSettings.SetBool(this, "show", show);   // the toggle on the settings page follows
    }

    /// <summary>Shows the banner as the settings say.</summary>
    void Apply()
    {
        if (widget == null || label == null) return;
        if (!show) { widget.Hide(); return; }
        label.SetText(text);
        label.SetFont(Ui.DefaultFont(label, (float)size));
        label.SetColorAndOpacity(new FSlateColor { SpecifiedColor = colour, ColorUseRule = ESlateColorStylingMode.UseColor_Specified });
        // Above the game's UI, so the banner stays visible over the settings page while you change it.
        if (position == 0) widget.ShowAt(new FVector2D { X = 0, Y = 40 }, new FVector2D { X = 0.5, Y = 0 }, ScreenWidget.AboveGameUI);
        else widget.ShowAt(new FVector2D { X = 0, Y = -120 }, new FVector2D { X = 0.5, Y = 1 }, ScreenWidget.AboveGameUI);
    }
}
