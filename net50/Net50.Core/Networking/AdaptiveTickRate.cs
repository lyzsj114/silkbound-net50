using System;

namespace Net50.Networking;

public sealed class AdaptiveTickRate
{
    private readonly float _minHz;
    private readonly float _maxHz;
    private float _defaultHz;
    private float _currentHz;
    private float _lastUpdateTime = float.NegativeInfinity;

    public AdaptiveTickRate(float defaultHz = 30f, float minHz = 15f, float maxHz = 60f)
    {
        _minHz = Math.Max(1f, minHz);
        _maxHz = Math.Max(_minHz, maxHz);
        _defaultHz = Clamp(defaultHz);
        _currentHz = _defaultHz;
    }

    public float CurrentHz => _currentHz;
    public float DefaultHz => _defaultHz;
    public float CurrentInterval => 1f / Math.Max(_minHz, _currentHz);

    public void Update(float nowSeconds, int rttMs, int lossPercent)
    {
        if (nowSeconds - _lastUpdateTime < 0.5f) return;
        _lastUpdateTime = nowSeconds;

        var target = _defaultHz;
        if (rttMs > 150) target = Math.Min(target, 25);
        if (rttMs > 250) target = Math.Min(target, 20);
        if (rttMs > 400) target = Math.Min(target, _minHz);
        if (lossPercent > 2) target = Math.Min(target, 25);
        if (lossPercent > 5) target = Math.Min(target, 20);
        if (lossPercent > 10) target = Math.Min(target, _minHz);

        var step = target < _currentHz ? 2f : 1f;
        _currentHz = target < _currentHz
            ? Math.Max(target, _currentHz - step)
            : Math.Min(target, _currentHz + step);
        _currentHz = Clamp(_currentHz);
    }

    public void Reset() => _currentHz = _defaultHz;

    private float Clamp(float hz) =>
        float.IsNaN(hz) || float.IsInfinity(hz) || hz <= 0 ? _defaultHz : Math.Clamp(hz, _minHz, _maxHz);
}
