// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Combat;

namespace Xeno.Battle;

/// <summary>
/// The blanks that pass in a drawn battle frame before the battle frame reads the count after DrawSync (800be98c), i.e.
/// <see cref="BattleFrameClock.End"/>'s argument. On the PlayStation this is hardware time: the CPU's work of the frame and
/// the GPU still drawing the previous one. The port has no PlayStation timing, so it is modelled from the work that dominates
/// it, the Gear bodies the battle runs (each one's controller, skeleton and model every frame: 800a9a50 -> 800a9d88): any
/// active Gear battle takes at least <see cref="MinGearBlanks"/> elapsed blanks (20 fps on retail hardware, three vertical
/// blanks per drawn frame) and one blank per <see cref="GearsPerBlank"/> bodies beyond that.
/// Calibration (battle 2.1, six Gear bodies, against the reference footage's wall-clock segments): two elapsed blanks (a
/// frame of three) give 2268 blanks over the eleven event segments that take 2136 in the footage (one blank: 1698, three:
/// 2788). A battle without Gears draws a frame per blank, the shortest frame the code allows (VSync(0)); no footage segment
/// measures it. In 4-Gear boss battles (e.g. Mahanon Deus, formation 12, Gear anim 33 / Ability 250), running at only one
/// elapsed blank leaves 45 camera updates between c3 65 and Gear opcode 68 (mode 4, smoothing 5), one step short of
/// BattleCamera.Approach snapping to EyeGoal and deadlocking c3 67; two elapsed blanks give 68 updates and converge cleanly.
/// </summary>
public static class BattleFrameCost
{
    public const int GearsPerBlank = 3;
    public const int MinGearBlanks = 2;

    public static int Elapsed(BattleState state)
    {
        int gears = 0;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (state[slot] is { Filled: true, Mounted: true }) gears++;
        return gears == 0 ? 0 : System.Math.Max(MinGearBlanks, gears / GearsPerBlank);
    }
}
