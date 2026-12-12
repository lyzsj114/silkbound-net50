using Net50.Diagnostics;
using Net50.World;

namespace Net50.Tests;

public sealed class WorldTests
{
    private static EntitySnapshot Snapshot(ulong id = 7, int hp = 100, uint tick = 1)
    {
        return new EntitySnapshot
        {
            Key = new EntityKey(id),
            SceneEpoch = 1,
            AuthorityEpoch = 1,
            SceneAuthorityId = 1,
            Tick = tick,
            Revision = tick,
            Hp = hp,
            MaxHp = 100,
            Flags = EntityFlags.Active
        };
    }

    [Fact]
    public void EntityKey_IsStable_AndDifferentForDifferentPaths()
    {
        var a = EntityKey.FromPath("Bone_01", "Enemy/Child", 3, "enemy");
        var b = EntityKey.FromPath("Bone_01", "Enemy/Child", 3, "enemy");
        var c = EntityKey.FromPath("Bone_01", "Enemy/Other", 3, "enemy");

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void RemoteIntent_DuplicateSequence_AppliesOnce()
    {
        var authority = new EnemyAuthority();
        Assert.True(authority.TrySeed(Snapshot(), out _));
        var intent = new CombatIntent(new EntityKey(7), 4, 10, 20, 80, false);

        var first = authority.ApplyIntent(intent, senderId: 2, RemoteHitPolicy.LocalAuthority, authorityEpoch: 1);
        var duplicate = authority.ApplyIntent(intent, senderId: 2, RemoteHitPolicy.LocalAuthority, authorityEpoch: 1);

        Assert.True(first.Accepted);
        Assert.Equal(80, first.Hp);
        Assert.False(duplicate.Accepted);
        Assert.Equal(CombatResultReason.StaleSequence, duplicate.Reason);
    }

    [Fact]
    public void Snapshot_Cannot_Resurrect_DeadEnemy()
    {
        var authority = new EnemyAuthority();
        var dead = Snapshot(hp: 0, tick: 4);
        dead.Flags |= EntityFlags.Dead;
        Assert.True(authority.TrySeed(dead, out _));

        var live = Snapshot(hp: 50, tick: 5);
        Assert.False(authority.TryApplySnapshot(live, out _));
        Assert.True(authority.TryGet(new EntityKey(7), out var state));
        Assert.True(state.IsDead);
    }

    [Fact]
    public void WorldRevision_Rejects_Old_And_Duplicate_Events()
    {
        var ledger = new WorldRevisionLedger();
        Assert.True(ledger.TryApply("door:01", 1, 4));
        Assert.True(ledger.TryApply("door:01", 1, 5));
        Assert.False(ledger.TryApply("door:01", 1, 4));
        Assert.False(ledger.TryApply("door:01", 1, 5));
    }

    [Fact]
    public void Checksum_Changes_When_State_Changes()
    {
        var a = Snapshot();
        var b = Snapshot(hp: 99, tick: 2);
        Assert.NotEqual(StateChecksum.ForEntity(a), StateChecksum.ForEntity(b));
    }

    [Fact]
    public void Checksum_Ignores_HostLocal_Tick_Revision_And_Presentation()
    {
        var hostSnapshot = Snapshot(hp: 80, tick: 120);
        hostSnapshot.Revision = 450;
        hostSnapshot.PositionX = 10.5f;
        hostSnapshot.AnimationClipHash = 111;
        hostSnapshot.AnimationTimeMs = 50;

        var guestSnapshot = Snapshot(hp: 80, tick: 118);
        guestSnapshot.Revision = 0;
        guestSnapshot.PositionX = 10.2f;
        guestSnapshot.AnimationClipHash = 222;
        guestSnapshot.AnimationTimeMs = 15;

        Assert.Equal(StateChecksum.ForEntity(hostSnapshot), StateChecksum.ForEntity(guestSnapshot));
    }

    [Fact]
    public void FsmEventTracker_Rejects_Replay_And_Old_Sequence()
    {
        var tracker = new FsmEventTracker();
        var entity = new EntityKey(55);
        Assert.True(tracker.TryAccept(new FsmEvent(entity, 0, 1, 0, 5, 10, FsmEventKind.StateChanged)));
        Assert.False(tracker.TryAccept(new FsmEvent(entity, 0, 2, 0, 5, 11, FsmEventKind.StateChanged)));
        Assert.False(tracker.TryAccept(new FsmEvent(entity, 0, 3, 0, 4, 12, FsmEventKind.StateChanged)));
        Assert.True(tracker.TryAccept(new FsmEvent(entity, 0, 4, 0, 6, 13, FsmEventKind.StateChanged)));
    }
}
