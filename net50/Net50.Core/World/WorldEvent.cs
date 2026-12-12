using System;

namespace Net50.World;

public enum WorldEventType : byte
{
    ValueChanged = 1,
    Claim = 2,
    SaveSnapshot = 3
}

public readonly struct WorldEvent
{
    public string ObjectKey { get; }
    public uint Revision { get; }
    public WorldEventType Type { get; }
    public byte[] Payload { get; }

    public WorldEvent(string objectKey, uint revision, WorldEventType type, byte[]? payload = null)
    {
        ObjectKey = objectKey ?? string.Empty;
        Revision = revision;
        Type = type;
        Payload = payload ?? Array.Empty<byte>();
    }
}
