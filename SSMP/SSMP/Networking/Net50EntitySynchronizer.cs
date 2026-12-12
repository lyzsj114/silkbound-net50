using System;
using System.Collections.Generic;
using Net50.Diagnostics;
using Net50.Networking;
using Net50.Protocol;
using Net50.World;
using SSMP.Game.Client.Entity;
using SSMP.Game.Client.Save;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Networking;

/// <summary>
/// First game-side bridge between Silkbound's entity model and the net50 session.
/// It deliberately does not replace the existing SSMP transport yet: the transport
/// selector can opt into this bridge while the old path remains available.
/// </summary>
internal sealed class Net50EntitySynchronizer : IDisposable
{
    private readonly EntityManager _entityManager;
    private readonly SaveManager? _saveManager;
    private readonly Net50Session _session;
    private readonly Dictionary<EntityKey, ushort[]> _lastFsmStates = new();
    private float _sendAccumulator;
    private float _checksumAccumulator;
    private uint _tick;
    private uint _revision;
    private uint _fsmEventSequence;
    private uint _worldRevision;
    private string _sceneName = string.Empty;
    private bool _disposed;

    public float SnapshotIntervalSeconds { get; set; } = 1f / 30f;
    public float ChecksumIntervalSeconds { get; set; } = 1f;

    public Net50EntitySynchronizer(
        EntityManager entityManager,
        SaveManager? saveManager,
        INetworkTransport transport,
        bool isHost,
        ulong sceneAuthorityId)
    {
        _entityManager = entityManager ?? throw new ArgumentNullException(nameof(entityManager));
        _saveManager = saveManager;
        _session = new Net50Session(transport, isHost);
        _session.SnapshotReceived += OnSnapshotReceived;
        _session.FsmEventReceived += OnFsmEventReceived;
        _session.StateChecksumReceived += OnStateChecksumReceived;
        _session.ResyncRequested += OnResyncRequested;
        _session.WorldEventReceived += OnWorldEventReceived;
        _session.BeginHandshake();
        _session.EnterScene(sceneAuthorityId);
        _sceneName = SceneUtil.GetCurrentSceneName();
    }

    public void Tick(float unscaledDeltaTime)
    {
        if (_disposed) return;
        var currentScene = SceneUtil.GetCurrentSceneName();
        if (!string.IsNullOrEmpty(currentScene) &&
            !string.Equals(currentScene, _sceneName, StringComparison.Ordinal))
        {
            _sceneName = currentScene;
            _lastFsmStates.Clear();
            _sendAccumulator = 0f;
            _session.EnterScene(_session.Session.SceneAuthorityId);
        }
        _session.Poll();
        if (!_session.IsHost) return;

        var delta = Mathf.Max(0f, unscaledDeltaTime);
        _tick++;
        TrackAndSendFsmEvents();
        _sendAccumulator += delta;
        if (_sendAccumulator >= SnapshotIntervalSeconds)
        {
            _sendAccumulator -= SnapshotIntervalSeconds;
            SendSnapshotsNow();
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
        if (!_session.IsHost || entity == null) return false;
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
        if (!_session.IsHost || entity == null) return false;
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
        _session.Dispose();
        _disposed = true;
    }

    private void OnSnapshotReceived(EntitySnapshot snapshot)
    {
        if (_session.IsHost) return;
        foreach (var entity in _entityManager.Net50Entities)
        {
            var local = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                snapshot.Tick,
                snapshot.Revision);
            if (local == null || local.Key != snapshot.Key) continue;
            entity.ApplyNet50Snapshot(snapshot);
            return;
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
        if (_session.IsHost) return;
        foreach (var entity in _entityManager.Net50Entities)
        {
            if (entity.CreateNet50Key() != fsmEvent.Entity) continue;
            entity.ApplyNet50FsmEvent(fsmEvent);
            return;
        }
    }

    private void SendChecksum()
    {
        var entries = new List<EntityChecksum>();
        foreach (var entity in _entityManager.Net50Entities)
        {
            var snapshot = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                _tick,
                _revision);
            if (snapshot != null)
                entries.Add(new EntityChecksum(snapshot.Key, StateChecksum.ForEntity(snapshot)));
        }
        _session.SendStateChecksum(entries, _tick);
    }

    private void OnStateChecksumReceived(IReadOnlyList<EntityChecksum> remote, uint tick)
    {
        if (_session.IsHost) return;

        var local = new Dictionary<EntityKey, ulong>();
        foreach (var entity in _entityManager.Net50Entities)
        {
            var snapshot = entity.CreateNet50Snapshot(
                _session.Session.SessionEpoch,
                _session.Session.SceneEpoch,
                _session.Session.AuthorityEpoch,
                _session.Session.SceneAuthorityId,
                tick,
                _revision);
            if (snapshot != null) local[snapshot.Key] = StateChecksum.ForEntity(snapshot);
        }

        var mismatches = 0;
        foreach (var entry in remote)
        {
            if (!local.TryGetValue(entry.Entity, out var hash) || hash != entry.Hash)
                mismatches++;
        }

        if (mismatches == 0) return;
        _lastFsmStates.Clear();
        Logger.Warn($"net50 checksum mismatch at tick {tick}: {mismatches} entity/entities");
        _session.RequestResync(tick);
    }

    private void OnWorldEventReceived(WorldEvent worldEvent, NetworkPeerId sender)
    {
        if (_session.IsHost || _saveManager == null) return;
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
        if (!_session.IsHost) return;
        _lastFsmStates.Clear();
        SendSnapshotsNow();
    }

    private void SendSnapshotsNow()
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
            if (snapshot != null) _session.SendSnapshot(snapshot, DeliveryMethod.Unreliable);
        }
    }
}
