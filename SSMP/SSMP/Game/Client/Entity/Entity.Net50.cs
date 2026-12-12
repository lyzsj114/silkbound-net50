using System.Collections.Generic;
using Net50.World;
using SSMP.Fsm;
using SSMP.Game.Client.Entity.Component;
using SSMP.Networking.Packet;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Entity;

internal partial class Entity
{
    /// <summary>
    /// Creates the engine-neutral representation consumed by the net50 session.
    /// Gameplay-specific FSM actions still stay in the existing SSMP entity path.
    /// </summary>
    public EntitySnapshot? CreateNet50Snapshot(
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong sceneAuthorityId,
        uint tick,
        uint revision)
    {
        var host = Object.Host;
        if (host == null) return null;

        var transform = host.transform;
        var position = transform.position;
        var health = host.GetComponent<HealthManager>();
        var hp = health?.hp ?? 0;
        var dead = health != null && (health.GetIsDead() || hp <= 0);
        var stateName = _fsms.Host.Count > 0 ? _fsms.Host[0].ActiveStateName : string.Empty;
        var animator = host.GetComponent<tk2dSpriteAnimator>();
        var clip = animator?.CurrentClip;
        return new EntitySnapshot
        {
            SessionEpoch = sessionEpoch,
            SceneEpoch = sceneEpoch,
            AuthorityEpoch = authorityEpoch,
            SceneAuthorityId = sceneAuthorityId,
            Key = CreateNet50Key(),
            Tick = tick,
            Revision = revision,
            Hp = hp,
            MaxHp = health?.hp ?? hp,
            PositionX = position.x,
            PositionY = position.y,
            FsmStateId = (ushort)(StableHash.HashString(stateName) & ushort.MaxValue),
            AnimationClipHash = clip == null ? 0 : (int)(StableHash.HashString(clip.name) & int.MaxValue),
            AnimationTimeMs = clip == null ? (ushort)0 : (ushort)Mathf.Clamp((int)(animator!.clipTime * 1000f), 0, ushort.MaxValue),
            Flags = (host.activeInHierarchy ? EntityFlags.Active : EntityFlags.None) |
                    (dead ? EntityFlags.Dead : EntityFlags.None)
        };
    }

    public EntityKey CreateNet50Key()
    {
        var host = Object.Host;
        if (host == null) return new EntityKey(0);

        var root = host.transform;
        while (root.parent != null) root = root.parent;
        return EntityKey.FromPath(
            SceneUtil.GetCurrentSceneName(),
            PathUnder(root, host.transform),
            host.transform.GetSiblingIndex(),
            Type.ToString());
    }

    public byte GetNet50FsmCount() =>
        (byte)Mathf.Min(byte.MaxValue, _fsms.Host.Count);

    public ushort GetNet50FsmStateId(byte fsmIndex)
    {
        if (fsmIndex >= _fsms.Host.Count) return 0;
        return (ushort)(StableHash.HashString(_fsms.Host[fsmIndex].ActiveStateName) & ushort.MaxValue);
    }

    public void ApplyNet50FsmEvent(FsmEvent fsmEvent)
    {
        if (fsmEvent.Kind == FsmEventKind.ActionStarted && fsmEvent.Payload.Length > 0)
        {
            UpdateData(new List<EntityNetworkData>
            {
                new()
                {
                    Type = EntityComponentType.Fsm,
                    Packet = new Packet(fsmEvent.Payload)
                }
            }, alreadyInSceneUpdate: false);
            return;
        }

        if (fsmEvent.Kind == FsmEventKind.ActionFinished)
        {
            if (fsmEvent.FsmIndex >= _fsms.Client.Count) return;
            var finishedFsm = _fsms.Client[fsmEvent.FsmIndex];
            if (fsmEvent.StateId >= finishedFsm.FsmStates.Length) return;
            var finishedState = finishedFsm.FsmStates[fsmEvent.StateId];
            if (fsmEvent.ActionId >= finishedState.Actions.Length) return;
            finishedState.Actions[fsmEvent.ActionId].OnExit();
            return;
        }

        if (fsmEvent.Kind != FsmEventKind.StateChanged || fsmEvent.FsmIndex >= _fsms.Client.Count) return;

        foreach (var state in _fsms.Client[fsmEvent.FsmIndex].FsmStates)
        {
            var stateId = (ushort)(StableHash.HashString(state.Name) & ushort.MaxValue);
            if (stateId != fsmEvent.StateId) continue;
            _fsms.Client[fsmEvent.FsmIndex].SetStateAsUpdate(state.Name);
            return;
        }
    }

    /// <summary>
    /// Applies the transport-neutral presentation/health portion of a net50
    /// snapshot. The existing entity serializer remains authoritative for the
    /// per-FSM action payloads until the next integration phase.
    /// </summary>
    public void ApplyNet50Snapshot(EntitySnapshot snapshot)
    {
        var target = _isControlled ? Object.Client : Object.Host;
        if (target == null || snapshot.Key.Value == 0) return;

        var position = new Vector3(snapshot.PositionX, snapshot.PositionY, target.transform.position.z);
        if (_isControlled &&
            target.TryGetComponent<PredictiveInterpolation>(out var interpolation))
        {
            interpolation.SetNewState(position, sequenceId: snapshot.Tick);
        }
        else
        {
            target.transform.position = position;
        }

        target.SetActive(snapshot.IsActive);

        var health = target.GetComponent<HealthManager>();
        if (health != null && snapshot.Hp >= 0)
        {
            health.hp = snapshot.Hp;
        }
    }
}
