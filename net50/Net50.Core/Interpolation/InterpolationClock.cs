using System;

namespace Net50.Interpolation;

public sealed class InterpolationClock
{
    private const double ReanchorThresholdMs = 1000.0;
    private const long ResetThresholdMs = 10000;
    private bool _hasOffset;
    private double _offsetMs;
    private uint _lastTimestampMs;
    private uint _lastSequence;

    public bool HasOffset => _hasOffset;
    public uint LastTimestampMs => _lastTimestampMs;
    public uint LastSequence => _lastSequence;

    public bool TryMap(
        uint timestampMs,
        uint sequence,
        double localNowMs,
        out double mappedTimestampMs,
        out bool reanchored)
    {
        mappedTimestampMs = 0;
        reanchored = false;

        var diff = (long)timestampMs - _lastTimestampMs;
        var sequenceAdvanced = _hasOffset &&
                               sequence != 0 &&
                               unchecked((int)(sequence - _lastSequence)) > 0;
        var newer = !_hasOffset ||
                    diff > 0 ||
                    diff < -ResetThresholdMs ||
                    (diff == 0 && sequenceAdvanced);
        if (!newer) return false;

        if (!_hasOffset)
        {
            _offsetMs = localNowMs - timestampMs;
            _hasOffset = true;
        }
        else if (diff < -ResetThresholdMs)
        {
            _offsetMs = localNowMs - timestampMs;
            reanchored = true;
        }
        else if (diff > 0)
        {
            var drift = timestampMs + _offsetMs - localNowMs;
            if (drift < -ReanchorThresholdMs || drift > ReanchorThresholdMs)
            {
                _offsetMs = localNowMs - timestampMs;
                reanchored = true;
            }
        }

        mappedTimestampMs = timestampMs + _offsetMs;
        _lastTimestampMs = timestampMs;
        _lastSequence = sequence;
        return true;
    }

    public void Reset()
    {
        _hasOffset = false;
        _offsetMs = 0;
        _lastTimestampMs = 0;
        _lastSequence = 0;
    }
}
