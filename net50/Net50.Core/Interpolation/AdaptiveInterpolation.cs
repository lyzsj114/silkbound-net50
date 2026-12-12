using System;

namespace Net50.Interpolation;

public static class AdaptiveInterpolation
{
    public const double MinDelayMs = 25.0;
    public const double MaxDelayMs = 150.0;

    public static double ComputeDelayMs(int rttMs, int jitterMs, int snapshotIntervalMs) =>
        Math.Clamp(
            Math.Max(0, rttMs) * 0.5 +
            Math.Max(0, jitterMs) * 2.0 +
            Math.Max(0, snapshotIntervalMs),
            MinDelayMs,
            MaxDelayMs);
}
