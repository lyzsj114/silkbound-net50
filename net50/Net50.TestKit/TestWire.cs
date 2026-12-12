using Net50.Protocol;
using Net50.World;

namespace Net50.TestKit;

internal static class TestWire
{
    public const uint SessionEpoch = 1;
    public const uint SceneEpoch = 1;
    public const uint AuthorityEpoch = 1;

    public static byte[] SerializeSnapshot(EntitySnapshot snapshot)
    {
        if (snapshot.SessionEpoch == 0) snapshot.SessionEpoch = SessionEpoch;
        return PacketCodec.SerializeEntitySnapshot(snapshot);
    }

    public static bool TryDeserializeSnapshot(byte[] data, int offset, int length, out EntitySnapshot snapshot)
        => PacketCodec.TryDeserializeEntitySnapshot(data, out snapshot, offset, length);

    public static byte[] SerializeIntent(CombatIntent intent)
        => PacketCodec.SerializeCombatIntent(intent, SessionEpoch, SceneEpoch, AuthorityEpoch, 1);

    public static bool TryDeserializeIntent(byte[] data, int offset, int length, out CombatIntent intent)
        => PacketCodec.TryDeserializeCombatIntent(data, out intent, offset, length);

    public static byte[] SerializeResult(CombatResult result, uint sequence)
        => PacketCodec.SerializeCombatResult(result, SessionEpoch, SceneEpoch, 1, sequence);

    public static bool TryDeserializeResult(byte[] data, int offset, int length, out CombatResult result)
        => PacketCodec.TryDeserializeCombatResult(data, out result, offset, length);
}
