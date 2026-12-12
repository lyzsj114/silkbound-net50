using System;
using System.Collections.Generic;

namespace Net50.Interpolation;

public sealed class SnapshotBuffer
{
    private readonly int _capacity;
    private readonly List<TransformSnapshot> _items = new();

    public SnapshotBuffer(int capacity = 64)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public int Count => _items.Count;
    public bool IsEmpty => _items.Count == 0;

    public bool Add(TransformSnapshot snapshot)
    {
        if (_items.Count > 0)
        {
            var latest = _items[_items.Count - 1];
            if (snapshot.TimestampMs < latest.TimestampMs - 10000.0)
            {
                _items.Clear();
            }
            else if (snapshot.TimestampMs < latest.TimestampMs)
            {
                return false;
            }
            else if (snapshot.TimestampMs == latest.TimestampMs && snapshot.Tick <= latest.Tick)
            {
                return false;
            }
            else if (snapshot.TimestampMs == latest.TimestampMs)
            {
                _items[_items.Count - 1] = snapshot;
                return true;
            }
        }

        _items.Add(snapshot);
        if (_items.Count > _capacity) _items.RemoveAt(0);
        return true;
    }

    public bool TryGetForTime(double renderTimeMs, out TransformSnapshot from, out TransformSnapshot to, out double t)
    {
        from = default;
        to = default;
        t = 0;
        if (_items.Count == 0) return false;
        if (_items.Count == 1)
        {
            from = to = _items[0];
            return true;
        }

        if (renderTimeMs <= _items[0].TimestampMs)
        {
            from = to = _items[0];
            return true;
        }

        if (renderTimeMs >= _items[_items.Count - 1].TimestampMs)
        {
            from = to = _items[_items.Count - 1];
            return true;
        }

        for (var i = 0; i < _items.Count - 1; i++)
        {
            var current = _items[i];
            var next = _items[i + 1];
            if (current.TimestampMs > renderTimeMs || next.TimestampMs < renderTimeMs) continue;

            from = current;
            to = next;
            var duration = next.TimestampMs - current.TimestampMs;
            t = duration <= 0.0001 ? 0 : (renderTimeMs - current.TimestampMs) / duration;
            return true;
        }

        from = to = _items[_items.Count - 1];
        return true;
    }

    public void Clear() => _items.Clear();
}
