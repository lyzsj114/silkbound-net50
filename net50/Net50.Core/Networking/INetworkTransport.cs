using System;
using System.Collections.Generic;

namespace Net50.Networking;

public interface INetworkTransport : IDisposable
{
    NetworkPeerId LocalPeer { get; }
    bool IsConnected { get; }
    IReadOnlyList<NetworkPeerId> ConnectedPeers { get; }

    event Action<NetworkPeerId>? PeerConnected;
    event Action<NetworkPeerId>? PeerDisconnected;
    event Action<NetworkPeerId, byte[], int, int>? DataReceived;

    bool Send(
        NetworkPeerId recipient,
        ReadOnlySpan<byte> data,
        DeliveryMethod delivery,
        NetworkChannel channel);

    void Poll();
}
