namespace Net50.World;

public enum RemoteHitPolicy : byte
{
    LocalAuthority = 0,
    Authoritative = 1,
    Deferred = 2,
    Additive = 3
}
