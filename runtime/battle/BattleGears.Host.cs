using System;

namespace Xeno.Battle;

/// <summary>The battle's answers to the Gear interpreter (IGearHost battle members), from the one battle state.</summary>
public sealed partial class BattleGears
{
    /// <summary>800bf6f8: 80059464 counts the frame's draw callbacks (800b3aac) and 800d2d68 is the drawing environment;
    /// the runtime's frame is drawn within the frame, so nothing is pending.</summary>
    public int Pending() => 0;
    /// <summary>02/03 -> 80080c6c(slot): the slot's action is over; the playback of the acting combatant completes.</summary>
    public void EndAction(int slot) { if (slot == Acting) ActionEnded = true; }
    /// <summary>800d3368[slot] (20h entries; slots past the combatants hold no Gear here).</summary>
    public GearController? Gear(int slot) => (uint)slot < (uint)Controllers.Length ? Controllers[slot] : (uint)slot < 0x20 ? null : throw new GearProgramException($"Gear slot {slot} is outside the battle's controllers (800d3368).");
    /// <summary>800c3e30: the target mask of the action being started.</summary>
    public int Targets => Target;
    /// <summary>800c3d40: the slot whose Gear the last start named.</summary>
    public int ActingGear { get; private set; }
    /// <summary>800c3eb0 + slot*1ch (+0e x, +12 y, +10 z): the combatant's home in retail units.</summary>
    public (int X, int Y, int Z) Home(int slot)
    {
        var home = _encounter.State[slot].Home;
        return ((int)Math.Round(home.X * 64), (int)Math.Round(-home.Y * 64), (int)Math.Round(home.Z * 64));
    }
    /// <summary>800bf6cc: the action's hit display; the battle's receipt carries the damage, the interface shows it.</summary>
    public void HitCue() => Hits++;
    public int Hits { get; private set; }
}
