// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>
/// The battle's one scene shake (battle overlay 800b3358..800b3658): a single task (800c3548) whose amplitude moves to a goal
/// and whose sign alternates every two steps into the view offset 800c354c, which the frame's view adds to its translation
/// (800bba18..800bba5c). The battle event (801e78f8) and the effect interpreter's tremor (800c1410) both start it.
/// </summary>
public sealed partial class BattleCamera
{
    private bool _shaking;
    /// <summary>Task +0x1c (current amplitude), +0x24 (amplitude when the goal was set), +0x2c (goal).</summary>
    private BattlePoint _shakeNow, _shakeFrom, _shakeGoal;
    /// <summary>Task +0x34 (step counter), +0x38 (steps left), +0x3c (steps of the move).</summary>
    private int _shakeCounter, _shakeLeft, _shakeSteps;
    /// <summary>800c354c: the view-space offset the shake adds to this frame's view translation.</summary>
    public BattlePoint ShakeOffset { get; private set; }
    public bool Shaking => _shaking;
    /// <summary>Task +0x1c..+0x20: the amplitude now; +0x38: the steps left of the move.</summary>
    public BattlePoint ShakeAmplitude => _shakeNow;
    public int ShakeStepsLeft => _shakeLeft;

    /// <summary>800b3658(&amp;{x, y, z}, ticks): 800b35c0 takes the running task (its amplitude becomes the move's start) or makes
    /// one at rest (start 0); the goal is (x, y, z) over ticks * 2 steps, and 800b3358 steps it once at once.</summary>
    public void Shake(int x, int y, int z, int ticks)
    {
        if (!_shaking) { _shaking = true; _shakeFrom = default; _shakeNow = default; _shakeCounter = 0; }
        else _shakeFrom = _shakeNow;
        _shakeGoal = new((short)x, (short)y, (short)z);
        _shakeLeft = _shakeSteps = ticks * 2;
        StepShake();
    }

    /// <summary>800b3358, the shake task's step (once per battle frame while it runs): with steps left the amplitude is
    /// goal - GPF(sf 0, left &gt;&gt; 1, (s16)(goal - start)) / (steps &gt;&gt; 1) (IR saturated to s16), else the goal; the counter's bit 1
    /// flips the sign of the offset 800c354c; at rest (x, y, z zero and no steps left) the task ends (800b3588: 800c3548 = 0).</summary>
    public void StepShake()
    {
        if (!_shaking) return;
        if (_shakeLeft == 0) _shakeNow = _shakeGoal;
        else
        {
            _shakeLeft--;
            int weight = _shakeLeft >> 1, steps = _shakeSteps >> 1;
            // The difference enters IR1..3 as its low 16 bits (lwc2), the product saturates to s16 (GPF, lm 0).
            short Axis(short goal, short from) => (short)(goal - Math.Clamp((short)(goal - from) * weight, -0x8000, 0x7fff) / steps);
            _shakeNow = new(Axis(_shakeGoal.X, _shakeFrom.X), Axis(_shakeGoal.Y, _shakeFrom.Y), Axis(_shakeGoal.Z, _shakeFrom.Z));
        }
        _shakeCounter++;
        ShakeOffset = (_shakeCounter & 2) != 0 ? new((short)-_shakeNow.X, (short)-_shakeNow.Y, (short)-_shakeNow.Z) : _shakeNow;
        if (_shakeNow.X == 0 && _shakeNow.Y == 0 && _shakeNow.Z == 0 && _shakeLeft == 0) _shaking = false;
    }

    /// <summary>The view translation offset expressed as a move of the drawn eye and target (retail world units): adding s to
    /// R·p + T is drawing from eye - Rᵀ·s.</summary>
    public (int X, int Y, int Z) ShakeWorldOffset()
    {
        var m = View(); var s = ShakeOffset;
        return (-(m.M11 * s.X + m.M21 * s.Y + m.M31 * s.Z) / 4096, -(m.M12 * s.X + m.M22 * s.Y + m.M32 * s.Z) / 4096, -(m.M13 * s.X + m.M23 * s.Y + m.M33 * s.Z) / 4096);
    }
}
