using Net50.World;

namespace Net50.Diagnostics;

public static class StateChecksum
{
    public static ulong ForEntity(EntitySnapshot snapshot)
    {
        // Only hash authoritative discrete state. Host-local Tick/Revision and
        // transient presentation fields (position, animation clip/time) naturally
        // differ by 1-2 frames under ~50ms RTT and must not trigger false resyncs.
        var hash = StableHash.HashString(snapshot.Key.ToString());
        hash = StableHash.Combine(hash, (ulong)unchecked((uint)snapshot.Hp));
        hash = StableHash.Combine(hash, (ulong)snapshot.FsmStateId);
        hash = StableHash.Combine(hash, (ulong)snapshot.FsmPhase);
        hash = StableHash.Combine(hash, (ulong)(ushort)snapshot.Flags);
        return hash;
    }
}
