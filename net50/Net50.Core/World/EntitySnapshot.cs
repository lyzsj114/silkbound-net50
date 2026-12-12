namespace Net50.World;

public sealed class EntitySnapshot
{
    public EntityKey Key { get; set; }
    public uint SessionEpoch { get; set; }
    public uint SceneEpoch { get; set; }
    public uint AuthorityEpoch { get; set; }
    public ulong SceneAuthorityId { get; set; }
    public uint Tick { get; set; }
    public uint Revision { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public float PositionX { get; set; }
    public float PositionY { get; set; }
    public float ScaleX { get; set; } = 1f;
    public ushort FsmStateId { get; set; }
    public byte FsmPhase { get; set; }
    public int AnimationClipHash { get; set; }
    public ushort AnimationTimeMs { get; set; }
    public EntityFlags Flags { get; set; }

    public bool IsDead => (Flags & EntityFlags.Dead) != 0;
    public bool IsActive => (Flags & EntityFlags.Active) != 0;

    public EntitySnapshot Clone() => (EntitySnapshot)MemberwiseClone();
}
