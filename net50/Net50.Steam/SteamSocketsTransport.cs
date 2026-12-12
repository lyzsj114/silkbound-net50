using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Net50.Networking;
using Steamworks;

namespace Net50.Steam;

/// <summary>
/// SteamNetworkingSockets P2P transport for the net50 protocol.
/// The transport owns only connection and byte delivery; protocol state lives in Core.
/// </summary>
public sealed class SteamSocketsTransport : INetworkTransport
{
    public const int DefaultVirtualPort = 0;
    public const int MaxUnreliableMessageSize = 1200;
    public const int MaxReliableMessageSize = 64 * 1024;
    // Kept for backward compatibility with existing callers/tests.
    public const int MaxMessageSize = MaxUnreliableMessageSize;

    private readonly object _lock = new();
    private readonly Dictionary<HSteamNetConnection, NetworkPeerId> _peers = new();
    private readonly IntPtr[] _receiveMessages = new IntPtr[64];
    private Callback<SteamNetConnectionStatusChangedCallback_t>? _statusCallback;
    private HSteamListenSocket _listenSocket = HSteamListenSocket.Invalid;
    private HSteamNetConnection _remoteConnection = HSteamNetConnection.Invalid;
    private NetworkPeerId _remotePeer = new(ulong.MaxValue, "Unassigned");
    private bool _isHost;
    private bool _isConnected;
    private bool _disposed;

    public NetworkPeerId LocalPeer { get; }
    public bool IsConnected => _isConnected;

    public IReadOnlyList<NetworkPeerId> ConnectedPeers
    {
        get
        {
            lock (_lock)
            {
                if (_peers.Count > 0) return new List<NetworkPeerId>(_peers.Values);
                if (_isConnected && _remotePeer.Value != ulong.MaxValue) return new[] { _remotePeer };
                return Array.Empty<NetworkPeerId>();
            }
        }
    }

    public event Action<NetworkPeerId>? PeerConnected;
    public event Action<NetworkPeerId>? PeerDisconnected;
    public event Action<NetworkPeerId, byte[], int, int>? DataReceived;

    public SteamSocketsTransport(NetworkPeerId localPeer)
    {
        LocalPeer = localPeer;
    }

    public bool StartHost(int virtualPort = DefaultVirtualPort)
    {
        ThrowIfDisposed();
        if (!SteamAPI.IsSteamRunning())
            throw new InvalidOperationException("Steam is not running.");

        ResetSession();
        _isHost = true;
        _statusCallback = new Callback<SteamNetConnectionStatusChangedCallback_t>(OnStatusChanged);
        _listenSocket = SteamNetworkingSockets.CreateListenSocketP2P(
            virtualPort,
            0,
            Array.Empty<SteamNetworkingConfigValue_t>());
        if (_listenSocket == HSteamListenSocket.Invalid)
            throw new InvalidOperationException("Could not create SteamNetworkingSockets listen socket.");
        return true;
    }

    public bool Connect(ulong remoteSteamId, int virtualPort = DefaultVirtualPort)
    {
        ThrowIfDisposed();
        if (!SteamAPI.IsSteamRunning())
            throw new InvalidOperationException("Steam is not running.");
        if (remoteSteamId == 0)
            throw new ArgumentOutOfRangeException(nameof(remoteSteamId));

        ResetSession();
        _isHost = false;
        _remotePeer = new NetworkPeerId(remoteSteamId, remoteSteamId.ToString());
        _statusCallback = new Callback<SteamNetConnectionStatusChangedCallback_t>(OnStatusChanged);

        var identity = default(SteamNetworkingIdentity);
        identity.SetSteamID64(remoteSteamId);
        _remoteConnection = SteamNetworkingSockets.ConnectP2P(
            ref identity,
            virtualPort,
            0,
            Array.Empty<SteamNetworkingConfigValue_t>());
        return _remoteConnection != HSteamNetConnection.Invalid;
    }

    /// <summary>
    /// Creates a pair of connected transports inside the current Steam client.
    /// This validates the real SteamNetworkingSockets API without requiring a
    /// second Steam account or a second machine.
    /// </summary>
    public static (SteamSocketsTransport Host, SteamSocketsTransport Guest) CreateLoopbackPair(
        NetworkPeerId hostPeer,
        NetworkPeerId guestPeer)
    {
        if (!SteamAPI.IsSteamRunning())
            throw new InvalidOperationException("Steam is not running.");

        var host = new SteamSocketsTransport(hostPeer) { _isHost = true };
        var guest = new SteamSocketsTransport(guestPeer) { _isHost = false };
        var hostIdentity = default(SteamNetworkingIdentity);
        var guestIdentity = default(SteamNetworkingIdentity);
        hostIdentity.SetLocalHost();
        guestIdentity.SetLocalHost();

        if (!SteamNetworkingSockets.CreateSocketPair(
                out var hostConnection,
                out var guestConnection,
                bUseNetworkLoopback: true,
                ref hostIdentity,
                ref guestIdentity))
        {
            throw new InvalidOperationException("SteamNetworkingSockets.CreateSocketPair failed.");
        }

        host.AttachLoopback(hostConnection, guestPeer);
        guest.AttachLoopback(guestConnection, hostPeer);
        return (host, guest);
    }

    public unsafe bool Send(
        NetworkPeerId recipient,
        ReadOnlySpan<byte> data,
        DeliveryMethod delivery,
        NetworkChannel channel)
    {
        var isUnreliable = delivery == DeliveryMethod.Unreliable || delivery == DeliveryMethod.Sequenced;
        var maxSize = isUnreliable ? MaxUnreliableMessageSize : MaxReliableMessageSize;
        if (!_isConnected || data.Length == 0 || data.Length > maxSize) return false;

        var connection = FindConnection(recipient);
        if (connection == HSteamNetConnection.Invalid) return false;

        // k_nSteamNetworkingSend_UnreliableNoDelay = 5
        // k_nSteamNetworkingSend_ReliableNoNagle = 9
        var flags = isUnreliable ? 5 : 9;
        fixed (byte* pointer = data)
        {
            var result = SteamNetworkingSockets.SendMessageToConnection(
                connection,
                (IntPtr)pointer,
                (uint)data.Length,
                flags,
                out _);
            return result == EResult.k_EResultOK;
        }
    }

    public bool TryGetConnectionQuality(out int pingMs, out float connectionQualityLocal)
    {
        pingMs = 0;
        connectionQualityLocal = 1f;
        if (!_isConnected) return false;

        HSteamNetConnection connection = HSteamNetConnection.Invalid;
        lock (_lock)
        {
            foreach (var conn in _peers.Keys)
            {
                connection = conn;
                break;
            }
        }

        if (connection == HSteamNetConnection.Invalid) connection = _remoteConnection;
        if (connection == HSteamNetConnection.Invalid) return false;

        var status = default(SteamNetConnectionRealTimeStatus_t);
        var laneStatus = default(SteamNetConnectionRealTimeLaneStatus_t);
        if (SteamNetworkingSockets.GetConnectionRealTimeStatus(connection, ref status, 0, ref laneStatus) != EResult.k_EResultOK)
            return false;

        pingMs = Math.Max(0, status.m_nPing);
        connectionQualityLocal = status.m_flConnectionQualityLocal;
        return true;
    }

    public void Poll()
    {
        ThrowIfDisposed();
        if (!SteamAPI.IsSteamRunning()) return;

        SteamAPI.RunCallbacks();

        HSteamNetConnection[] connections;
        lock (_lock)
        {
            connections = new HSteamNetConnection[_peers.Count];
            _peers.Keys.CopyTo(connections, 0);
        }

        foreach (var connection in connections)
        {
            var count = SteamNetworkingSockets.ReceiveMessagesOnConnection(
                connection,
                _receiveMessages,
                _receiveMessages.Length);
            for (var i = 0; i < count; i++)
            {
                var messagePointer = _receiveMessages[i];
                try
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(messagePointer);
                    if (message.m_cbSize <= 0 || message.m_cbSize > MaxReliableMessageSize) continue;

                    var bytes = new byte[message.m_cbSize];
                    Marshal.Copy(message.m_pData, bytes, 0, bytes.Length);
                    DataReceived?.Invoke(GetPeer(connection), bytes, 0, bytes.Length);
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(messagePointer);
                }
            }
        }
    }

    public void Disconnect()
    {
        if (_disposed) return;

        lock (_lock)
        {
            foreach (var connection in _peers.Keys)
                SteamNetworkingSockets.CloseConnection(connection, 0, "net50 disconnect", false);
            _peers.Clear();
        }

        if (_remoteConnection != HSteamNetConnection.Invalid)
            SteamNetworkingSockets.CloseConnection(_remoteConnection, 0, "net50 disconnect", false);
        if (_listenSocket != HSteamListenSocket.Invalid)
            SteamNetworkingSockets.CloseListenSocket(_listenSocket);

        ResetSession();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Disconnect();
        _statusCallback?.Dispose();
        _statusCallback = null;
        _disposed = true;
    }

    private void OnStatusChanged(SteamNetConnectionStatusChangedCallback_t callback)
    {
        var connection = callback.m_hConn;
        var state = callback.m_info.m_eState;

        if (_isHost && state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting)
        {
            if (SteamNetworkingSockets.AcceptConnection(connection) != EResult.k_EResultOK)
                SteamNetworkingSockets.CloseConnection(connection, 0, "accept failed", false);
            return;
        }

        if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
        {
            var peer = PeerFromConnection(callback);
            lock (_lock) _peers[connection] = peer;
            _isConnected = true;
            if (!_isHost) _remoteConnection = connection;
            PeerConnected?.Invoke(peer);
            return;
        }

        if (state is ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer or
            ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally or
            ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_None)
        {
            NetworkPeerId? removed = null;
            lock (_lock)
            {
                if (_peers.TryGetValue(connection, out var peer))
                {
                    _peers.Remove(connection);
                    removed = peer;
                }
            }

            if (removed.HasValue) PeerDisconnected?.Invoke(removed.Value);
            _isConnected = _peers.Count > 0;
            if (!_isHost && connection == _remoteConnection) _isConnected = false;
        }
    }

    private NetworkPeerId PeerFromConnection(SteamNetConnectionStatusChangedCallback_t callback)
    {
        var steamId = callback.m_info.m_identityRemote.GetSteamID64();
        return new NetworkPeerId(steamId == 0 ? 1 : steamId, steamId.ToString());
    }

    private HSteamNetConnection FindConnection(NetworkPeerId recipient)
    {
        lock (_lock)
        {
            foreach (var pair in _peers)
                if (pair.Value.Value == recipient.Value) return pair.Key;
        }

        return !_isHost && _remotePeer.Value == recipient.Value
            ? _remoteConnection
            : HSteamNetConnection.Invalid;
    }

    private NetworkPeerId GetPeer(HSteamNetConnection connection)
    {
        lock (_lock)
        {
            if (_peers.TryGetValue(connection, out var peer)) return peer;
            return _remotePeer;
        }
    }

    private void AttachLoopback(HSteamNetConnection connection, NetworkPeerId peer)
    {
        _remoteConnection = connection;
        _remotePeer = peer;
        _isConnected = true;
        lock (_lock) _peers[connection] = peer;
    }

    private void ResetSession()
    {
        _isConnected = false;
        _listenSocket = HSteamListenSocket.Invalid;
        _remoteConnection = HSteamNetConnection.Invalid;
        _remotePeer = new NetworkPeerId(ulong.MaxValue, "Unassigned");
        lock (_lock) _peers.Clear();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SteamSocketsTransport));
    }
}
