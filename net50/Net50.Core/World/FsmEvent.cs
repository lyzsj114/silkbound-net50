using System;

namespace Net50.World;

public enum FsmEventKind : byte
{
    StateChanged = 1,
    ActionStarted = 2,
    ActionFinished = 3
}

public readonly struct FsmEvent
{
    public EntityKey Entity { get; }
    public byte FsmIndex { get; }
    public ushort StateId { get; }
    public ushort ActionId { get; }
    public uint Sequence { get; }
    public uint Tick { get; }
    public FsmEventKind Kind { get; }
    public int PayloadHash { get; }
    public byte[] Payload { get; }

    public FsmEvent(
        EntityKey entity,
        byte fsmIndex,
        ushort stateId,
        ushort actionId,
        uint sequence,
        uint tick,
        FsmEventKind kind,
        int payloadHash = 0,
        byte[]? payload = null)
    {
        Entity = entity;
        FsmIndex = fsmIndex;
        StateId = stateId;
        ActionId = actionId;
        Sequence = sequence;
        Tick = tick;
        Kind = kind;
        PayloadHash = payloadHash;
        Payload = payload ?? Array.Empty<byte>();
    }
}
