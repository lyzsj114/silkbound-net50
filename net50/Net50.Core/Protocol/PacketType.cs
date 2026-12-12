namespace Net50.Protocol;

public enum PacketType : byte
{
    Hello = 1,
    HelloAck = 2,
    SceneLoad = 3,
    RoomSnapshot = 4,
    EntitySnapshot = 5,
    FsmEvent = 6,
    CombatIntent = 7,
    CombatResult = 8,
    WorldEvent = 9,
    StateChecksum = 10,
    ResyncRequest = 11,
    ResyncSnapshot = 12,
    Ping = 13,
    Pong = 14
}
