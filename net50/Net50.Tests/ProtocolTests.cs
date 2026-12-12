using Net50.Protocol;

namespace Net50.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public void Header_RoundTrips_AllFields()
    {
        var expected = new PacketHeader(
            PacketType.CombatIntent,
            sessionEpoch: 11,
            sceneEpoch: 22,
            authorityEpoch: 33,
            sceneAuthorityId: 44,
            tick: 55,
            sequence: 66);
        var bytes = new byte[PacketHeader.Size];
        expected.Write(bytes);

        Assert.True(PacketHeader.TryRead(bytes, out var actual));
        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.SessionEpoch, actual.SessionEpoch);
        Assert.Equal(expected.SceneEpoch, actual.SceneEpoch);
        Assert.Equal(expected.AuthorityEpoch, actual.AuthorityEpoch);
        Assert.Equal(expected.SceneAuthorityId, actual.SceneAuthorityId);
        Assert.Equal(expected.Tick, actual.Tick);
        Assert.Equal(expected.Sequence, actual.Sequence);
    }

    [Fact]
    public void WriterReader_RoundTrips_VariableFields()
    {
        var writer = new PacketWriter();
        writer.WriteUInt32(42);
        writer.WriteUInt64(123456789);
        writer.WriteInt32(-7);
        writer.WriteSingle(1.25f);
        writer.WriteString("Hornet");
        writer.WriteBytes(new byte[] { 1, 2, 3 });

        var reader = new PacketReader(writer.ToArray());
        Assert.Equal(42u, reader.ReadUInt32());
        Assert.Equal(123456789ul, reader.ReadUInt64());
        Assert.Equal(-7, reader.ReadInt32());
        Assert.Equal(1.25f, reader.ReadSingle());
        Assert.Equal("Hornet", reader.ReadString());
        Assert.Equal(new byte[] { 1, 2, 3 }, reader.ReadBytes());
    }

    [Fact]
    public void CombatPacketCodec_RoundTrips()
    {
        var intent = new Net50.World.CombatIntent(
            new Net50.World.EntityKey(123),
            sequence: 7,
            tick: 42,
            damage: 12,
            reportedHp: 88,
            claimedDead: false,
            attackType: 3);

        var bytes = PacketCodec.SerializeCombatIntent(intent, 1, 2, 3, 4);
        Assert.True(PacketCodec.TryDeserializeCombatIntent(bytes, out var actual));
        Assert.Equal(intent.Entity, actual.Entity);
        Assert.Equal(intent.Sequence, actual.Sequence);
        Assert.Equal(intent.Damage, actual.Damage);
        Assert.Equal(intent.ReportedHp, actual.ReportedHp);
    }

    [Fact]
    public void FsmEventCodec_RoundTrips()
    {
        var expected = new Net50.World.FsmEvent(
            new Net50.World.EntityKey(88),
            fsmIndex: 2,
            stateId: 12,
            actionId: 7,
            sequence: 21,
            tick: 99,
            Net50.World.FsmEventKind.StateChanged,
            payloadHash: 12345,
            payload: new byte[] { 4, 5, 6 });

        var bytes = PacketCodec.SerializeFsmEvent(expected, 1, 2, 3, 4);
        Assert.True(PacketCodec.TryDeserializeFsmEvent(bytes, out var actual));
        Assert.Equal(expected.Entity, actual.Entity);
        Assert.Equal(expected.FsmIndex, actual.FsmIndex);
        Assert.Equal(expected.StateId, actual.StateId);
        Assert.Equal(expected.ActionId, actual.ActionId);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Payload, actual.Payload);
    }

    [Fact]
    public void ChecksumCodec_RoundTrips()
    {
        var entries = new[]
        {
            new Net50.World.EntityChecksum(new Net50.World.EntityKey(1), 100),
            new Net50.World.EntityChecksum(new Net50.World.EntityKey(2), 200)
        };
        var bytes = PacketCodec.SerializeStateChecksum(entries, tick: 9, 1, 2, 3, 4);
        Assert.True(PacketCodec.TryDeserializeStateChecksum(bytes, out var actual, out var tick));
        Assert.Equal(9u, tick);
        Assert.Equal(2, actual.Count);
        Assert.Equal(100ul, actual[0].Hash);
    }

    [Fact]
    public void WorldEventCodec_RoundTrips()
    {
        var worldEvent = new Net50.World.WorldEvent(
            "Bone_01:Door",
            revision: 7,
            Net50.World.WorldEventType.ValueChanged,
            new byte[] { 1, 0 });
        var bytes = PacketCodec.SerializeWorldEvent(worldEvent, 1, 2, 3, 4);
        Assert.True(PacketCodec.TryDeserializeWorldEvent(bytes, out var actual));
        Assert.Equal(worldEvent.ObjectKey, actual.ObjectKey);
        Assert.Equal(worldEvent.Revision, actual.Revision);
        Assert.Equal(worldEvent.Payload, actual.Payload);
    }

    [Fact]
    public void EntitySnapshotCodec_RoundTrips_ScaleX()
    {
        var expected = new Net50.World.EntitySnapshot
        {
            Key = new Net50.World.EntityKey(42),
            SessionEpoch = 1,
            SceneEpoch = 2,
            AuthorityEpoch = 3,
            SceneAuthorityId = 999,
            Tick = 10,
            Revision = 5,
            Hp = 75,
            MaxHp = 100,
            PositionX = 12.5f,
            PositionY = -3.25f,
            ScaleX = -1.5f,
            FsmStateId = 17,
            FsmPhase = 2,
            AnimationClipHash = 888,
            AnimationTimeMs = 240,
            Flags = Net50.World.EntityFlags.Active | Net50.World.EntityFlags.Boss
        };

        var bytes = PacketCodec.SerializeEntitySnapshot(expected);
        Assert.True(PacketCodec.TryDeserializeEntitySnapshot(bytes, out var actual));
        Assert.Equal(expected.ScaleX, actual.ScaleX);
        Assert.Equal(expected.Hp, actual.Hp);
        Assert.Equal(expected.FsmStateId, actual.FsmStateId);
        Assert.Equal(expected.Flags, actual.Flags);
    }

    [Fact]
    public void SceneLoadAndPingPongCodec_RoundTrip()
    {
        var sceneBytes = PacketCodec.SerializeSceneLoad("Bone_04_Boss", 1, 5, 6, 777);
        Assert.True(PacketCodec.TryDeserializeSceneLoad(sceneBytes, out var sceneName, out var header));
        Assert.Equal("Bone_04_Boss", sceneName);
        Assert.Equal(5u, header.SceneEpoch);
        Assert.Equal(6u, header.AuthorityEpoch);
        Assert.Equal(777ul, header.SceneAuthorityId);

        var pingBytes = PacketCodec.SerializePing(123456UL, 9, 1, 5, 6, 777);
        Assert.True(PacketCodec.TryDeserializePing(pingBytes, out var pingTs, out var pingSeq));
        Assert.Equal(123456UL, pingTs);
        Assert.Equal(9u, pingSeq);

        var pongBytes = PacketCodec.SerializePong(123456UL, 9, 1, 5, 6, 777);
        Assert.True(PacketCodec.TryDeserializePong(pongBytes, out var pongTs, out var pongSeq));
        Assert.Equal(123456UL, pongTs);
        Assert.Equal(9u, pongSeq);
    }
}
