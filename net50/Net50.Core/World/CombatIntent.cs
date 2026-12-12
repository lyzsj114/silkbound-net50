namespace Net50.World;

public enum CombatResultReason : byte
{
    Accepted = 0,
    StaleSequence = 1,
    Deferred = 2,
    UnknownEntity = 3,
    AlreadyDead = 4,
    InvalidPayload = 5
}

public readonly struct CombatIntent
{
    public EntityKey Entity { get; }
    public uint Sequence { get; }
    public uint Tick { get; }
    public short Damage { get; }
    public int ReportedHp { get; }
    public bool ClaimedDead { get; }
    public byte AttackType { get; }
    public float PlayerX { get; }
    public float PlayerY { get; }

    public CombatIntent(
        EntityKey entity,
        uint sequence,
        uint tick,
        short damage,
        int reportedHp,
        bool claimedDead,
        byte attackType = 0,
        float playerX = 0,
        float playerY = 0)
    {
        Entity = entity;
        Sequence = sequence;
        Tick = tick;
        Damage = damage;
        ReportedHp = reportedHp;
        ClaimedDead = claimedDead;
        AttackType = attackType;
        PlayerX = playerX;
        PlayerY = playerY;
    }
}

public readonly struct CombatResult
{
    public EntityKey Entity { get; }
    public bool Accepted { get; }
    public int Hp { get; }
    public bool Dead { get; }
    public uint Tick { get; }
    public uint AuthorityEpoch { get; }
    public CombatResultReason Reason { get; }

    public CombatResult(
        EntityKey entity,
        bool accepted,
        int hp,
        bool dead,
        uint tick,
        uint authorityEpoch,
        CombatResultReason reason)
    {
        Entity = entity;
        Accepted = accepted;
        Hp = hp;
        Dead = dead;
        Tick = tick;
        AuthorityEpoch = authorityEpoch;
        Reason = reason;
    }
}
