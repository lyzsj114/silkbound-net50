using System;
using Net50.Diagnostics;
using Net50.Networking;
using Net50.World;

namespace Net50.TestKit;

public sealed class DualClientHarness : IDisposable
{
    private uint _guestSequence;
    private uint _hostResultSequence;

    public MockNetworkTransport HostTransport { get; }
    public MockNetworkTransport GuestTransport { get; }
    public EnemyAuthority HostEnemies { get; } = new();
    public EnemyAuthority GuestEnemies { get; } = new();
    public NetworkTrace Trace { get; } = new();

    public DualClientHarness(
        int oneWayLatencyMs = 25,
        int jitterMs = 3,
        int packetLossPercent = 0,
        int seed = 1337)
    {
        (HostTransport, GuestTransport) = MockNetworkTransport.CreatePair(
            oneWayLatencyMs,
            jitterMs,
            packetLossPercent,
            seed);

        HostTransport.DataReceived += OnHostData;
        GuestTransport.DataReceived += OnGuestData;
    }

    public void SeedHost(EntitySnapshot snapshot)
    {
        if (!HostEnemies.TrySeed(snapshot, out _))
            throw new InvalidOperationException("Could not seed host enemy.");

        SendSnapshot(snapshot);
    }

    public void SendSnapshot(EntitySnapshot snapshot)
    {
        var data = TestWire.SerializeSnapshot(snapshot);
        HostTransport.Send(GuestTransport.LocalPeer, data, DeliveryMethod.ReliableOrdered, NetworkChannel.Snapshot);
        Trace.Add(new TraceEntry(
            HostTransport.CurrentVirtualTimeMs,
            snapshot.Key.Value,
            snapshot.Tick,
            snapshot.AuthorityEpoch,
            "snapshot.out",
            $"hp={snapshot.Hp}"));
    }

    public CombatIntent SendGuestAttack(EntityKey entity, short damage, int reportedHp, bool claimedDead = false)
    {
        var tick = (uint)(GuestTransport.CurrentVirtualTimeMs / 16);
        var intent = new CombatIntent(
            entity,
            ++_guestSequence,
            tick,
            damage,
            reportedHp,
            claimedDead,
            1);
        var data = TestWire.SerializeIntent(intent);
        GuestTransport.Send(HostTransport.LocalPeer, data, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
        Trace.Add(new TraceEntry(
            GuestTransport.CurrentVirtualTimeMs,
            entity.Value,
            tick,
            TestWire.AuthorityEpoch,
            "intent.out",
            $"damage={damage}"));
        return intent;
    }

    public void Step(long milliseconds)
    {
        HostTransport.AdvanceTime(milliseconds);
        GuestTransport.AdvanceTime(milliseconds);
        HostTransport.Poll();
        GuestTransport.Poll();
    }

    public void Advance(int steps, long milliseconds = 16)
    {
        for (var i = 0; i < steps; i++) Step(milliseconds);
    }

    private void OnHostData(NetworkPeerId sender, byte[] data, int offset, int length)
    {
        if (!TestWire.TryDeserializeIntent(data, offset, length, out var intent)) return;

        var result = HostEnemies.ApplyIntent(intent, sender.Value, RemoteHitPolicy.LocalAuthority, TestWire.AuthorityEpoch);
        Trace.Add(new TraceEntry(
            HostTransport.CurrentVirtualTimeMs,
            intent.Entity.Value,
            intent.Tick,
            TestWire.AuthorityEpoch,
            "intent.in",
            $"accepted={result.Accepted} hp={result.Hp}"));

        var resultData = TestWire.SerializeResult(result, ++_hostResultSequence);
        HostTransport.Send(GuestTransport.LocalPeer, resultData, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
    }

    private void OnGuestData(NetworkPeerId sender, byte[] data, int offset, int length)
    {
        if (TestWire.TryDeserializeSnapshot(data, offset, length, out var snapshot))
        {
            if (!GuestEnemies.TryGet(snapshot.Key, out _))
                GuestEnemies.TrySeed(snapshot, out _);
            else
                GuestEnemies.TryApplySnapshot(snapshot, out _);

            Trace.Add(new TraceEntry(
                GuestTransport.CurrentVirtualTimeMs,
                snapshot.Key.Value,
                snapshot.Tick,
                snapshot.AuthorityEpoch,
                "snapshot.in",
                $"hp={snapshot.Hp}"));
            return;
        }

        if (!TestWire.TryDeserializeResult(data, offset, length, out var result)) return;

        var intent = new CombatIntent(
            result.Entity,
            result.Tick == 0 ? 1 : result.Tick,
            result.Tick,
            0,
            result.Hp,
            result.Dead);
        GuestEnemies.ApplyIntent(intent, sender.Value, RemoteHitPolicy.Authoritative, result.AuthorityEpoch);
        Trace.Add(new TraceEntry(
            GuestTransport.CurrentVirtualTimeMs,
            result.Entity.Value,
            result.Tick,
            result.AuthorityEpoch,
            "result.in",
            $"hp={result.Hp} dead={result.Dead}"));
    }

    public void Dispose()
    {
        HostTransport.Dispose();
        GuestTransport.Dispose();
    }
}
