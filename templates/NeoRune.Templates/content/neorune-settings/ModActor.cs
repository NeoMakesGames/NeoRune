using NeoRune;
using UE.Engine;
using UE.InputCore;

namespace MyMod;

/// <summary>
/// A mod set up from its page in the Mods tab of the game's settings (Blueprint Loader 2.0). The attributes build the
/// page; the values arrive in OnSettingChanged / OnKeybindChanged, and Blueprint Loader saves them.
/// </summary>
[ModSetting.Heading("MyMod")]
[ModSetting.Toggle("enabled", "Enabled", Default = true)]
[ModSetting.Slider("amount", "Amount", Default = 50, Min = 0, Max = 100, Step = 5)]
[ModSetting.Keybind("key", "Action key", Default = "F8")]
public class ModActor : AActor, IModSettings
{
    // The same defaults as the settings: Blueprint Loader only sends the ones the player changed.
    bool enabled = true;
    double amount = 50;
    FKey actionKey = new FKey { KeyName = "F8" };
    KeyListener? keyListener;

    protected override void ReceiveBeginPlay() => ListenToKey();

    public void OnSettingChanged(string id, string value)
    {
        if (id == "enabled") enabled = ModSettings.ToBool(value);
        else if (id == "amount") amount = ModSettings.ToNumber(value);
    }

    public void OnKeybindChanged(string id, FKey key, FKey secondaryKey)
    {
        if (id != "key") return;
        actionKey = key;
        ListenToKey();
    }

    void ListenToKey()
    {
        keyListener?.Stop();
        keyListener = Input.OnKey(this, actionKey);
        if (keyListener != null) keyListener.Pressed += OnAction;
    }

    void OnAction()
    {
        if (enabled) GameUI.Toast(this, $"MyMod: amount is {amount}");
    }
}
