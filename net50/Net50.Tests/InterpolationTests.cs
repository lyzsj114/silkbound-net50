using Net50.Interpolation;

namespace Net50.Tests;

public sealed class InterpolationTests
{
    [Fact]
    public void AdaptiveDelay_At_50ms_Rtt_Is_Within_50ms_Budget()
    {
        var delay = AdaptiveInterpolation.ComputeDelayMs(
            rttMs: 50,
            jitterMs: 3,
            snapshotIntervalMs: 16);

        Assert.InRange(delay, 25, 55);
    }

    [Fact]
    public void SnapshotBuffer_Interpolates_Between_Timestamps()
    {
        var buffer = new SnapshotBuffer();
        buffer.Add(new TransformSnapshot { Tick = 1, TimestampMs = 100, PositionX = 0 });
        buffer.Add(new TransformSnapshot { Tick = 2, TimestampMs = 200, PositionX = 100 });

        Assert.True(buffer.TryGetForTime(150, out var from, out var to, out var t));
        Assert.Equal(0, from.PositionX);
        Assert.Equal(100, to.PositionX);
        Assert.Equal(0.5, t, 3);
    }
}
