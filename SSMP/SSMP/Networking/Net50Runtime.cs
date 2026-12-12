using System;
using System.Threading;
using Net50.Networking;
using Net50.Steam;
using Net50.World;
using SSMP.Game;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Logging;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using Steamworks;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Networking;

/// <summary>
/// Temporary runtime entry point for the net50 transport. It is intentionally
/// separate from the existing SSMP connect UI so the bridge can be tested
/// without replacing the current multiplayer path.
/// </summary>
internal static class Net50Runtime
{
    private static bool _tickSubscribed;
    private static Net50EntitySynchronizer? _synchronizer;
    private static EntityManager? _lobbyEntityManager;
    private static SaveManager? _lobbySaveManager;
    private static SaveManager? _saveManager;

    public static bool IsRunning => _synchronizer != null;

    public static string GetStatusSummary() =>
        _synchronizer == null ? "running=False" : $"running=True, {_synchronizer.GetStatusSummary()}";

    public static bool StartHost(EntityManager entityManager, SaveManager saveManager, ulong? authorityId = null)
    {
        if (!EnsureSteam()) return false;
        StopConnection();

        SteamSocketsTransport? transport = null;
        try
        {
            var localId = SteamUser.GetSteamID().m_SteamID;
            var authority = authorityId ?? localId;
            transport = new SteamSocketsTransport(new NetworkPeerId(localId, "net50-host"));
            transport.StartHost(SteamSocketsTransport.DefaultVirtualPort);
            _saveManager = saveManager;
            saveManager.IsHostingServer = true;
            _synchronizer = new Net50EntitySynchronizer(entityManager, saveManager, transport, isHost: true, authority);
            transport = null;
            SubscribeTick();
            Logger.Info($"net50 host started, steam={localId}, authority={authority}");
            return true;
        }
        catch (Exception e)
        {
            transport?.Dispose();
            Logger.Error($"net50 host failed: {e}");
            StopConnection();
            return false;
        }
    }

    public static bool StartHostLobby(EntityManager entityManager, SaveManager saveManager)
    {
        if (!EnsureSteam()) return false;
        Stop();
        _lobbyEntityManager = entityManager;
        _lobbySaveManager = saveManager;
        SteamManager.LobbyCreatedEvent += OnLobbyCreated;
        SteamManager.CreateLobby(
            SteamFriends.GetPersonaName(),
            maxPlayers: 2,
            lobbyType: ELobbyType.k_ELobbyTypeFriendsOnly);
        return true;
    }

    public static bool JoinLobby(EntityManager entityManager, SaveManager saveManager, CSteamID lobbyId)
    {
        if (!EnsureSteam() || lobbyId == CSteamID.Nil) return false;
        StopConnection();
        _lobbyEntityManager = entityManager;
        _lobbySaveManager = saveManager;
        SteamManager.LobbyJoinedEvent += OnLobbyJoined;
        SteamManager.JoinLobby(lobbyId);
        return true;
    }

    public static void OpenInviteDialog() => SteamManager.OpenInviteDialog();

    public static bool RunSteamLoopbackProbe()
    {
        if (!EnsureSteam()) return false;
        try
        {
            var localId = SteamUser.GetSteamID().m_SteamID;
            var hostPeer = new NetworkPeerId(localId, "net50-loopback-host");
            var guestPeer = new NetworkPeerId(localId ^ 1UL, "net50-loopback-guest");
            var (hostTransport, guestTransport) = SteamSocketsTransport.CreateLoopbackPair(hostPeer, guestPeer);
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
            var key = new EntityKey(0x50);
            host.SendSnapshot(new EntitySnapshot
            {
                Key = key,
                Tick = 1,
                Hp = 10,
                MaxHp = 10,
                Flags = EntityFlags.Active
            });
            host.SendFsmEvent(new FsmEvent(key, 0, 1, 0, 1, 1, FsmEventKind.StateChanged));

            for (var i = 0; i < 100 && (!snapshotSeen || !fsmSeen); i++)
            {
                host.Poll();
                guest.Poll();
                if (!snapshotSeen || !fsmSeen) Thread.Sleep(1);
            }

            Logger.Info($"net50 Steam loopback: snapshot={snapshotSeen}, fsm={fsmSeen}");
            return snapshotSeen && fsmSeen;
        }
        catch (Exception e)
        {
            Logger.Error($"net50 Steam loopback failed: {e}");
            return false;
        }
    }

    public static void RunStartupProbeIfRequested()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("NET50_LOOPBACK_ON_START"),
                "1",
                StringComparison.Ordinal))
            return;

        ThreadUtil.RunActionOnMainThread(() =>
        {
            var passed = RunSteamLoopbackProbe();
            Logger.Info($"net50 startup probe: {(passed ? "PASS" : "FAIL")}");
        });
    }

    public static bool StartClient(EntityManager entityManager, SaveManager saveManager, ulong hostSteamId)
    {
        if (!EnsureSteam()) return false;
        if (hostSteamId == 0)
        {
            Logger.Error("net50 join requires a nonzero host Steam ID.");
            return false;
        }

        StopConnection();
        SteamSocketsTransport? transport = null;
        try
        {
            var localId = SteamUser.GetSteamID().m_SteamID;
            transport = new SteamSocketsTransport(new NetworkPeerId(localId, "net50-client"));
            if (!transport.Connect(hostSteamId, SteamSocketsTransport.DefaultVirtualPort))
            {
                transport.Dispose();
                Logger.Error("net50 Steam connection request was rejected.");
                return false;
            }

            _saveManager = saveManager;
            saveManager.IsHostingServer = false;
            _synchronizer = new Net50EntitySynchronizer(entityManager, saveManager, transport, isHost: false, hostSteamId);
            transport = null;
            SubscribeTick();
            Logger.Info($"net50 client started, local={localId}, host={hostSteamId}");
            return true;
        }
        catch (Exception e)
        {
            transport?.Dispose();
            Logger.Error($"net50 client failed: {e}");
            StopConnection();
            return false;
        }
    }

    public static void Stop()
    {
        StopConnection();
        if (SteamManager.IsInLobby) SteamManager.LeaveLobby();
    }

    private static void StopConnection()
    {
        SteamManager.LobbyCreatedEvent -= OnLobbyCreated;
        SteamManager.LobbyJoinedEvent -= OnLobbyJoined;
        _lobbyEntityManager = null;
        _lobbySaveManager = null;
        if (_saveManager != null) _saveManager.IsHostingServer = false;
        _saveManager = null;
        UnsubscribeTick();
        _synchronizer?.Dispose();
        _synchronizer = null;
    }

    public static bool PublishFsmAction(
        Entity entity,
        EntityNetworkData data,
        int fsmIndex,
        int stateIndex,
        int actionIndex) =>
        _synchronizer?.PublishFsmAction(entity, data, fsmIndex, stateIndex, actionIndex) == true;

    public static bool PublishActionFinished(Entity entity, int fsmIndex, int stateIndex, int actionIndex) =>
        _synchronizer?.PublishActionFinished(entity, fsmIndex, stateIndex, actionIndex) == true;

    public static bool PublishSaveUpdate(ushort index, byte[] value, string claim, bool delta) =>
        _synchronizer?.PublishSaveUpdate(index, value, claim, delta) == true;

    private static void Tick()
    {
        try
        {
            _synchronizer?.Tick(Time.unscaledDeltaTime);
        }
        catch (Exception e)
        {
            Logger.Error($"net50 tick failed: {e}");
            Stop();
        }
    }

    private static void OnLobbyCreated(CSteamID lobbyId, string username)
    {
        SteamManager.LobbyCreatedEvent -= OnLobbyCreated;
        ThreadUtil.RunActionOnMainThread(() =>
        {
            var entityManager = _lobbyEntityManager;
            var saveManager = _lobbySaveManager;
            if (entityManager == null || saveManager == null) return;
            StartHost(entityManager, saveManager);
            Logger.Info($"net50 lobby created: {lobbyId}");
        });
    }

    private static void OnLobbyJoined(CSteamID lobbyId)
    {
        SteamManager.LobbyJoinedEvent -= OnLobbyJoined;
        ThreadUtil.RunActionOnMainThread(() =>
        {
            var entityManager = _lobbyEntityManager;
            var saveManager = _lobbySaveManager;
            if (entityManager == null || saveManager == null) return;
            StartClient(entityManager, saveManager, SteamManager.GetLobbyOwner(lobbyId).m_SteamID);
            Logger.Info($"net50 lobby joined: {lobbyId}");
        });
    }

    private static bool EnsureSteam()
    {
        if (SteamManager.IsInitialized) return true;
        Logger.Error("net50 requires Steam to be initialized.");
        return false;
    }

    private static void SubscribeTick()
    {
        if (_tickSubscribed) return;
        MonoBehaviourUtil.Instance.OnUpdateEvent += Tick;
        _tickSubscribed = true;
    }

    private static void UnsubscribeTick()
    {
        if (!_tickSubscribed) return;
        MonoBehaviourUtil.Instance.OnUpdateEvent -= Tick;
        _tickSubscribed = false;
    }
}
