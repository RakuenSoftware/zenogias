// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>One installed launch animation (`locomotion.launches`): a sprite animation that sets an upward velocity
/// after its takeoff frames and drives the body's forward speed itself (a0/a5). Speeds are relative to the bank's walk
/// speed; the last one holds until the body lands.</summary>
public sealed record CharacterLaunch(string Animation, double Hz, int TakeoffTicks, double VelocityPerTick, double GravityPerTick, float[] SpeedScale)
{
    public float Speed(int tick) => SpeedScale[Math.Clamp(tick, 0, SpeedScale.Length - 1)];
}

/// <summary>fe ae registers of the pad controller and the launch it owns.</summary>
public sealed class FieldLaunchState
{
    /// <summary>800b2344 (signed): nonzero replaces the ordinary jump with the launch; cleared on field entry (800708b0).</summary>
    public short Enabled;
    /// <summary>800b2346: the animation the jumping body is posed with, 3 on field entry (8007067c).</summary>
    public ushort Animation = 3;
    /// <summary>800b2340: frames between launches.</summary>
    public ushort Ticks;
    /// <summary>800b2342 (signed): frames until the next launch; it drops by one every frame it is nonzero (8009f8f8).</summary>
    public short Counter;
    /// <summary>The launch in flight, its frames since the animation (re)started, and whether a mid-air restart is
    /// still in its takeoff frames, falling with zero velocity (a restarted animation clears the velocity).</summary>
    public CharacterLaunch? Flight;
    public int Elapsed;
    public bool Restarted;
}
