namespace Net50.Networking;

public enum NetworkChannel : byte
{
    Control = 0,
    Snapshot = 1,
    Event = 2,
    World = 3,
    Checksum = 4
}
