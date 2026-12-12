namespace Net50.World;

public readonly struct EntityChecksum
{
    public EntityKey Entity { get; }
    public ulong Hash { get; }

    public EntityChecksum(EntityKey entity, ulong hash)
    {
        Entity = entity;
        Hash = hash;
    }
}
