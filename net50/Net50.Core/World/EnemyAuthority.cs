using System;
using System.Collections.Generic;

namespace Net50.World;

public sealed class EnemyAuthority
{
    private sealed class Record
    {
        public EntitySnapshot State = new();
        public uint LastSnapshotOrder;
        public uint LastLocalHitOrder;
        public uint EventOrder;
        public readonly Dictionary<ulong, uint> LastSequenceBySender = new();
    }

    private readonly Dictionary<EntityKey, Record> _records = new();

    public bool TrySeed(EntitySnapshot snapshot, out float appliedHp)
    {
        appliedHp = 0;
        if (snapshot.Key.Value == 0 || snapshot.Hp < 0) return false;

        if (!_records.TryGetValue(snapshot.Key, out var record))
        {
            record = new Record();
            _records.Add(snapshot.Key, record);
        }
        else if (IsOlder(snapshot.Tick, record.State.Tick))
        {
            return false;
        }
        else if (record.State.IsDead && !snapshot.IsDead)
        {
            return false;
        }

        record.State = snapshot.Clone();
        record.LastSnapshotOrder = ++record.EventOrder;
        appliedHp = record.State.Hp;
        return true;
    }

    public bool TryApplySnapshot(EntitySnapshot snapshot, out int resultingHp)
    {
        resultingHp = 0;
        if (snapshot.Key.Value == 0 || snapshot.Hp < 0) return false;
        if (!_records.TryGetValue(snapshot.Key, out var record)) return false;
        if (snapshot.AuthorityEpoch < record.State.AuthorityEpoch) return false;
        if (snapshot.AuthorityEpoch == record.State.AuthorityEpoch &&
            IsOlder(snapshot.Tick, record.State.Tick))
            return false;
        if (record.State.IsDead && !snapshot.IsDead) return false;

        // A snapshot generated before a local hit may lower HP or confirm death,
        // but must not visually heal the enemy while the host catches up.
        if (!snapshot.IsDead &&
            record.LastLocalHitOrder > record.LastSnapshotOrder &&
            snapshot.Hp > record.State.Hp)
            return false;

        record.State = snapshot.Clone();
        record.LastSnapshotOrder = ++record.EventOrder;
        resultingHp = record.State.Hp;
        return true;
    }

    public CombatResult ApplyIntent(
        CombatIntent intent,
        ulong senderId,
        RemoteHitPolicy policy,
        uint authorityEpoch = 0)
    {
        if (intent.Entity.Value == 0 || intent.Damage < 0)
        {
            return new CombatResult(intent.Entity, false, 0, false, intent.Tick, authorityEpoch,
                CombatResultReason.InvalidPayload);
        }

        if (!_records.TryGetValue(intent.Entity, out var record))
        {
            return new CombatResult(intent.Entity, false, 0, false, intent.Tick, authorityEpoch,
                CombatResultReason.UnknownEntity);
        }

        if (policy == RemoteHitPolicy.Deferred)
        {
            return new CombatResult(intent.Entity, false, record.State.Hp, record.State.IsDead,
                intent.Tick, authorityEpoch, CombatResultReason.Deferred);
        }

        if (intent.Sequence != 0 &&
            record.LastSequenceBySender.TryGetValue(senderId, out var lastSequence) &&
            unchecked((int)(intent.Sequence - lastSequence)) <= 0)
        {
            return new CombatResult(intent.Entity, false, record.State.Hp, record.State.IsDead,
                intent.Tick, authorityEpoch, CombatResultReason.StaleSequence);
        }

        if (intent.Sequence != 0) record.LastSequenceBySender[senderId] = intent.Sequence;

        if (record.State.IsDead)
        {
            return new CombatResult(intent.Entity, false, 0, true, intent.Tick, authorityEpoch,
                CombatResultReason.AlreadyDead);
        }

        var nextHp = policy switch
        {
            RemoteHitPolicy.Authoritative => Math.Max(0, intent.ReportedHp),
            RemoteHitPolicy.Additive => Math.Min(
                intent.ReportedHp,
                record.State.Hp - Math.Max(0, (int)intent.Damage)),
            _ => record.State.Hp - Math.Max(0, (int)intent.Damage)
        };

        if (nextHp <= 0)
        {
            record.State.Hp = 0;
            record.State.Flags |= EntityFlags.Dead;
        }
        else
        {
            // A client's claim is not enough to kill the host's enemy. If the
            // claimed damage was not lethal, it waits for host confirmation.
            record.State.Hp = policy == RemoteHitPolicy.LocalAuthority && intent.ClaimedDead
                ? 1
                : Math.Max(1, nextHp);
            record.State.Flags &= ~EntityFlags.Dead;
        }

        record.State.Tick = Math.Max(record.State.Tick, intent.Tick);
        record.State.Revision++;
        record.LastLocalHitOrder = ++record.EventOrder;

        return new CombatResult(
            intent.Entity,
            true,
            record.State.Hp,
            record.State.IsDead,
            record.State.Tick,
            authorityEpoch,
            CombatResultReason.Accepted);
    }

    public bool TryGet(EntityKey key, out EntitySnapshot snapshot)
    {
        if (_records.TryGetValue(key, out var record))
        {
            snapshot = record.State.Clone();
            return true;
        }

        snapshot = new EntitySnapshot();
        return false;
    }

    public IReadOnlyList<EntitySnapshot> GetSnapshots()
    {
        var result = new List<EntitySnapshot>(_records.Count);
        foreach (var pair in _records) result.Add(pair.Value.State.Clone());
        return result;
    }

    private static bool IsOlder(uint candidate, uint current) =>
        candidate != 0 && current != 0 && unchecked((int)(candidate - current)) < 0;
}
