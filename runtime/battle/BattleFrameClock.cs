// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>
/// The battle's one clock: how many vertical blanks a drawn battle frame lasts and how many update passes it runs, as the
/// battle frame 800be790 paces itself.
/// <list type="bullet">
/// <item>The frame starts by reading the blank count (VSync(-1), 800be7bc, kept at 800d309c+48).</item>
/// <item>Once per drawn frame: the battle loop's own work up to its yield (800716d8: the event slice, the turn and action
/// driver), the Gear controllers (800be89c 800a9a50), the draw list (8001c9f8), the HUD draw (80076544).</item>
/// <item>Once per vertical blank: the camera (800bbab8, 800be848), the kernel update list (8001c964, 800be8cc: the
/// effect tasks, the fader 800b39c0's and the scene shake's tasks, the hit displays) and the HUD tick 8008a9c0 (0), which in
/// HUD mode 2 also counts the event's OP2B waits down (8008a3ec, 8008a49c). The blanks the previous frame took beyond its
/// first are caught up here: 800be8d4..800be8fc run 800bbab8 + 8001c964 [80059494] more times, 800be91c..800be95c run
/// 8008a9c0(1) as often.</item>
/// <item>The frame then waits for the previous frame's drawing (DrawSync 800be978) and reads the blank count again
/// (800be98c): 80059494 = count - start - [80059198] (0 in a battle: 800b8978), at least 0 and at most 4
/// (800be9b4..800be9d8). VSync(0) (800bea08, a0 = 0 while 80059198 is 0) then waits for the next blank, so the frame
/// lasts the elapsed blanks plus one.</item>
/// </list>
/// The elapsed blanks are hardware time (the CPU's work and the GPU's drawing of the previous frame), which the port models
/// with <see cref="BattleFrameCost"/>; everything else here is the retail code's arithmetic.
/// </summary>
public sealed class BattleFrameClock
{
    /// <summary>800be9c8: the catch-up count is at most 4.</summary>
    public const int MaxCatchUp = 4;

    /// <summary>80059494: the blanks the previous frame took beyond its first, run as extra update passes by this frame.</summary>
    public int CatchUp { get; private set; }
    /// <summary>The blanks the current frame lasts (its elapsed blanks plus VSync(0)'s one).</summary>
    public int FrameVblanks { get; private set; } = 1;
    /// <summary>Drawn frames and vertical blanks since the battle started.</summary>
    public long Frames { get; private set; }
    public long Vblanks { get; private set; }

    /// <summary>The update passes of the frame that starts now (800be848/800be8cc once, then the catch-up), as the frame's
    /// start reads them (a pause ending in the first pass cuts them, <see cref="PauseEnded"/>).</summary>
    public int Passes => 1 + CatchUp;

    /// <summary>The HUD ticks of the frame: 8008a9c0(0), then (1) while the count lasts (800be914..800be95c).</summary>
    public int HudTicks => 1 + CatchUp;

    /// <summary>8001c964 with a global pause (80059428) running out zeroes the count (8001c98c..8001c990). In the frame's
    /// first update pass this happens before the catch-up loop reads it (800be8d4), so no catch-up pass runs; in a catch-up
    /// pass the loop has its count already and only the HUD's ticks are cut.</summary>
    public void PauseEnded() => CatchUp = 0;

    /// <summary>The frame's end: <paramref name="elapsed"/> blanks passed between the frame's start (800be7bc) and the read
    /// after DrawSync (800be98c). The next frame catches them up; this frame lasts one blank more.</summary>
    public void End(int elapsed)
    {
        if (elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
        CatchUp = Math.Min(elapsed, MaxCatchUp);
        FrameVblanks = elapsed + 1;
        Frames++; Vblanks += FrameVblanks;
    }

}
