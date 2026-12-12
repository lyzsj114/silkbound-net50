using System;

namespace Net50.World;

[Flags]
public enum EntityFlags : ushort
{
    None = 0,
    Active = 1 << 0,
    Dead = 1 << 1,
    Boss = 1 << 2,
    Invulnerable = 1 << 3,
    DynamicSpawn = 1 << 4,
    SceneTransition = 1 << 5
}
