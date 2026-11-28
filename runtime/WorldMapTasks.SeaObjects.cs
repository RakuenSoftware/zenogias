// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

public sealed partial class WorldMapTasks
{
    /// <summary>8008e078 as the ship's frame leaves it: a cylinder hit by the object of slot 15 or 16 shows that object's exit
    /// (<see cref="WorldMapShip.ObjectExit"/>) in place of the group's, and the ship's circle (8008faac) enters it.</summary>
    private bool SeaObjectExit(XenoWorld world)
    {
        if (_owner.ExitGroup != 2 || _owner.Ship?.ObjectExit is not { } exit) return false;
        var inside = (2, int.MinValue + exit.Name);
        if (inside != _inside) { Prompt(world, -1); _inside = inside; Prompt(world, exit.Name); }
        if (_owner.Confirmed == 1) Leave(world, exit.Field | exit.FieldFlags, exit.Entry);
        return true;
    }
}
