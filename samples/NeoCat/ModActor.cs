using NeoRune;
using UE.Engine;
namespace NeoCat;
public class ModActor : AActor
{
    protected override void ReceiveBeginPlay()
    {
        NeoCat.Runtime.NeoCatApi.Registry(this);
        Log.Write("NeoCat: shared multiplayer library. Connection details via ntfy only; application data via Tailcat.");
    }
}
