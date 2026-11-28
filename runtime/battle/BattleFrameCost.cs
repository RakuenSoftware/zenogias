// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Combat;

namespace Xeno.Battle;

/// <summary>
/// The blanks that pass in a drawn battle frame before the battle frame reads the count after DrawSync (800be98c), i.e.
/// <see cref="BattleFrameClock.End"/>'s argument. On the PlayStation this is hardware time: the CPU's work of the frame and
/// the GPU still drawing the previous one. The port has no PlayStation timing, so it is modelled from the work that dominates
/// it, the Gear bodies the battle runs (each one's controller, skeleton and model every frame: 800a9a50 -> 800a9d88): one
/// blank for every <see cref="GearsPerBlank"/> bodies.
/// Calibration (battle 2.1, six Gear bodies, against the reference footage's wall-clock segments): two elapsed blanks (a
/// frame of three) give 2268 blanks over the eleven event segments that take 2136 in the footage (one blank: 1698, three:
/// 2788). A battle without Gears draws a frame per blank, the shortest frame the code allows (VSync(0)); no footage segment
/// measures it.
/// </summary>
public static class BattleFrameCost
{
    public const int GearsPerBlank = 3;

    public static int Elapsed(BattleState state)
    {
        int gears = 0;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (state[slot] is { Filled: true, Mounted: true }) gears++;
        return gears / GearsPerBlank;
    }
}
