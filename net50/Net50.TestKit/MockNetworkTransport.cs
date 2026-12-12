using System;
using System.Collections.Generic;
using Net50.Networking;

namespace Net50.TestKit;

public sealed class MockNetworkTransport : INetworkTransport
{
    private readonly List<QueuedPacket> _incoming = new();
    private readonly Random _random;
    private MockNetworkTransport? _peer;
    private bool _connected;

    private struct QueuedPacket
    {
        public long DeliveryTimeMs;
        public NetworkPeerId Sender;
        public DeliveryMethod Delivery;
        public NetworkChannel Channel;
        public byte[] Data;
    }

    public NetworkPeerId LocalPeer { get; }
    public bool IsConnected => _connected;
    public IReadOnlyList<NetworkPeerId> ConnectedPeers =>
        _connected && _peer != null
            ? new[] { _peer.LocalPeer }
            : Array.Empty<NetworkPeerId>();

    public int LatencyMs { get; set; }
    public int JitterMs { get; set; }
    public int PacketLossPercent { get; set; }
    public long CurrentVirtualTimeMs { get; private set; }
    public int DroppedPackets { get; private set; }
    public int SentPackets { get; private set; }
    public int DeliveredPackets { get; private set; }

    public event Action<NetworkPeerId>? PeerConnected;
    public event Action<NetworkPeerId>? PeerDisconnected;
    public event Action<NetworkPeerId, byte[], int, int>? DataReceived;

    public MockNetworkTransport(NetworkPeerId localPeer, int seed = 1337)
    {
        LocalPeer = localPeer;
        _random = new Random(seed);
    }

    public static (MockNetworkTransport Host, MockNetworkTransport Guest) CreatePair(
        int latencyMs = 0,
        int jitterMs = 0,
        int packetLossPercent = 0,
        int seed = 1337)
    {
        var host = new MockNetworkTransport(new NetworkPeerId(1, "Host"), seed)
        {
            LatencyMs = latencyMs,
            JitterMs = jitterMs,
            PacketLossPercent = packetLossPercent
        };
        var guest = new MockNetworkTransport(new NetworkPeerId(2, "Guest"), seed + 1)
        {
            LatencyMs = latencyMs,
            JitterMs = jitterMs,
            PacketLossPercent = packetLossPercent
        };

        host._peer = guest;
        guest._peer = host;
        host._connected = true;
        guest._connected = true;
        host.PeerConnected?.Invoke(guest.LocalPeer);
        guest.PeerConnected?.Invoke(host.LocalPeer);
        return (host, guest);
    }

    public bool Send(
        NetworkPeerId recipient,
        ReadOnlySpan<byte> data,
        DeliveryMethod delivery,
        NetworkChannel channel)
    {
        if (!_connected || _peer == null || recipient != _peer.LocalPeer) return false;
        if (data.Length == 0 || data.Length > 1200) return false;

        SentPackets++;
        if (delivery == DeliveryMethod.Unreliable &&
            PacketLossPercent > 0 &&
            _random.Next(0, 100) < PacketLossPercent)
        {
            DroppedPackets++;
            return true;
        }

        var jitter = JitterMs > 0 ? _random.Next(-JitterMs, JitterMs + 1) : 0;
        var deliveryTime = CurrentVirtualTimeMs + Math.Max(0, LatencyMs + jitter);
        _peer.Enqueue(new QueuedPacket
        {
            DeliveryTimeMs = deliveryTime,
            Sender = LocalPeer,
            Delivery = delivery,
            Channel = channel,
            Data = data.ToArray()
        });
        return true;
    }

    public void Poll()
    {
        if (!_connected) return;

        for (var i = 0; i < _incoming.Count;)
        {
            var packet = _incoming[i];
            if (packet.DeliveryTimeMs > CurrentVirtualTimeMs)
            {
                i++;
                continue;
            }

            _incoming.RemoveAt(i);
            DeliveredPackets++;
            DataReceived?.Invoke(packet.Sender, packet.Data, 0, packet.Data.Length);
        }
    }

    public void AdvanceTime(long milliseconds)
    {
        if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        CurrentVirtualTimeMs += milliseconds;
    }

    public void Disconnect()
    {
        if (!_connected) return;
        _connected = false;
        var peer = _peer;
        if (peer != null && peer._connected)
        {
            peer._connected = false;
            peer.PeerDisconnected?.Invoke(LocalPeer);
        }
        PeerDisconnected?.Invoke(peer?.LocalPeer ?? new NetworkPeerId(ulong.MaxValue));
    }

    private void Enqueue(QueuedPacket packet) => _incoming.Add(packet);

    public void Dispose() => Disconnect();
}
