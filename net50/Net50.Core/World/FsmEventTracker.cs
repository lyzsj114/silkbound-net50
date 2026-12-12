using System.Collections.Generic;

namespace Net50.World;

/// <summary>
/// Drops replayed or out-of-order FSM events per entity and FSM channel.
/// A reliable replay is still possible after reconnect, so the application
/// layer must not trust reliable ordering alone.
/// </summary>
public sealed class FsmEventTracker
{
    private readonly Dictionary<(EntityKey Entity, byte FsmIndex), uint> _lastSequences = new();

    public bool TryAccept(FsmEvent fsmEvent)
    {
        var key = (fsmEvent.Entity, fsmEvent.FsmIndex);
        if (fsmEvent.Sequence == 0) return true;

        if (_lastSequences.TryGetValue(key, out var previous) &&
            unchecked((int)(fsmEvent.Sequence - previous)) <= 0)
            return false;

        _lastSequences[key] = fsmEvent.Sequence;
        return true;
    }

    public void Clear() => _lastSequences.Clear();
    public int Count => _lastSequences.Count;
}
