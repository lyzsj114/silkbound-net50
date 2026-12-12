using System;
using System.Buffers.Binary;
using System.Text;

namespace Net50.Protocol;

public sealed class PacketWriter
{
    private byte[] _buffer;

    public int Position { get; private set; }

    public PacketWriter(int capacity = 256)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _buffer = new byte[capacity];
    }

    public void WriteByte(byte value)
    {
        Ensure(1);
        _buffer[Position++] = value;
    }

    public void WriteUInt16(ushort value)
    {
        Ensure(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(Position, 2), value);
        Position += 2;
    }

    public void WriteUInt32(uint value)
    {
        Ensure(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(Position, 4), value);
        Position += 4;
    }

    public void WriteUInt64(ulong value)
    {
        Ensure(8);
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.AsSpan(Position, 8), value);
        Position += 8;
    }

    public void WriteInt32(int value)
    {
        Ensure(4);
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(Position, 4), value);
        Position += 4;
    }

    public void WriteSingle(float value)
    {
        Ensure(4);
        BinaryPrimitives.WriteInt32LittleEndian(
            _buffer.AsSpan(Position, 4),
            BitConverter.SingleToInt32Bits(value));
        Position += 4;
    }

    public void WriteBytes(ReadOnlySpan<byte> value)
    {
        if (value.Length > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(value));
        WriteUInt16((ushort)value.Length);
        Ensure(value.Length);
        value.CopyTo(_buffer.AsSpan(Position));
        Position += value.Length;
    }

    public void WriteString(string? value)
    {
        value ??= string.Empty;
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteBytes(bytes);
    }

    public void WriteHeader(PacketHeader header)
    {
        Ensure(PacketHeader.Size);
        header.Write(_buffer.AsSpan(Position, PacketHeader.Size));
        Position += PacketHeader.Size;
    }

    public byte[] ToArray()
    {
        var result = new byte[Position];
        Buffer.BlockCopy(_buffer, 0, result, 0, Position);
        return result;
    }

    private void Ensure(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        if (Position + bytes <= _buffer.Length) return;

        var next = Math.Max(_buffer.Length * 2, Position + bytes);
        Array.Resize(ref _buffer, next);
    }
}
