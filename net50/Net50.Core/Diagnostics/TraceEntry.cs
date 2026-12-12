using System;

namespace Net50.Diagnostics;

public readonly struct TraceEntry
{
    public long RealTimeMs { get; }
    public ulong EntityId { get; }
    public uint Tick { get; }
    public uint AuthorityEpoch { get; }
    public string Kind { get; }
    public string Detail { get; }

    public TraceEntry(long realTimeMs, ulong entityId, uint tick, uint authorityEpoch, string kind, string detail)
    {
        RealTimeMs = realTimeMs;
        EntityId = entityId;
        Tick = tick;
        AuthorityEpoch = authorityEpoch;
        Kind = kind ?? string.Empty;
        Detail = detail ?? string.Empty;
    }
}
