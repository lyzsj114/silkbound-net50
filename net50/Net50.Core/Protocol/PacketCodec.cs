using System;
using System.Collections.Generic;
using Net50.World;

namespace Net50.Protocol;

public static class PacketCodec
{
    public static byte[] SerializeEntitySnapshot(EntitySnapshot snapshot)
    {
        var writer = new PacketWriter(128);
        writer.WriteHeader(new PacketHeader(
            PacketType.EntitySnapshot,
            sessionEpoch: snapshot.SessionEpoch,
            sceneEpoch: snapshot.SceneEpoch,
            authorityEpoch: snapshot.AuthorityEpoch,
            sceneAuthorityId: snapshot.SceneAuthorityId,
            tick: snapshot.Tick,
            sequence: snapshot.Revision));
        writer.WriteUInt64(snapshot.Key.Value);
        writer.WriteUInt32(snapshot.SceneEpoch);
        writer.WriteUInt32(snapshot.AuthorityEpoch);
        writer.WriteUInt64(snapshot.SceneAuthorityId);
        writer.WriteUInt32(snapshot.Tick);
        writer.WriteUInt32(snapshot.Revision);
        writer.WriteInt32(snapshot.Hp);
        writer.WriteInt32(snapshot.MaxHp);
        writer.WriteSingle(snapshot.PositionX);
        writer.WriteSingle(snapshot.PositionY);
        writer.WriteSingle(snapshot.ScaleX);
        writer.WriteUInt16(snapshot.FsmStateId);
        writer.WriteByte(snapshot.FsmPhase);
        writer.WriteInt32(snapshot.AnimationClipHash);
        writer.WriteUInt16(snapshot.AnimationTimeMs);
        writer.WriteUInt16((ushort)snapshot.Flags);
        return writer.ToArray();
    }

    public static bool TryDeserializeEntitySnapshot(
        byte[] data,
        out EntitySnapshot snapshot,
        int offset = 0,
        int length = -1)
    {
        snapshot = new EntitySnapshot();
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.EntitySnapshot) return false;

            snapshot = new EntitySnapshot
            {
                SessionEpoch = header.SessionEpoch,
                Key = new EntityKey(reader.ReadUInt64()),
                SceneEpoch = reader.ReadUInt32(),
                AuthorityEpoch = reader.ReadUInt32(),
                SceneAuthorityId = reader.ReadUInt64(),
                Tick = reader.ReadUInt32(),
                Revision = reader.ReadUInt32(),
                Hp = reader.ReadInt32(),
                MaxHp = reader.ReadInt32(),
                PositionX = reader.ReadSingle(),
                PositionY = reader.ReadSingle(),
                ScaleX = reader.ReadSingle(),
                FsmStateId = reader.ReadUInt16(),
                FsmPhase = reader.ReadByte(),
                AnimationClipHash = reader.ReadInt32(),
                AnimationTimeMs = reader.ReadUInt16(),
                Flags = (EntityFlags)reader.ReadUInt16()
            };
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeFsmEvent(
        FsmEvent fsmEvent,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority)
    {
        var writer = new PacketWriter(64);
        writer.WriteHeader(new PacketHeader(
            PacketType.FsmEvent,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            fsmEvent.Tick,
            fsmEvent.Sequence));
        writer.WriteUInt64(fsmEvent.Entity.Value);
        writer.WriteByte(fsmEvent.FsmIndex);
        writer.WriteUInt16(fsmEvent.StateId);
        writer.WriteUInt16(fsmEvent.ActionId);
        writer.WriteUInt32(fsmEvent.Sequence);
        writer.WriteUInt32(fsmEvent.Tick);
        writer.WriteByte((byte)fsmEvent.Kind);
        writer.WriteInt32(fsmEvent.PayloadHash);
        writer.WriteBytes(fsmEvent.Payload);
        return writer.ToArray();
    }

    public static bool TryDeserializeFsmEvent(byte[] data, out FsmEvent fsmEvent, int offset = 0, int length = -1)
    {
        fsmEvent = default;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.FsmEvent) return false;

            fsmEvent = new FsmEvent(
                new EntityKey(reader.ReadUInt64()),
                reader.ReadByte(),
                reader.ReadUInt16(),
                reader.ReadUInt16(),
                reader.ReadUInt32(),
                reader.ReadUInt32(),
                (FsmEventKind)reader.ReadByte(),
                reader.ReadInt32(),
                reader.ReadBytes());
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeStateChecksum(
        IReadOnlyList<EntityChecksum> entries,
        uint tick,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority)
    {
        var writer = new PacketWriter(32 + entries.Count * 16);
        writer.WriteHeader(new PacketHeader(
            PacketType.StateChecksum,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            tick,
            0));
        var count = Math.Min(byte.MaxValue, entries.Count);
        writer.WriteByte((byte)count);
        for (var i = 0; i < count; i++)
        {
            writer.WriteUInt64(entries[i].Entity.Value);
            writer.WriteUInt64(entries[i].Hash);
        }
        return writer.ToArray();
    }

    public static bool TryDeserializeStateChecksum(
        byte[] data,
        out List<EntityChecksum> entries,
        out uint tick,
        int offset = 0,
        int length = -1)
    {
        entries = new List<EntityChecksum>();
        tick = 0;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.StateChecksum) return false;
            tick = header.Tick;
            var count = reader.ReadByte();
            for (var i = 0; i < count; i++)
                entries.Add(new EntityChecksum(new EntityKey(reader.ReadUInt64()), reader.ReadUInt64()));
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeResyncRequest(
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority,
        uint tick)
    {
        var writer = new PacketWriter(PacketHeader.Size);
        writer.WriteHeader(new PacketHeader(
            PacketType.ResyncRequest,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            tick,
            0));
        return writer.ToArray();
    }

    public static bool TryDeserializeResyncRequest(byte[] data, int offset = 0, int length = -1)
    {
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            return header.Type == PacketType.ResyncRequest && reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeWorldEvent(
        WorldEvent worldEvent,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority)
    {
        var writer = new PacketWriter(64 + worldEvent.Payload.Length);
        writer.WriteHeader(new PacketHeader(
            PacketType.WorldEvent,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            0,
            worldEvent.Revision));
        writer.WriteString(worldEvent.ObjectKey);
        writer.WriteUInt32(worldEvent.Revision);
        writer.WriteByte((byte)worldEvent.Type);
        writer.WriteBytes(worldEvent.Payload);
        return writer.ToArray();
    }

    public static bool TryDeserializeWorldEvent(byte[] data, out WorldEvent worldEvent, int offset = 0, int length = -1)
    {
        worldEvent = default;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.WorldEvent) return false;
            worldEvent = new WorldEvent(
                reader.ReadString(),
                reader.ReadUInt32(),
                (WorldEventType)reader.ReadByte(),
                reader.ReadBytes());
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeCombatIntent(CombatIntent intent, uint sessionEpoch, uint sceneEpoch, uint authorityEpoch, ulong authority)
    {
        var writer = new PacketWriter(96);
        writer.WriteHeader(new PacketHeader(
            PacketType.CombatIntent,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            intent.Tick,
            intent.Sequence));
        writer.WriteUInt64(intent.Entity.Value);
        writer.WriteUInt32(intent.Sequence);
        writer.WriteUInt32(intent.Tick);
        writer.WriteInt32(intent.Damage);
        writer.WriteInt32(intent.ReportedHp);
        writer.WriteByte(intent.ClaimedDead ? (byte)1 : (byte)0);
        writer.WriteByte(intent.AttackType);
        writer.WriteSingle(intent.PlayerX);
        writer.WriteSingle(intent.PlayerY);
        return writer.ToArray();
    }

    public static bool TryDeserializeCombatIntent(byte[] data, out CombatIntent intent, int offset = 0, int length = -1)
    {
        intent = default;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.CombatIntent) return false;

            intent = new CombatIntent(
                new EntityKey(reader.ReadUInt64()),
                reader.ReadUInt32(),
                reader.ReadUInt32(),
                (short)reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadByte() != 0,
                reader.ReadByte(),
                reader.ReadSingle(),
                reader.ReadSingle());
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeCombatResult(
        CombatResult result,
        uint sessionEpoch,
        uint sceneEpoch,
        ulong authority,
        uint sequence)
    {
        var writer = new PacketWriter(64);
        writer.WriteHeader(new PacketHeader(
            PacketType.CombatResult,
            sessionEpoch,
            sceneEpoch,
            result.AuthorityEpoch,
            authority,
            result.Tick,
            sequence));
        writer.WriteUInt64(result.Entity.Value);
        writer.WriteByte(result.Accepted ? (byte)1 : (byte)0);
        writer.WriteInt32(result.Hp);
        writer.WriteByte(result.Dead ? (byte)1 : (byte)0);
        writer.WriteUInt32(result.Tick);
        writer.WriteUInt32(result.AuthorityEpoch);
        writer.WriteByte((byte)result.Reason);
        return writer.ToArray();
    }

    public static bool TryDeserializeCombatResult(byte[] data, out CombatResult result, int offset = 0, int length = -1)
    {
        result = default;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != PacketType.CombatResult) return false;

            result = new CombatResult(
                new EntityKey(reader.ReadUInt64()),
                reader.ReadByte() != 0,
                reader.ReadInt32(),
                reader.ReadByte() != 0,
                reader.ReadUInt32(),
                reader.ReadUInt32(),
                (CombatResultReason)reader.ReadByte());
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializeSceneLoad(
        string sceneName,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority)
    {
        var writer = new PacketWriter(64 + (sceneName?.Length ?? 0));
        writer.WriteHeader(new PacketHeader(
            PacketType.SceneLoad,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            0,
            sceneEpoch));
        writer.WriteString(sceneName ?? string.Empty);
        return writer.ToArray();
    }

    public static bool TryDeserializeSceneLoad(
        byte[] data,
        out string sceneName,
        out PacketHeader header,
        int offset = 0,
        int length = -1)
    {
        sceneName = string.Empty;
        header = default;
        try
        {
            var reader = new PacketReader(data, offset, length);
            header = reader.ReadHeader();
            if (header.Type != PacketType.SceneLoad) return false;
            sceneName = reader.ReadString();
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static byte[] SerializePing(
        ulong timestampMs,
        uint sequence,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority) =>
        SerializeHeartbeat(PacketType.Ping, timestampMs, sequence, sessionEpoch, sceneEpoch, authorityEpoch, authority);

    public static byte[] SerializePong(
        ulong timestampMs,
        uint sequence,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority) =>
        SerializeHeartbeat(PacketType.Pong, timestampMs, sequence, sessionEpoch, sceneEpoch, authorityEpoch, authority);

    public static bool TryDeserializePing(byte[] data, out ulong timestampMs, out uint sequence, int offset = 0, int length = -1) =>
        TryDeserializeHeartbeat(PacketType.Ping, data, out timestampMs, out sequence, offset, length);

    public static bool TryDeserializePong(byte[] data, out ulong timestampMs, out uint sequence, int offset = 0, int length = -1) =>
        TryDeserializeHeartbeat(PacketType.Pong, data, out timestampMs, out sequence, offset, length);

    private static byte[] SerializeHeartbeat(
        PacketType type,
        ulong timestampMs,
        uint sequence,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong authority)
    {
        var writer = new PacketWriter(PacketHeader.Size + 8);
        writer.WriteHeader(new PacketHeader(
            type,
            sessionEpoch,
            sceneEpoch,
            authorityEpoch,
            authority,
            0,
            sequence));
        writer.WriteUInt64(timestampMs);
        return writer.ToArray();
    }

    private static bool TryDeserializeHeartbeat(
        PacketType expectedType,
        byte[] data,
        out ulong timestampMs,
        out uint sequence,
        int offset,
        int length)
    {
        timestampMs = 0;
        sequence = 0;
        try
        {
            var reader = new PacketReader(data, offset, length);
            var header = reader.ReadHeader();
            if (header.Type != expectedType) return false;
            sequence = header.Sequence;
            timestampMs = reader.ReadUInt64();
            return reader.Remaining == 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
