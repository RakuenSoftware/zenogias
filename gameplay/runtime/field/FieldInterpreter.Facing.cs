// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The facing pass of the frame's camera step (800739c0 after 8008110c: 80073c84..80073df4): every drawn actor's facing
/// +0x108 eases toward its stand direction +0x106 (80073988), and its drawn object takes it (<see cref="IFieldHost.ObjectFacing"/>).
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>800adc18: 4 at field init (8007088c), one less each main-loop frame (80078b9c); while non-zero the facing
    /// takes its goal at once (80073988).</summary>
    public int FacingSnapFrames = 4;

    /// <summary>80073c84: actors with object flags 0xf40 and not 0x20, +4 without 0x100000 and with (+4 &amp; 0x600) != 0x200.
    /// Unless +0 bit 0x8000 holds the facing: a sloped triangle (material bit 0x200000, +0 &amp; 0x1800 clear) turns it to the
    /// slope's octant ((material &gt;&gt; 11) - 2) * 0x200 at rate 0x200; otherwise toward +0x106 at +0x11e (800b21b4 with +4
    /// bit 0x2000).</summary>
    public void FacingPass()
    {
        for (int index = 0; index < Entities.Length; index++)
        {
            var entity = Entities[index];
            if ((entity.ObjectFlags & 0xf40) == 0 || (entity.ObjectFlags & 0x20) != 0) continue;
            if ((entity.Flags4 & 0x100000) != 0 || (entity.Flags4 & 0x600) == 0x200) continue;
            var actor = Host.Actor(index);
            if ((entity.Flags0 & 0x8000) == 0)
            {
                int goal, rate;
                if ((actor.Material & 0x200000) != 0 && (entity.Flags0 & 0x1800) == 0) { goal = ((((actor.Material >> 11) - 2) & 7) << 9); rate = 0x200; }
                else { goal = (short)actor.Direction106; rate = (entity.Flags4 & 0x2000) != 0 ? TurnRate : actor.TurnRate11E; }
                actor.Direction108 = (ushort)Ease((short)actor.Direction108, goal, rate, FacingSnapFrames);
            }
            // 80073d58: while 800adb05 holds the field's drawing the objects keep their facing.
            if (!Host.Control.DrawHeld) Host.ObjectFacing(index, (short)actor.Direction108, (entity.Flags4 & 0x1000000) != 0);
        }
        if (FacingSnapFrames != 0) FacingSnapFrames--;
    }

    /// <summary>80073988 / 80073930: the goal at once while 800adc18 is set; else a step of <paramref name="rate"/> toward it
    /// the short way round, not past it.</summary>
    internal static int Ease(int current, int goal, int rate, int snapFrames)
    {
        if (snapFrames != 0) return goal & 0xfff;
        int a0 = current;
        if (((current - goal) & 0xfff) < 0x800)
        {
            a0 = current - rate;
            if (((a0 - goal) & 0xfff) >= 0x800) a0 = goal;
        }
        else
        {
            a0 = current + rate;
            if (((a0 - goal) & 0xfff) < 0x800) a0 = goal;
        }
        return a0 & 0xfff;
    }
}
