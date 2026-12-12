using System.Collections.Generic;

namespace Net50.World;

public sealed class WorldRevisionLedger
{
    private readonly struct RevisionKey : System.IEquatable<RevisionKey>
    {
        public string ObjectKey { get; }
        public ulong OriginPeer { get; }

        public RevisionKey(string objectKey, ulong originPeer)
        {
            ObjectKey = objectKey;
            OriginPeer = originPeer;
        }

        public bool Equals(RevisionKey other) =>
            OriginPeer == other.OriginPeer &&
            string.Equals(ObjectKey, other.ObjectKey, System.StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RevisionKey other && Equals(other);
        public override int GetHashCode() => System.HashCode.Combine(ObjectKey, OriginPeer);
    }

    private readonly Dictionary<RevisionKey, uint> _revisions = new();

    public bool TryApply(string objectKey, ulong originPeer, uint revision)
    {
        var key = new RevisionKey(objectKey, originPeer);
        if (!_revisions.TryGetValue(key, out var current))
        {
            _revisions[key] = revision;
            return true;
        }

        if (unchecked((int)(revision - current)) <= 0) return false;
        _revisions[key] = revision;
        return true;
    }

    public void Clear() => _revisions.Clear();
    public int Count => _revisions.Count;
}
