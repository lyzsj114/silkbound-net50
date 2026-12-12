using System;
using System.Buffers.Binary;

namespace Net50.Protocol;

public readonly struct PacketHeader
{
    public const byte Magic = 0x4E;
    public const ushort CurrentVersion = 1;
    public const int Size = 32;

    public PacketType Type { get; }
    public uint SessionEpoch { get; }
    public uint SceneEpoch { get; }
    public uint AuthorityEpoch { get; }
    public ulong SceneAuthorityId { get; }
    public uint Tick { get; }
    public uint Sequence { get; }

    public PacketHeader(
        PacketType type,
        uint sessionEpoch,
        uint sceneEpoch,
        uint authorityEpoch,
        ulong sceneAuthorityId,
        uint tick,
        uint sequence)
    {
        Type = type;
        SessionEpoch = sessionEpoch;
        SceneEpoch = sceneEpoch;
        AuthorityEpoch = authorityEpoch;
        SceneAuthorityId = sceneAuthorityId;
        Tick = tick;
        Sequence = sequence;
    }

    public void Write(Span<byte> destination)
    {
        if (destination.Length < Size) throw new ArgumentException("Header buffer is too small.", nameof(destination));

        destination[0] = Magic;
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(1, 2), CurrentVersion);
        destination[3] = (byte)Type;
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(4, 4), SessionEpoch);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(8, 4), SceneEpoch);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(12, 4), AuthorityEpoch);
        BinaryPrimitives.WriteUInt64LittleEndian(destination.Slice(16, 8), SceneAuthorityId);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(24, 4), Tick);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(28, 4), Sequence);
    }

    public static bool TryRead(ReadOnlySpan<byte> source, out PacketHeader header)
    {
        header = default;
        if (source.Length < Size || source[0] != Magic) return false;
        if (BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(1, 2)) != CurrentVersion) return false;

        var type = (PacketType)source[3];
        if (!Enum.IsDefined(typeof(PacketType), type)) return false;

        header = new PacketHeader(
            type,
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(8, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(12, 4)),
            BinaryPrimitives.ReadUInt64LittleEndian(source.Slice(16, 8)),
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(24, 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(28, 4)));
        return true;
    }
}
