using System;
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
    private const float AnimationDriftThresholdMs = 45f;
    private const float PositionSnapThreshold = 2.5f;

    private EntityKey _cachedNet50Key;
    private string? _cachedNet50KeyScene;
    private int _cachedNet50KeyInstanceId;
    private int _net50MaxHp;
    private Dictionary<int, tk2dSpriteAnimationClip>? _net50ClipCache;
    private tk2dSpriteAnimation? _net50ClipCacheLibrary;

    private GameObject? GetActiveNet50Object() =>
        _isControlled ? (Object.Client ?? Object.Host) : (Object.Host ?? Object.Client);

    private tk2dSpriteAnimator? GetActiveNet50Animator(GameObject target)
    {
        var animator = _isControlled ? (_animator.Client ?? _animator.Host) : (_animator.Host ?? _animator.Client);
        return animator != null ? animator : target.GetComponent<tk2dSpriteAnimator>();
    }

    /// <summary>
    /// Creates the engine-neutral representation consumed by the net50 session.
    /// Reads from the active local presentation object (Client when controlled, Host otherwise)
    /// so checksums on the guest inspect the real controlled entity rather than a disabled host copy.
    /// </summary>
    public EntitySnapshot? CreateNet50Snapshot(
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong sceneAuthorityId,
        uint tick,
        uint revision)
    {
        var source = GetActiveNet50Object();
        if (source == null) return null;

        var transform = source.transform;
        var position = transform.position;
        var health = source.GetComponent<HealthManager>();
        var hp = health?.hp ?? 0;
        if (hp > _net50MaxHp) _net50MaxHp = hp;
        var dead = health != null && (health.GetIsDead() || hp <= 0);

        var fsms = _isControlled ? _fsms.Client : _fsms.Host;
        var stateName = fsms.Count > 0 ? fsms[0].ActiveStateName : string.Empty;
        var animator = GetActiveNet50Animator(source);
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
            MaxHp = _net50MaxHp > 0 ? _net50MaxHp : hp,
            PositionX = position.x,
            PositionY = position.y,
            ScaleX = transform.localScale.x,
            FsmStateId = (ushort)(StableHash.HashString(stateName) & ushort.MaxValue),
            AnimationClipHash = clip == null ? 0 : (int)(StableHash.HashString(clip.name) & int.MaxValue),
            AnimationTimeMs = clip == null ? (ushort)0 : (ushort)Mathf.Clamp((int)(animator!.clipTime * 1000f), 0, ushort.MaxValue),
            Flags = (source.activeInHierarchy ? EntityFlags.Active : EntityFlags.None) |
                    (dead ? EntityFlags.Dead : EntityFlags.None)
        };
    }

    public EntityKey CreateNet50Key()
    {
        var host = Object.Host ?? Object.Client;
        if (host == null) return new EntityKey(0);

        var sceneName = SceneUtil.GetCurrentSceneName();
        var instanceId = host.GetInstanceID();
        if (_cachedNet50Key.Value != 0 &&
            _cachedNet50KeyInstanceId == instanceId &&
            string.Equals(_cachedNet50KeyScene, sceneName, StringComparison.Ordinal))
        {
            return _cachedNet50Key;
        }

        var root = host.transform;
        while (root.parent != null) root = root.parent;
        _cachedNet50Key = EntityKey.FromPath(
            sceneName,
            PathUnder(root, host.transform),
            host.transform.GetSiblingIndex(),
            Type.ToString());
        _cachedNet50KeyScene = sceneName;
        _cachedNet50KeyInstanceId = instanceId;
        return _cachedNet50Key;
    }

    public byte GetNet50FsmCount() =>
        (byte)Mathf.Min(byte.MaxValue, _fsms.Host.Count);

    public ushort GetNet50FsmStateId(byte fsmIndex)
    {
        if (fsmIndex >= _fsms.Host.Count) return 0;
        return (ushort)(StableHash.HashString(_fsms.Host[fsmIndex].ActiveStateName) & ushort.MaxValue);
    }

    public bool TryGetNet50Health(out int hp, out bool isDead)
    {
        var target = GetActiveNet50Object();
        var health = target != null ? target.GetComponent<HealthManager>() : null;
        if (health == null)
        {
            hp = 0;
            isDead = false;
            return false;
        }

        hp = health.hp;
        isDead = health.GetIsDead() || hp <= 0;
        return true;
    }

    public void ApplyNet50AuthoritativeHp(int hp, bool isDead)
    {
        var target = GetActiveNet50Object();
        if (target == null) return;

        var health = target.GetComponent<HealthManager>();
        if (health == null) return;

        if (isDead)
        {
            health.hp = 0;
            if (!health.GetIsDead())
            {
                health.Die(null, AttackTypes.Generic, true);
            }
            return;
        }

        if (!health.GetIsDead())
        {
            health.hp = System.Math.Max(0, hp);
        }
    }

    public void ClampLocalNonLethalHp(int minHp = 1)
    {
        var target = GetActiveNet50Object();
        var health = target != null ? target.GetComponent<HealthManager>() : null;
        if (health != null && !health.GetIsDead() && health.hp < minHp)
        {
            health.hp = minHp;
        }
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
    /// Applies the presentation, facing, animation, and authority-validated health
    /// portion of a net50 snapshot.
    /// </summary>
    public void ApplyNet50Snapshot(EntitySnapshot snapshot, bool applyHealth = true, bool allowPositionSnap = true)
    {
        var target = GetActiveNet50Object();
        if (target == null || snapshot.Key.Value == 0) return;

        var position = new Vector3(snapshot.PositionX, snapshot.PositionY, target.transform.position.z);
        if (_isControlled &&
            target.TryGetComponent<PredictiveInterpolation>(out var interpolation))
        {
            interpolation.SetNewState(position, sequenceId: snapshot.Tick);
        }
        else if (allowPositionSnap || Vector2.Distance(target.transform.position, position) > PositionSnapThreshold)
        {
            target.transform.position = position;
        }
        else
        {
            target.transform.position = Vector3.Lerp(target.transform.position, position, 0.35f);
        }

        if (Mathf.Abs(snapshot.ScaleX) > 0.001f)
        {
            var scale = target.transform.localScale;
            if (!Mathf.Approximately(scale.x, snapshot.ScaleX))
            {
                scale.x = snapshot.ScaleX;
                target.transform.localScale = scale;
            }
        }

        if (target.activeSelf != snapshot.IsActive)
        {
            target.SetActive(snapshot.IsActive);
        }

        ApplyNet50Animation(target, snapshot.AnimationClipHash, snapshot.AnimationTimeMs);

        if (applyHealth)
        {
            ApplyNet50AuthoritativeHp(snapshot.Hp, snapshot.IsDead);
        }
    }

    private void ApplyNet50Animation(GameObject target, int clipHash, ushort clipTimeMs)
    {
        if (clipHash == 0) return;
        var animator = GetActiveNet50Animator(target);
        if (animator == null || animator.Library == null) return;

        if (_net50ClipCache == null || !ReferenceEquals(_net50ClipCacheLibrary, animator.Library))
        {
            _net50ClipCacheLibrary = animator.Library;
            _net50ClipCache = new Dictionary<int, tk2dSpriteAnimationClip>();
            if (animator.Library.clips != null)
            {
                foreach (var c in animator.Library.clips)
                {
                    if (c == null || string.IsNullOrEmpty(c.name)) continue;
                    var hash = (int)(StableHash.HashString(c.name) & int.MaxValue);
                    _net50ClipCache[hash] = c;
                }
            }
        }

        if (!_net50ClipCache.TryGetValue(clipHash, out var desiredClip)) return;

        var targetSeconds = clipTimeMs / 1000f;
        if (!ReferenceEquals(animator.CurrentClip, desiredClip))
        {
            animator.PlayFrom(desiredClip, targetSeconds);
        }
        else if (Mathf.Abs(animator.clipTime * 1000f - clipTimeMs) > AnimationDriftThresholdMs)
        {
            animator.PlayFrom(desiredClip, targetSeconds);
        }
    }
}
