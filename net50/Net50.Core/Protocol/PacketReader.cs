using System;
using System.Buffers.Binary;
using System.Text;

namespace Net50.Protocol;

public sealed class PacketReader
{
    private readonly byte[] _buffer;
    private readonly int _end;
    private int _position;

    public PacketReader(byte[] buffer, int offset = 0, int length = -1)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));

        _buffer = buffer;
        _position = offset;
        _end = length < 0 ? buffer.Length : checked(offset + length);
        if (_end < offset || _end > buffer.Length) throw new ArgumentOutOfRangeException(nameof(length));
    }

    public int Remaining => _end - _position;
    public int Position => _position;

    public byte ReadByte()
    {
        Ensure(1);
        return _buffer[_position++];
    }

    public ushort ReadUInt16()
    {
        Ensure(2);
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(_position, 2));
        _position += 2;
        return value;
    }

    public uint ReadUInt32()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public ulong ReadUInt64()
    {
        Ensure(8);
        var value = BinaryPrimitives.ReadUInt64LittleEndian(_buffer.AsSpan(_position, 8));
        _position += 8;
        return value;
    }

    public int ReadInt32()
    {
        Ensure(4);
        var value = BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public float ReadSingle()
    {
        Ensure(4);
        var value = BitConverter.Int32BitsToSingle(
            BinaryPrimitives.ReadInt32LittleEndian(_buffer.AsSpan(_position, 4)));
        _position += 4;
        return value;
    }

    public byte[] ReadBytes()
    {
        var length = ReadUInt16();
        Ensure(length);
        var result = new byte[length];
        Buffer.BlockCopy(_buffer, _position, result, 0, length);
        _position += length;
        return result;
    }

    public string ReadString() => Encoding.UTF8.GetString(ReadBytes());

    public PacketHeader ReadHeader()
    {
        Ensure(PacketHeader.Size);
        if (!PacketHeader.TryRead(_buffer.AsSpan(_position, PacketHeader.Size), out var header))
            throw new InvalidOperationException("Invalid packet header.");
        _position += PacketHeader.Size;
        return header;
    }

    private void Ensure(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        if (_position + bytes > _end) throw new InvalidOperationException("Packet body is truncated.");
    }
}
