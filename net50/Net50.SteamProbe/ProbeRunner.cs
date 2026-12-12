using System.Reflection;
using System.Runtime.InteropServices;
using Net50.Networking;
using Net50.Steam;
using Net50.World;
using Steamworks;

internal static class ProbeRunner
{
    public static int Run(Assembly steamworksAssembly, string steamApi)
    {
        NativeLibrary.SetDllImportResolver(
            steamworksAssembly,
            (name, _, _) => name == "steam_api64" ? NativeLibrary.Load(steamApi) : IntPtr.Zero);

        if (!SteamAPI.Init())
        {
            Console.Error.WriteLine("SteamAPI.Init failed. Start Steam with the game installed and try again.");
            return 3;
        }

        try
        {
            var localId = SteamUser.GetSteamID().m_SteamID;
            var (hostTransport, guestTransport) = SteamSocketsTransport.CreateLoopbackPair(
                new NetworkPeerId(localId, "probe-host"),
                new NetworkPeerId(localId ^ 1UL, "probe-guest"));
            using var host = new Net50Session(hostTransport, isHost: true);
            using var guest = new Net50Session(guestTransport, isHost: false);
            host.BeginHandshake();
            guest.BeginHandshake();
            host.EnterScene(localId);
            guest.EnterScene(localId);

            var snapshotSeen = false;
            var fsmSeen = false;
            guest.SnapshotReceived += _ => snapshotSeen = true;
            guest.FsmEventReceived += _ => fsmSeen = true;
            var entity = new EntityKey(0x5150);
            host.SendSnapshot(new EntitySnapshot
            {
                Key = entity,
                Tick = 1,
                Hp = 100,
                MaxHp = 100,
                Flags = EntityFlags.Active
            });
            host.SendFsmEvent(new FsmEvent(entity, 0, 7, 0, 1, 1, FsmEventKind.StateChanged));

            for (var i = 0; i < 200 && (!snapshotSeen || !fsmSeen); i++)
            {
                host.Poll();
                guest.Poll();
                Thread.Sleep(1);
            }

            Console.WriteLine($"steam={localId} snapshot={snapshotSeen} fsm={fsmSeen}");
            return snapshotSeen && fsmSeen ? 0 : 1;
        }
        finally
        {
            SteamAPI.Shutdown();
        }
    }
}
