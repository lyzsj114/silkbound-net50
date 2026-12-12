using System;

namespace Net50.World;

public readonly struct EntityKey : IEquatable<EntityKey>
{
    public ulong Value { get; }

    public EntityKey(ulong value)
    {
        Value = value;
    }

    public static EntityKey FromPath(
        string sceneName,
        string hierarchyPath,
        int siblingIndex,
        string templateId = "")
    {
        var sceneHash = StableHash.HashString(sceneName);
        var pathHash = StableHash.HashString(hierarchyPath);
        var templateHash = StableHash.HashString(templateId);
        var value = StableHash.Combine(
            sceneHash,
            StableHash.Combine(pathHash, StableHash.Combine((ulong)(uint)siblingIndex, templateHash)));
        return new EntityKey(value == 0 ? 1UL : value);
    }

    public bool Equals(EntityKey other) => Value == other.Value;
    public override bool Equals(object? obj) => obj is EntityKey other && Equals(other);
    public override int GetHashCode() => unchecked((int)Value ^ (int)(Value >> 32));
    public override string ToString() => Value.ToString("X16");
    public static bool operator ==(EntityKey left, EntityKey right) => left.Equals(right);
    public static bool operator !=(EntityKey left, EntityKey right) => !left.Equals(right);
}
