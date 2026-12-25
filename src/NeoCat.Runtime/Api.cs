using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace NeoCat.Runtime
{
    /// <summary>NeoCat library API v1, shared by Blueprint and C# mods. Sessions are isolated by caller-supplied mod ID.</summary>
    [Asset("/Game/Mods/NeoCat/API")]
    public class NeoCatApi : UBlueprintFunctionLibrary
    {
        public static int Version() => 1;
        public static NeoCatSession? Open(UObject context, string mod)
        {
            var registry = Registry(context);
            return registry != null ? registry.Open(context, mod) : null;
        }
        public static void Send(UObject context, string mod, string channel, string value) => Open(context, mod)?.Send(channel, value);
        public static void Share(UObject context, string mod, string key, string value) => Open(context, mod)?.Share(key, value);
        public static void SetState(UObject context, string mod, string key, string value) => Open(context, mod)?.SetState(key, value);
        public static string Shared(UObject context, string mod, string player, string key)
        {
            var session = Open(context, mod);
            return session != null ? session.Shared(player, key) : "";
        }
        public static string State(UObject context, string mod, string key)
        {
            var session = Open(context, mod);
            return session != null ? session.State(key) : "";
        }
        public static NeoCatRegistry? Registry(UObject context)
        {
            var instance = UGameplayStatics.GetGameInstance(context);
            if (instance == null) return null;
            foreach (var kept in instance.ReferencedObjects) if (kept is NeoCatRegistry registry) { registry.EnsureTransport(context); return registry; }
            var created = UGameplayStatics.SpawnObject(Unreal.ClassOf<NeoCatRegistry>(), instance) as NeoCatRegistry;
            if (created == null) return null;
            var objects = instance.ReferencedObjects; objects.Add(created); instance.ReferencedObjects = objects;
            created.Listen();
            created.EnsureTransport(context);
            return created;
        }
    }

    public class NeoCatRegistry : UObject
    {
        public NeoCatBrowserHost? Transport;
        Dictionary<string, NeoCatSession> sessions = new Dictionary<string, NeoCatSession>();
        ModEventListener? listener;
        public void EnsureTransport(UObject context)
        {
            if (Transport == null) Transport = UGameplayStatics.SpawnObject(Unreal.ClassOf<NeoCatBrowserHost>(), this) as NeoCatBrowserHost;
            if (Transport == null) return;
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NeoCatBrowserDriver>(), out var drivers);
            if (drivers.Count == 0)
            {
                var driver = World.Spawn(context, Unreal.ClassOf<NeoCatBrowserDriver>(), new FVector()) as NeoCatBrowserDriver;
                if (driver != null) driver.Drive(Transport);
            }
        }
        public void Listen()
        {
            listener = ModEvents.Listen(this);
            if (listener != null) listener.Received += Request;
        }
        public NeoCatSession? Open(UObject context, string mod)
        {
            if (mod.Length == 0 || mod.Length > 100 || mod.Contains("\n") || mod.Contains("\t")) return null;
            if (!sessions.TryGetValue(mod, out var session) || session == null)
            {
                session = UGameplayStatics.SpawnObject(Unreal.ClassOf<NeoCatSession>(), this) as NeoCatSession;
                if (session == null) return null;
                session.ModName = mod;
                session.UseTailcat = true;
                sessions[mod] = session;
                session.Begin(context);
            }
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<NeoCatDriver>(), out var drivers);
            bool driven = false;
            foreach (var actor in drivers) if (actor is NeoCatDriver driver && driver.SessionMod == mod) driven = true;
            if (!driven)
            {
                var driver = World.Spawn(context, Unreal.ClassOf<NeoCatDriver>(), new FVector()) as NeoCatDriver;
                if (driver != null) driver.Drive(session);
            }
            return session;
        }
        void Request(string name, string frame)
        {
            if (name != NeoCatWire.Requests || frame.Length > 16000) return;
            var parts = frame.Split('\n');
            if (parts.Length != 6 || parts[0] != "1") return;
            var mod = NeoCatWire.Decode(parts[1]);
            var op = NeoCatWire.Decode(parts[2]);
            var key = NeoCatWire.Decode(parts[4]);
            var value = NeoCatWire.Decode(parts[5]);
            if (op == "open")
            {
                var opened = Open(this, mod);
                if (opened != null)
                {
                    opened.ClientStatus();
                    opened.ClientSnapshot();
                    opened.Publish("O", "", "", "1");
                }
                return;
            }
            if (!sessions.TryGetValue(mod, out var session) || session == null) return;
            if (op == "share") session.Share(key, value);
            else if (op == "send") session.Send(key, value);
            else if (op == "state") session.SetState(key, value);
            else if (op == "selftest") session.SelfTest(this);
        }
    }

    public partial class NeoCatSession
    {
        public void Publish(string kind, string from, string key, string value) =>
            ModEvents.Send(this, NeoCatWire.Events, NeoCatWire.Frame(ModName, kind, from, key, value));
        public void ClientStatus()
        {
            Publish("V", Me, string.Join("\t", Players), string.Join("\t", Peers));
            Publish("L", Leader, "", "");
            Publish("C", TailcatHost, TailcatReady ? "1" : "0", NeoCatAvailable ? "1" : "0");
        }
        public void ClientSnapshot()
        {
            foreach (var pair in mine) Publish("S", Me, pair.Key, pair.Value);
            foreach (var pair in theirs)
            {
                int at = pair.Key.IndexOf("\n");
                if (at > 0) Publish("S", pair.Key.Substring(0, at), pair.Key.Substring(at + 1), pair.Value);
            }
            foreach (var pair in state) Publish("T", Leader, pair.Key, pair.Value);
        }
    }
}
