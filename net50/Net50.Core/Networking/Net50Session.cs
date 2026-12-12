using System;
using System.Collections.Generic;
using Net50.Protocol;
using Net50.World;

namespace Net50.Networking;

/// <summary>
/// Connects the transport, session epoch filter and packet codec. Game-specific
/// adapters subscribe to the events and translate Unity entities to snapshots.
/// </summary>
public sealed class Net50Session : IDisposable
{
    private readonly INetworkTransport _transport;
    private readonly FsmEventTracker _fsmEventTracker = new();
    private readonly WorldRevisionLedger _worldEvents = new();
    private bool _disposed;

    public SessionStateMachine Session { get; } = new();
    public INetworkTransport Transport => _transport;
    public bool IsHost { get; }

    public event Action<EntitySnapshot>? SnapshotReceived;
    public event Action<FsmEvent>? FsmEventReceived;
    public event Action<IReadOnlyList<EntityChecksum>, uint>? StateChecksumReceived;
    public event Action? ResyncRequested;
    public event Action<WorldEvent, NetworkPeerId>? WorldEventReceived;
    public event Action<CombatIntent>? CombatIntentReceived;
    public event Action<CombatResult>? CombatResultReceived;
    public event Action<NetworkPeerId>? PeerConnected;
    public event Action<NetworkPeerId>? PeerDisconnected;

    public Net50Session(INetworkTransport transport, bool isHost)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        IsHost = isHost;
        _transport.DataReceived += OnDataReceived;
        _transport.PeerConnected += OnPeerConnected;
        _transport.PeerDisconnected += OnPeerDisconnected;
    }

    public void BeginHandshake()
    {
        _fsmEventTracker.Clear();
        _worldEvents.Clear();
        Session.BeginConnect();
        Session.BeginHandshake();
    }

    public void EnterScene(ulong sceneAuthorityId)
    {
        _fsmEventTracker.Clear();
        Session.EnterScene(sceneAuthorityId);
        Session.BeginFullSnapshot();
        Session.MarkReady();
        Session.BeginPlaying();
    }

    public bool SendSnapshot(EntitySnapshot snapshot, DeliveryMethod delivery = DeliveryMethod.Unreliable)
    {
        if (!Session.IsConnectedPhase || !IsHost) return false;
        snapshot.SessionEpoch = Session.SessionEpoch;
        snapshot.SceneEpoch = Session.SceneEpoch;
        snapshot.AuthorityEpoch = Session.AuthorityEpoch;
        snapshot.SceneAuthorityId = Session.SceneAuthorityId;
        var data = PacketCodec.SerializeEntitySnapshot(snapshot);
        return Broadcast(data, delivery, NetworkChannel.Snapshot);
    }

    public bool SendCombatIntent(CombatIntent intent)
    {
        if (!Session.IsConnectedPhase || IsHost) return false;
        var data = PacketCodec.SerializeCombatIntent(
            intent,
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.AuthorityEpoch,
            Session.SceneAuthorityId);
        return Broadcast(data, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
    }

    public bool SendFsmEvent(FsmEvent fsmEvent)
    {
        if (!Session.IsConnectedPhase || !IsHost) return false;
        var data = PacketCodec.SerializeFsmEvent(
            fsmEvent,
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.AuthorityEpoch,
            Session.SceneAuthorityId);
        return Broadcast(data, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
    }

    public bool SendStateChecksum(IReadOnlyList<EntityChecksum> entries, uint tick)
    {
        if (!Session.IsConnectedPhase || !IsHost) return false;
        var data = PacketCodec.SerializeStateChecksum(
            entries,
            tick,
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.AuthorityEpoch,
            Session.SceneAuthorityId);
        return Broadcast(data, DeliveryMethod.Unreliable, NetworkChannel.Checksum);
    }

    public bool SendWorldEvent(WorldEvent worldEvent)
    {
        if (!Session.IsConnectedPhase || !IsHost) return false;
        var data = PacketCodec.SerializeWorldEvent(
            worldEvent,
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.AuthorityEpoch,
            Session.SceneAuthorityId);
        return Broadcast(data, DeliveryMethod.ReliableOrdered, NetworkChannel.World);
    }

    public bool RequestResync(uint tick)
    {
        if (!Session.IsConnectedPhase || IsHost) return false;
        var data = PacketCodec.SerializeResyncRequest(
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.AuthorityEpoch,
            Session.SceneAuthorityId,
            tick);
        return Broadcast(data, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
    }

    public bool SendCombatResult(CombatResult result, uint sequence)
    {
        if (!Session.IsConnectedPhase || !IsHost) return false;
        var data = PacketCodec.SerializeCombatResult(
            result,
            Session.SessionEpoch,
            Session.SceneEpoch,
            Session.SceneAuthorityId,
            sequence);
        return Broadcast(data, DeliveryMethod.ReliableOrdered, NetworkChannel.Event);
    }

    public void Poll() => _transport.Poll();

    public void Dispose()
    {
        if (_disposed) return;
        _transport.DataReceived -= OnDataReceived;
        _transport.PeerConnected -= OnPeerConnected;
        _transport.PeerDisconnected -= OnPeerDisconnected;
        _disposed = true;
    }

    private void OnDataReceived(NetworkPeerId sender, byte[] data, int offset, int length)
    {
        if (!PacketHeader.TryRead(data.AsSpan(offset, length), out var header)) return;
        if (!Session.Accepts(header)) return;

        if (PacketCodec.TryDeserializeEntitySnapshot(data, out var snapshot, offset, length))
        {
            SnapshotReceived?.Invoke(snapshot);
            return;
        }

        if (PacketCodec.TryDeserializeFsmEvent(data, out var fsmEvent, offset, length))
        {
            if (_fsmEventTracker.TryAccept(fsmEvent))
                FsmEventReceived?.Invoke(fsmEvent);
            return;
        }

        if (PacketCodec.TryDeserializeStateChecksum(data, out var checksums, out var checksumTick, offset, length))
        {
            StateChecksumReceived?.Invoke(checksums, checksumTick);
            return;
        }

        if (PacketCodec.TryDeserializeResyncRequest(data, offset, length))
            ResyncRequested?.Invoke();

        if (PacketCodec.TryDeserializeWorldEvent(data, out var worldEvent, offset, length) &&
            _worldEvents.TryApply(worldEvent.ObjectKey, sender.Value, worldEvent.Revision))
            WorldEventReceived?.Invoke(worldEvent, sender);

        if (PacketCodec.TryDeserializeCombatIntent(data, out var intent, offset, length))
        {
            CombatIntentReceived?.Invoke(intent);
            return;
        }

        if (PacketCodec.TryDeserializeCombatResult(data, out var result, offset, length))
            CombatResultReceived?.Invoke(result);
    }

    private bool Broadcast(byte[] data, DeliveryMethod delivery, NetworkChannel channel)
    {
        var peers = _transport.ConnectedPeers;
        if (peers.Count == 0) return false;

        var accepted = true;
        for (var i = 0; i < peers.Count; i++)
            accepted &= _transport.Send(peers[i], data, delivery, channel);
        return accepted;
    }

    private void OnPeerConnected(NetworkPeerId peer) => PeerConnected?.Invoke(peer);
    private void OnPeerDisconnected(NetworkPeerId peer) => PeerDisconnected?.Invoke(peer);
}
