// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>The sub-timeline 800ae2a4: timed records a call (63) or a pose's event list (800ae1bc) installs at +a0, run
/// once per update by the controller's update (800aaa20 after each track update).</summary>
public sealed partial class GearVm
{
    /// <summary>Record sizes per type (table 8007075c; each handler's advance of +a0): 1 14h, 2 12h, 3/4 1ch, 5 8, 6 4, 7 6,
    /// 8 0ah, 9 1ch; 2/3/4/9 with byte +4 clear are 6 (800ae7fc, 800ae844, 800aee2c).</summary>
    private static int TimelineSize(int type, int enabled) => type switch
    {
        1 => 0x14, 2 => enabled != 0 ? 0x12 : 6, 3 or 4 => enabled != 0 ? 0x1c : 6, 5 => 8, 6 => 4, 7 => 6, 8 => 0xa, 9 => enabled != 0 ? 0x1c : 6, _ => 0,
    };

    /// <summary>
    /// 800ae2a4: while +98 (the timeline frame) is not negative, the records at +a0 whose s16 frame equals +98 run (at most
    /// +9e of them, counted in +9c), each advancing +a0 by its size; then +98 += 1. A record of another frame ends the
    /// update. Records 3/4 (emitters) and 9 (screen slots) change the controller's own state (GearVm.Screen.cs). With +9a not negative the timeline restarts from +a4 when +98 reaches it (800aeea8). Types 6 (800aeaa4:
    /// 800bf6cc) and 7 (800aeab8: skeleton record +4 visibility byte +7 = +5 bit 0) act here; the others are the battle's
    /// drawings (<see cref="IGearHost.TimelineEvent"/>). The records live in the program after a call (63) or in a pose's event list (<see cref="GearController.TimelineData"/>).
    /// </summary>
    public void Timeline(GearController c)
    {
        if (c.S16(0x98) < 0) return;
        var data = c.TimelineData ?? c.Program;
        while (c.S16(0x9c) < c.S16(0x9e))
        {
            int at = c.CallReturn;
            if (at < 0 || at + 3 > data.Length) throw new GearProgramException($"Gear {c.Name}: the timeline cursor (+a0) 0x{at:x} is outside its {data.Length}-byte buffer.");
            if (c.S16(0x98) != (short)(data[at] | data[at + 1] << 8)) break;
            int type = data[at + 2], size = TimelineSize(type, at + 4 < data.Length ? data[at + 4] : 0);
            if (at + size > data.Length) throw new GearProgramException($"Gear {c.Name}: timeline record type {type} at 0x{at:x} runs past its buffer.");
            switch (type)
            {
                case 6: Host.HitCue(); break;
                case 7: c.Skeleton.Set8(data[at + 4], 7, data[at + 5] & 1); break;
                case 3 or 4: size = TimelineEmitter(c, type, data, at); break;
                case 9: size = TimelineScreen(c, data, at); break;
                case >= 1 and <= 8: Host.TimelineEvent(c, type, data, at); break;
            }
            c.CallReturn = at + size;
            c.Set16(0x9c, c.U16(0x9c) + 1);
        }
        c.Set16(0x98, c.U16(0x98) + 1);
        if (c.S16(0x9a) >= 0 && c.S16(0x98) >= c.S16(0x9a)) { c.Set16(0x98, 0); c.Set16(0x9c, 0); c.CallReturn = c.TimelineStart; }
    }
}
