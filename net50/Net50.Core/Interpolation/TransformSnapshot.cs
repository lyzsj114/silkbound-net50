namespace Net50.Interpolation;

public struct TransformSnapshot
{
    public uint Tick;
    public double TimestampMs;
    public float PositionX;
    public float PositionY;
    public float VelocityX;
    public float VelocityY;
    public bool FacingRight;
    public ushort StateFlags;
    public int AnimationClipHash;
}
