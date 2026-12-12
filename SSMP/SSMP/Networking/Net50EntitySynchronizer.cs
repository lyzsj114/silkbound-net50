using System;
using System.Collections.Generic;
using System.Diagnostics;
using Net50.Diagnostics;
using Net50.Networking;
using Net50.Protocol;
using Net50.Steam;
using Net50.World;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Networking;

/// <summary>
/// Game-side bridge between Silkbound's entity model and the net50 session.
/// Coordinates scene-epoch handshakes, cached entity lookups, host-authoritative
/// EnemyAuthority combat intents, adaptive tick rates, and local-first degradation.
/// </summary>
internal sealed class Net50EntitySynchronizer : IDisposable
{
    private const int MaxChecksumEntriesPerPacket = 64;
    private const float PingIntervalSeconds = 0.5f;
    private const float ResyncCooldownSeconds = 1.0f;
    private const float DegradationSilenceThresholdSeconds = 0.5f;

    private readonly EntityManager _entityManager;
    private readonly SaveManager? _saveManager;
    private readonly INetworkTransport _transport;
    private readonly Net50Session _session;
    private readonly AdaptiveTickRate _adaptiveTickRate = new(defaultHz: 30f, minHz: 15f, maxHz: 60f);
    private readonly Dictionary<EntityKey, Entity> _entityByKey = new();
    private readonly Dictionary<EntityKey, ushort[]> _lastFsmStates = new();
    private readonly Dictionary<EntityKey, int> _guestLastObservedHp = new();
    private EnemyAuthority _enemies = new();

    private float _elapsedSeconds;
    private float _sendAccumulator;
    private float _checksumAccumulator;
    private float _pingAccumulator;
    private float _lastResyncRequestTime = float.NegativeInfinity;
    private float _timeSinceLastRemotePacket;
    private uint _tick;
    private uint _revision;
    private uint _fsmEventSequence;
    private uint _combatSequence;
    private uint _worldRevision;
    private int _lastEntityCount = -1;

    private string _sceneName = string.Empty;
    private string _remoteSceneName = string.Empty;
    private uint _pendingHostSceneEpoch;
    private uint _pendingHostAuthorityEpoch;
    private ulong _pendingHostAuthorityId;
    private bool _inSharedScene;
    private bool _isDegraded;
    private bool _disposed;

    public float ChecksumIntervalSeconds { get; set; } = 1f;
    public bool IsInSharedScene => _inSharedScene;
    public bool IsDegraded => _isDegraded;

    public string GetStatusSummary() =>
        $"role={(_session.IsHost ? "host" : "guest")}, scene={_sceneName}, remoteScene={_remoteSceneName}, " +
        $"shared={_inSharedScene}, epoch={_session.Session.SceneEpoch}/{_session.Session.AuthorityEpoch}, " +
        $"rttMs={_session.LastRttMs}, jitterMs={_session.SmoothedJitterMs}, hz={_adaptiveTickRate.CurrentHz:F1}, degraded={_isDegraded}";

    public Net50EntitySynchronizer(
        EntityManager entityManager,
        SaveManager? saveManager,
        INetworkTransport transport,
        bool isHost,
        ulong sceneAuthorityId)
    {
        _entityManager = entityManager ?? throw new ArgumentNullException(nameof(entityManager));
        _saveManager = saveManager;
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _session = new Net50Session(transport, isHost);
        _session.SnapshotReceived += OnSnapshotReceived;
        _session.FsmEventReceived += OnFsmEventReceived;
        _session.StateChecksumReceived += OnStateChecksumReceived;
        _session.ResyncRequested += OnResyncRequested;
        _session.WorldEventReceived += OnWorldEventReceived;
        _session.CombatIntentReceived += OnCombatIntentReceived;
        _session.CombatResultReceived += OnCombatResultReceived;
        _session.SceneLoadReceived += OnSceneLoadReceived;
        _session.PeerConnected += OnPeerConnected;
        _session.BeginHandshake();
        _session.EnterScene(sceneAuthorityId);
        _sceneName = SceneUtil.GetCurrentSceneName();
        _session.SendSceneLoad(_sceneName);
    }

    public void Tick(float unscaledDeltaTime)
    {
        if (_disposed) return;

        var delta = Mathf.Max(0f, unscaledDeltaTime);
        _elapsedSeconds += delta;

        var currentScene = SceneUtil.GetCurrentSceneName();
        if (!string.IsNullOrEmpty(currentScene) &&
            !string.Equals(currentScene, _sceneName, StringComparison.Ordinal))
        {
            HandleLocalSceneChange(currentScene);
        }

        _session.Poll();
        UpdateNetworkHealth(delta);

        if (!_session.IsHost)
        {
            if (_inSharedScene && !_isDegraded)
            {
                PollGuestLocalDamage();
            }
            return;
        }

        if (!_inSharedScene) return;

        _tick++;
        TrackAndSendFsmEvents();
        _sendAccumulator += delta;
        var interval = _adaptiveTickRate.CurrentInterval;
        if (_sendAccumulator >= interval)
        {
            _sendAccumulator = System.Math.Min(_sendAccumulator - interval, interval);
            SendSnapshotsNow(DeliveryMethod.Unreliable);
        }

        _checksumAccumulator += delta;
        if (_checksumAccumulator >= ChecksumIntervalSeconds)
        {
            _checksumAccumulator -= ChecksumIntervalSeconds;
            SendChecksum();
        }
    }

    public bool PublishFsmAction(
        Entity entity,
        EntityNetworkData data,
        int fsmIndex,
        int stateIndex,
        int actionIndex)
    {
        if (!_session.IsHost || !_inSharedScene || entity == null) return false;
        var key = entity.CreateNet50Key();
        if (key.Value == 0) return false;

        var payload = data.Packet.ToArray();
        return _session.SendFsmEvent(new FsmEvent(
            key,
            (byte)Mathf.Clamp(fsmIndex, 0, byte.MaxValue),
            (ushort)Mathf.Clamp(stateIndex, 0, ushort.MaxValue),
            (ushort)Mathf.Clamp(actionIndex, 0, ushort.MaxValue),
            ++_fsmEventSequence,
            _tick,
            FsmEventKind.ActionStarted,
            (int)(StableHash.HashBytes(payload) & int.MaxValue),
            payload));
    }

    public bool PublishActionFinished(Entity entity, int fsmIndex, int stateIndex, int actionIndex)
    {
        if (!_session.IsHost || !_inSharedScene || entity == null) return false;
        var key = entity.CreateNet50Key();
        if (key.Value == 0) return false;
        return _session.SendFsmEvent(new FsmEvent(
            key,
            (byte)Mathf.Clamp(fsmIndex, 0, byte.MaxValue),
            (ushort)Mathf.Clamp(stateIndex, 0, ushort.MaxValue),
            (ushort)Mathf.Clamp(actionIndex, 0, ushort.MaxValue),
            ++_fsmEventSequence,
            _tick,
            FsmEventKind.ActionFinished));
    }

    public bool PublishSaveUpdate(ushort index, byte[] value, string claim, bool delta)
    {
        if (!_session.IsHost) return false;
        var writer = new PacketWriter();
        writer.WriteString(claim);
        writer.WriteByte(delta ? (byte)1 : (byte)0);
        writer.WriteBytes(value);
        return _session.SendWorldEvent(new WorldEvent(
            $"save:{index}",
            ++_worldRevision,
            WorldEventType.ValueChanged,
            writer.ToArray()));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _session.SnapshotReceived -= OnSnapshotReceived;
        _session.FsmEventReceived -= OnFsmEventReceived;
        _session.StateChecksumReceived -= OnStateChecksumReceived;
        _session.ResyncRequested -= OnResyncRequested;
        _session.WorldEventReceived -= OnWorldEventReceived;
        _session.CombatIntentReceived -= OnCombatIntentReceived;
        _session.CombatResultReceived -= OnCombatResultReceived;
        _session.SceneLoadReceived -= OnSceneLoadReceived;
        _session.PeerConnected -= OnPeerConnected;
        _session.Dispose();
        _disposed = true;
    }

    private void HandleLocalSceneChange(string currentScene)
    {
        _sceneName = currentScene;
        _entityByKey.Clear();
        _lastEntityCount = -1;
        _lastFsmStates.Clear();
        _guestLastObservedHp.Clear();
        _enemies = new EnemyAuthority();
        _sendAccumulator = 0f;
        _checksumAccumulator = 0f;
        _isDegraded = false;
        _timeSinceLastRemotePacket = 0f;

        if (_session.IsHost)
        {
            _session.EnterScene(_session.Session.SceneAuthorityId);
            _inSharedScene = string.Equals(_sceneName, _remoteSceneName, StringComparison.Ordinal);
            _session.SendSceneLoad(_sceneName);
            if (_inSharedScene)
            {
                SendSnapshotsNow(DeliveryMethod.ReliableOrdered);
            }
        }
        else
        {
            _inSharedScene = false;
            TryConvergeGuestScene();
            _session.SendSceneLoad(_sceneName);
        }
    }

    private void OnPeerConnected(NetworkPeerId peer)
    {
        _timeSinceLastRemotePacket = 0f;
        _isDegraded = false;
        _session.SendSceneLoad(_sceneName);
    }

    private void OnSceneLoadReceived(string remoteScene, PacketHeader header, NetworkPeerId sender)
    {
        _timeSinceLastRemotePacket = 0f;
        _remoteSceneName = remoteScene ?? string.Empty;

        if (_session.IsHost)
        {
            var wasShared = _inSharedScene;
            _inSharedScene = !string.IsNullOrEmpty(_sceneName) &&
                             string.Equals(_sceneName, _remoteSceneName, StringComparison.Ordinal);
            if (_inSharedScene)
            {
                // Always reply with the host's authoritative SceneEpoch/AuthorityEpoch and a full snapshot.
                _session.SendSceneLoad(_sceneName);
                _lastFsmStates.Clear();
                SendSnapshotsNow(DeliveryMethod.ReliableOrdered);
                if (!wasShared)
                {
                    Logger.Info($"net50 shared scene converged on host: {_sceneName} (epoch={_session.Session.SceneEpoch})");
                }
            }
            return;
        }

        // Guest: record host's latest scene and authoritative epochs.
        _pendingHostSceneEpoch = header.SceneEpoch;
        _pendingHostAuthorityEpoch = header.AuthorityEpoch;
        _pendingHostAuthorityId = header.SceneAuthorityId;
        TryConvergeGuestScene();
    }

    private void TryConvergeGuestScene()
    {
        if (_session.IsHost) return;

        var sameScene = !string.IsNullOrEmpty(_sceneName) &&
                        string.Equals(_sceneName, _remoteSceneName, StringComparison.Ordinal) &&
                        _pendingHostAuthorityId != 0;

        if (!sameScene)
        {
            _inSharedScene = false;
            return;
        }

        var epochsDiffer = _session.Session.SceneEpoch != _pendingHostSceneEpoch ||
                           _session.Session.AuthorityEpoch != _pendingHostAuthorityEpoch ||
                           _session.Session.SceneAuthorityId != _pendingHostAuthorityId;

        if (epochsDiffer || !_inSharedScene)
        {
            _session.AdoptScene(_pendingHostSceneEpoch, _pendingHostAuthorityEpoch, _pendingHostAuthorityId);
            _enemies = new EnemyAuthority();
            _guestLastObservedHp.Clear();
            _inSharedScene = true;
            _isDegraded = false;
            _timeSinceLastRemotePacket = 0f;
            _lastResyncRequestTime = _elapsedSeconds;
            _session.RequestResync(_tick);
            Logger.Info($"net50 shared scene converged on guest: {_sceneName} (epoch={_pendingHostSceneEpoch})");
        }
    }

    private void UpdateNetworkHealth(float delta)
    {
        _pingAccumulator += delta;
        if (_pingAccumulator >= PingIntervalSeconds)
        {
            _pingAccumulator -= PingIntervalSeconds;
            var nowMs = (ulong)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            _session.SendPing(nowMs);

            var rttMs = _session.LastRttMs;
            var lossPercent = 0;
            if (_transport is SteamSocketsTransport steamTransport &&
                steamTransport.TryGetConnectionQuality(out var steamPing, out var qualityLocal))
            {
                if (steamPing > 0) rttMs = steamPing;
                lossPercent = Mathf.Clamp(Mathf.RoundToInt((1f - qualityLocal) * 100f), 0, 100);
            }

            _adaptiveTickRate.Update(_elapsedSeconds, rttMs, lossPercent);
        }

        if (!_session.IsHost && _inSharedScene)
        {
            _timeSinceLastRemotePacket += delta;
            if (!_isDegraded && _timeSinceLastRemotePacket >= DegradationSilenceThresholdSeconds)
            {
                _isDegraded = true;
                Logger.Warn($"net50 link silent for {_timeSinceLastRemotePacket:F2}s; degrading to local-first combat");
            }
        }
    }

    private void PollGuestLocalDamage()
    {
        RefreshEntityIndexIfNeeded();
        foreach (var pair in _entityByKey)
        {
            var key = pair.Key;
            var entity = pair.Value;
            if (!entity.TryGetNet50Health(out var currentHp, out var isDead)) continue;

            if (!_guestLastObservedHp.TryGetValue(key, out var lastHp))
            {
                _guestLastObservedHp[key] = currentHp;
                continue;
            }

            if (currentHp >= lastHp)
            {
                _guestLastObservedHp[key] = currentHp;
                continue;
            }

            var damage = lastHp - currentHp;
            var claimedDead = isDead || currentHp <= 0;
            // Prioritize local responsiveness: keep hit effects/silk/hitstop locally,
            // but clamp unconfirmed lethal hits to 1 HP until the host confirms death.
            if (claimedDead)
            {
                entity.ClampLocalNonLethalHp(1);
                currentHp = 1;
            }

            _guestLastObservedHp[key] = currentHp;
            var intent = new CombatIntent(
                key,
                ++_combatSequence,
                _tick,
                (short)System.Math.Min(short.MaxValue, damage),
                currentHp,
                claimedDead);

            _enemies.ApplyIntent(intent, _transport.LocalPeer.Value, RemoteHitPolicy.LocalAuthority, _session.Session.AuthorityEpoch);
            _session.SendCombatIntent(intent);
        }
    }

    private void OnCombatIntentReceived(CombatIntent intent)
    {
        if (!_session.IsHost || !_inSharedScene) return;
        _timeSinceLastRemotePacket = 0f;

        if (!TryGetEntity(intent.Entity, out var entity)) return;

        // Ensure host authority is seeded with the entity's live HP before applying remote damage.
        if (!_enemies.TryGet(intent.Entity, out _))
        {
            var seed = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                _tick,
                _revision);
            if (seed != null) _enemies.TrySeed(seed, out _);
        }

        var result = _enemies.ApplyIntent(
            intent,
            senderId: 0,
            RemoteHitPolicy.LocalAuthority,
            _session.Session.AuthorityEpoch);

        if (result.Accepted)
        {
            entity.ApplyNet50AuthoritativeHp(result.Hp, result.Dead);
        }

        _session.SendCombatResult(result, intent.Sequence);
    }

    private void OnCombatResultReceived(CombatResult result)
    {
        if (_session.IsHost || !_inSharedScene) return;
        _timeSinceLastRemotePacket = 0f;
        _isDegraded = false;

        if (!TryGetEntity(result.Entity, out var entity)) return;

        var authoritativeIntent = new CombatIntent(
            result.Entity,
            result.Tick == 0 ? 1 : result.Tick,
            result.Tick,
            0,
            result.Hp,
            result.Dead);
        _enemies.ApplyIntent(authoritativeIntent, _session.Session.SceneAuthorityId, RemoteHitPolicy.Authoritative, result.AuthorityEpoch);

        entity.ApplyNet50AuthoritativeHp(result.Hp, result.Dead);
        _guestLastObservedHp[result.Entity] = result.Dead ? 0 : result.Hp;
    }

    private void OnSnapshotReceived(EntitySnapshot snapshot)
    {
        if (_session.IsHost || !_inSharedScene) return;
        _timeSinceLastRemotePacket = 0f;
        var recoveringFromDegradation = _isDegraded;
        _isDegraded = false;

        if (!TryGetEntity(snapshot.Key, out var entity)) return;

        // Never resurrect an entity already confirmed dead.
        if (_enemies.TryGet(snapshot.Key, out var existing) && existing.IsDead && !snapshot.IsDead)
            return;

        bool applyHealth;
        if (!_enemies.TryGet(snapshot.Key, out _))
        {
            applyHealth = _enemies.TrySeed(snapshot, out _);
        }
        else
        {
            applyHealth = _enemies.TryApplySnapshot(snapshot, out _);
        }

        entity.ApplyNet50Snapshot(snapshot, applyHealth, allowPositionSnap: !recoveringFromDegradation);
        if (applyHealth)
        {
            _guestLastObservedHp[snapshot.Key] = snapshot.IsDead ? 0 : snapshot.Hp;
        }
    }

    private void TrackAndSendFsmEvents()
    {
        foreach (var entity in _entityManager.Net50Entities)
        {
            var key = entity.CreateNet50Key();
            if (key.Value == 0) continue;

            var count = entity.GetNet50FsmCount();
            if (!_lastFsmStates.TryGetValue(key, out var states) || states.Length != count)
            {
                states = new ushort[count];
                _lastFsmStates[key] = states;
            }

            for (var i = 0; i < count; i++)
            {
                var current = entity.GetNet50FsmStateId((byte)i);
                if (current == states[i]) continue;

                states[i] = current;
                _session.SendFsmEvent(new FsmEvent(
                    key,
                    (byte)i,
                    current,
                    0,
                    ++_fsmEventSequence,
                    _tick,
                    FsmEventKind.StateChanged));
            }
        }
    }

    private void OnFsmEventReceived(FsmEvent fsmEvent)
    {
        if (_session.IsHost || !_inSharedScene) return;
        _timeSinceLastRemotePacket = 0f;
        _isDegraded = false;

        if (!TryGetEntity(fsmEvent.Entity, out var entity)) return;
        entity.ApplyNet50FsmEvent(fsmEvent);
    }

    private void SendChecksum()
    {
        var chunk = new List<EntityChecksum>(MaxChecksumEntriesPerPacket);
        foreach (var entity in _entityManager.Net50Entities)
        {
            var snapshot = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                _tick,
                _revision);
            if (snapshot == null) continue;

            chunk.Add(new EntityChecksum(snapshot.Key, StateChecksum.ForEntity(snapshot)));
            if (chunk.Count >= MaxChecksumEntriesPerPacket)
            {
                _session.SendStateChecksum(chunk, _tick);
                chunk.Clear();
            }
        }

        if (chunk.Count > 0)
        {
            _session.SendStateChecksum(chunk, _tick);
        }
    }

    private void OnStateChecksumReceived(IReadOnlyList<EntityChecksum> remote, uint tick)
    {
        if (_session.IsHost || !_inSharedScene || _isDegraded) return;
        _timeSinceLastRemotePacket = 0f;

        RefreshEntityIndexIfNeeded();
        var mismatches = 0;
        foreach (var entry in remote)
        {
            if (!_entityByKey.TryGetValue(entry.Entity, out var entity))
            {
                mismatches++;
                continue;
            }

            var snapshot = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                tick,
                _revision);
            if (snapshot == null || StateChecksum.ForEntity(snapshot) != entry.Hash)
            {
                mismatches++;
            }
        }

        if (mismatches == 0) return;
        if (_elapsedSeconds - _lastResyncRequestTime < ResyncCooldownSeconds) return;

        _lastResyncRequestTime = _elapsedSeconds;
        _lastFsmStates.Clear();
        Logger.Warn($"net50 checksum mismatch at tick {tick}: {mismatches} entity/entities");
        _session.RequestResync(tick);
    }

    private void OnWorldEventReceived(WorldEvent worldEvent, NetworkPeerId sender)
    {
        if (_session.IsHost || _saveManager == null) return;
        _timeSinceLastRemotePacket = 0f;
        if (!worldEvent.ObjectKey.StartsWith("save:", StringComparison.Ordinal) ||
            !ushort.TryParse(worldEvent.ObjectKey.AsSpan(5), out var index))
            return;

        try
        {
            var reader = new PacketReader(worldEvent.Payload);
            var claim = reader.ReadString();
            var delta = reader.ReadByte() != 0;
            var value = reader.ReadBytes();
            _saveManager.UpdateSaveWithData(new SaveUpdate
            {
                SaveDataIndex = index,
                Number = worldEvent.Revision,
                Value = value,
                Claim = claim
            });
            Logger.Debug($"net50 save update applied: index={index}, delta={delta}, bytes={value.Length}");
        }
        catch (Exception e)
        {
            Logger.Warn($"net50 save update rejected: {e.Message}");
        }
    }

    private void OnResyncRequested()
    {
        if (!_session.IsHost || !_inSharedScene) return;
        _timeSinceLastRemotePacket = 0f;
        _lastFsmStates.Clear();
        SendSnapshotsNow(DeliveryMethod.ReliableOrdered);
    }

    private void SendSnapshotsNow(DeliveryMethod delivery)
    {
        foreach (var entity in _entityManager.Net50Entities)
        {
            var snapshot = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                _tick,
                ++_revision);
            if (snapshot == null) continue;

            // Keep host's EnemyAuthority up to date with host-side HP changes.
            if (!_enemies.TryGet(snapshot.Key, out _))
                _enemies.TrySeed(snapshot, out _);
            else
                _enemies.TryApplySnapshot(snapshot, out _);

            _session.SendSnapshot(snapshot, delivery);
        }
    }

    private bool TryGetEntity(EntityKey key, out Entity entity)
    {
        RefreshEntityIndexIfNeeded();
        if (_entityByKey.TryGetValue(key, out entity!)) return true;

        // Fallback rebuild once on cache miss (e.g. dynamically spawned enemy).
        RebuildEntityIndex();
        return _entityByKey.TryGetValue(key, out entity!);
    }

    private void RefreshEntityIndexIfNeeded()
    {
        var count = _entityManager.Net50Entities.Count;
        if (count != _lastEntityCount)
        {
            RebuildEntityIndex();
        }
    }

    private void RebuildEntityIndex()
    {
        _entityByKey.Clear();
        var entities = _entityManager.Net50Entities;
        foreach (var entity in entities)
        {
            var key = entity.CreateNet50Key();
            if (key.Value != 0)
            {
                _entityByKey[key] = entity;
            }
        }
        _lastEntityCount = entities.Count;
    }
}
