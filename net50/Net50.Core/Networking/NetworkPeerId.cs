using System;

namespace Net50.Networking;

public readonly struct NetworkPeerId : IEquatable<NetworkPeerId>
{
    public ulong Value { get; }
    public string DisplayName { get; }

    public NetworkPeerId(ulong value, string displayName = "")
    {
        if (value == 0) throw new ArgumentOutOfRangeException(nameof(value), "Peer id 0 is reserved.");

        Value = value;
        DisplayName = displayName ?? string.Empty;
    }

    public bool Equals(NetworkPeerId other) =>
        Value == other.Value &&
        string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is NetworkPeerId other && Equals(other);

    public override int GetHashCode() => unchecked((int)Value ^ (int)(Value >> 32));

    public override string ToString() =>
        string.IsNullOrEmpty(DisplayName) ? Value.ToString() : $"{DisplayName} ({Value})";

    public static bool operator ==(NetworkPeerId left, NetworkPeerId right) => left.Equals(right);
    public static bool operator !=(NetworkPeerId left, NetworkPeerId right) => !left.Equals(right);
}
