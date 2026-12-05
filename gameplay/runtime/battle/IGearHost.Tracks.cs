// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>What the Gear rig-state handlers ask of the scene (battle overlay addresses).</summary>
public partial interface IGearHost
{
    /// <summary>
    /// 800af518(controller, n): pose record n. Below 40h the rig's own pose table (controller +14, entry n+1 of its
    /// part table: <see cref="GearVm.RigPose"/>); 40h..fdh the loaded bundle's (+18, entry n-3fh); feh/ffh the battle
    /// stance the combatant's status selects (8009c050 -> +2a; bit 80h of +2a sets <paramref name="held"/>, and the
    /// pose opcodes 11 and 12 then leave the pose alone).
    /// </summary>
    byte[] Pose(GearController controller, int pose, out bool held)
    {
        held = false;
        if (pose < 0x40) return GearVm.RigPose(controller, pose);
        throw new GearProgramException($"Gear {controller.Name}: pose {pose:x2} comes from the loaded bundle (+18) or the battle stance (800af518); the host does not model it.");
    }
}
