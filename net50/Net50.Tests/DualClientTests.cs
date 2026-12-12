using Net50.TestKit;
using Net50.World;
using Net50.Networking;

namespace Net50.Tests;

public sealed class DualClientTests
{
    [Fact]
    public void GuestAttack_ReachesHostOnce_AndGuestReceivesAuthorityResult()
    {
        using var harness = new DualClientHarness(oneWayLatencyMs: 25, jitterMs: 0);
        var enemy = new EntityKey(99);
        harness.SeedHost(new EntitySnapshot
        {
            Key = enemy,
            SceneEpoch = 1,
            AuthorityEpoch = 1,
            SceneAuthorityId = 1,
            Tick = 1,
            Revision = 1,
            Hp = 100,
            MaxHp = 100,
            Flags = EntityFlags.Active
        });

        harness.SendGuestAttack(enemy, damage: 20, reportedHp: 80);
        harness.Advance(6, 16);

        Assert.True(harness.HostEnemies.TryGet(enemy, out var hostState));
        Assert.True(harness.GuestEnemies.TryGet(enemy, out var guestState));
        Assert.Equal(80, hostState.Hp);
        Assert.Equal(80, guestState.Hp);
        Assert.Contains(harness.Trace.Entries, e => e.Kind == "result.in");
    }

    [Fact]
    public void Net50Session_Routes_Snapshot_After_Epoch_Validation()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(
            latencyMs: 25,
            jitterMs: 0,
            packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true);
        using var guest = new Net50Session(guestTransport, isHost: false);
        host.BeginHandshake();
        guest.BeginHandshake();
        host.EnterScene(1);
        guest.EnterScene(1);

        EntitySnapshot? received = null;
        guest.SnapshotReceived += snapshot => received = snapshot;
        host.SendSnapshot(new EntitySnapshot
        {
            Key = new EntityKey(11),
            Tick = 2,
            Hp = 50,
            MaxHp = 100,
            Flags = EntityFlags.Active
        });
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        Assert.NotNull(received);
        Assert.Equal(50, received!.Hp);
    }

    [Fact]
    public void Net50Session_Routes_FsmEvent_After_Epoch_Validation()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(latencyMs: 25, jitterMs: 0, packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true);
        using var guest = new Net50Session(guestTransport, isHost: false);
        host.BeginHandshake();
        guest.BeginHandshake();
        host.EnterScene(1);
        guest.EnterScene(1);

        FsmEvent? received = null;
        guest.FsmEventReceived += evt => received = evt;
        host.SendFsmEvent(new FsmEvent(new EntityKey(11), 0, 9, 3, 2, 5, FsmEventKind.StateChanged));
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        Assert.True(received.HasValue);
        Assert.Equal((ushort)9, received!.Value.StateId);
        Assert.Equal(FsmEventKind.StateChanged, received.Value.Kind);
    }

    [Fact]
    public void Net50Session_Routes_ResyncRequest_To_Host()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(latencyMs: 25, jitterMs: 0, packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true);
        using var guest = new Net50Session(guestTransport, isHost: false);
        host.BeginHandshake();
        guest.BeginHandshake();
        host.EnterScene(1);
        guest.EnterScene(1);

        var requested = false;
        host.ResyncRequested += () => requested = true;
        guest.RequestResync(10);
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        hostTransport.Poll();

        Assert.True(requested);
    }

    [Fact]
    public void Net50Session_WorldEvent_Is_Idempotent_By_Revision()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(latencyMs: 25, jitterMs: 0, packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true);
        using var guest = new Net50Session(guestTransport, isHost: false);
        host.BeginHandshake();
        guest.BeginHandshake();
        host.EnterScene(1);
        guest.EnterScene(1);

        var received = 0;
        guest.WorldEventReceived += (_, _) => received++;
        var worldEvent = new WorldEvent("door:1", 3, WorldEventType.ValueChanged, new byte[] { 1 });
        host.SendWorldEvent(worldEvent);
        host.SendWorldEvent(worldEvent);
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        Assert.Equal(1, received);
    }

    [Fact]
    public void Net50Session_SceneHandshake_Converges_After_Divergent_SceneTransitions()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(latencyMs: 25, jitterMs: 0, packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true);
        using var guest = new Net50Session(guestTransport, isHost: false);
        host.BeginHandshake();
        guest.BeginHandshake();

        // Host transitions 3 times while guest only transitioned once (divergent epochs).
        host.EnterScene(1);
        host.EnterScene(1);
        host.EnterScene(1);
        guest.EnterScene(1);

        guest.SceneLoadReceived += (scene, header, _) =>
        {
            if (scene == "Boss_Arena")
                guest.AdoptScene(header.SceneEpoch, header.AuthorityEpoch, header.SceneAuthorityId);
        };

        EntitySnapshot? received = null;
        guest.SnapshotReceived += snapshot => received = snapshot;

        host.SendSceneLoad("Boss_Arena");
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        Assert.Equal(host.Session.SceneEpoch, guest.Session.SceneEpoch);
        Assert.Equal(host.Session.AuthorityEpoch, guest.Session.AuthorityEpoch);

        host.SendSnapshot(new EntitySnapshot
        {
            Key = new EntityKey(77),
            Tick = 10,
            Hp = 250,
            MaxHp = 250,
            ScaleX = -1f,
            Flags = EntityFlags.Active | EntityFlags.Boss
        });
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        Assert.NotNull(received);
        Assert.Equal(250, received!.Hp);
        Assert.Equal(-1f, received.ScaleX);
    }

    [Fact]
    public void Net50Session_PingPong_Measures_Live_Rtt()
    {
        var (hostTransport, guestTransport) = MockNetworkTransport.CreatePair(latencyMs: 25, jitterMs: 0, packetLossPercent: 0);
        using var host = new Net50Session(hostTransport, isHost: true, clockMs: () => (ulong)hostTransport.CurrentVirtualTimeMs);
        using var guest = new Net50Session(guestTransport, isHost: false, clockMs: () => (ulong)guestTransport.CurrentVirtualTimeMs);
        host.BeginHandshake();
        guest.BeginHandshake();
        host.EnterScene(1);
        guest.EnterScene(1);

        host.SendPing((ulong)hostTransport.CurrentVirtualTimeMs);

        // One-way to guest (25ms)
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        guestTransport.Poll();

        // Pong returns to host (25ms)
        hostTransport.AdvanceTime(25);
        guestTransport.AdvanceTime(25);
        hostTransport.Poll();

        Assert.Equal(50, host.LastRttMs);
    }
}
