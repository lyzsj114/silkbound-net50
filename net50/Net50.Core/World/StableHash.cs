using System.Text;

namespace Net50.World;

public static class StableHash
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    public static ulong HashString(string? value)
    {
        if (string.IsNullOrEmpty(value)) return Offset;

        var bytes = Encoding.UTF8.GetBytes(value);
        var hash = Offset;
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= Prime;
        }

        return hash;
    }

    public static ulong HashBytes(System.ReadOnlySpan<byte> bytes)
    {
        var hash = Offset;
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= Prime;
        }
        return hash;
    }

    public static ulong Combine(ulong left, ulong right)
    {
        unchecked
        {
            var hash = left ^ (right + 0x9E3779B97F4A7C15UL + (left << 6) + (left >> 2));
            hash ^= hash >> 33;
            hash *= 0xFF51AFD7ED558CCDUL;
            hash ^= hash >> 33;
            return hash;
        }
    }
}
