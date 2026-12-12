using Net50.World;

namespace Net50.Diagnostics;

public static class StateChecksum
{
    public static ulong ForEntity(EntitySnapshot snapshot)
    {
        var hash = StableHash.HashString(snapshot.Key.ToString());
        hash = StableHash.Combine(hash, snapshot.Tick);
        hash = StableHash.Combine(hash, (ulong)snapshot.Revision);
        hash = StableHash.Combine(hash, (ulong)unchecked((uint)snapshot.Hp));
        hash = StableHash.Combine(hash, (ulong)snapshot.FsmStateId);
        hash = StableHash.Combine(hash, (ulong)snapshot.AnimationClipHash);
        hash = StableHash.Combine(hash, (ulong)(ushort)snapshot.Flags);
        return hash;
    }
}
