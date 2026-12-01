// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>
/// One emitter record of a Gear (+110, 70h bytes each, +10c of them; 800aa6e0 marks each inactive). Timeline records 3/4
/// (800ae824) set it up through 800a32d8 after 800a3484 marked it inactive: +0 the bone (s16; -1 inactive), +2 the sample
/// mode (type - 3: 0 screen, 1 world), +3 semitransparency, +4 the frame source (800c3d04), +0c..+10 start and +14..+18 end
/// points, +5c 0, +5e -1, +60 the sampling interval (at most 7), +62 the lifetime, +64..+68 the start colour * 40h and
/// +6a..+6e the colour step ((start - end) * 40h / lifetime). The battle's drawing samples it each frame.
/// </summary>
public sealed class GearEmitter
{
    public int Bone = -1, Mode, Semitransparent, Interval, Lifetime;
    public readonly int[] Start = new int[3], End = new int[3], Colour = new int[3], Step = new int[3];
    public bool Active => Bone >= 0;

    /// <summary>800a3484: the emitter stops (+0 = -1).</summary>
    public void Stop() => Bone = -1;

    /// <summary>800a32d8 with the record's bytes (+5 bone, type - 3 mode, +6 interval, +7 lifetime, +8..+a start colour,
    /// +b..+d end colour, +e..+12 start, +14..+18 end, +1a semitransparency).</summary>
    public void Set(int bone, int mode, byte[] d, int at)
    {
        Bone = (short)bone; Mode = mode; Semitransparent = d[at + 0x1a];
        Interval = d[at + 6] < 7 ? d[at + 6] : 7;
        Lifetime = d[at + 7];
        for (int axis = 0; axis < 3; axis++)
        {
            Start[axis] = (short)(d[at + 0xe + axis * 2] | d[at + 0xf + axis * 2] << 8);
            End[axis] = (short)(d[at + 0x14 + axis * 2] | d[at + 0x15 + axis * 2] << 8);
            Colour[axis] = (short)(d[at + 8 + axis] << 6);
            if (Lifetime == 0) throw new GearProgramException("Gear emitter (800a32d8): a lifetime of 0 divides by zero (break 7).");
            Step[axis] = (short)(((short)Colour[axis] - (d[at + 0xb + axis] << 6)) / (short)Lifetime);
        }
    }
}

/// <summary>
/// One screen slot of a Gear (+118, 30h bytes each, +10e of them; 800a9174.. clears +1a, +4, +8). 1b and timeline record 9
/// start it through 800a3640 (once: an active slot, +1a set, is left alone), 1c and a disabled record 9 release it
/// (800a429c: its captured buffers are freed). The parameters are kept as the instruction gave them; the battle's drawing
/// (the captured rectangle drawn through the curve 800aa820 selects: 1 800a3514, 2 800a3578, 3 800a35c8, else 800a3490)
/// reads them.
/// </summary>
public sealed class GearScreenSlot
{
    public bool Active;
    /// <summary>a1: the slot this one draws from (-1 none); a2: the mode (bit 7 masked off); a3: the flags (| 700h).</summary>
    public int Source = -1, Mode, Flags, Curve;
    /// <summary>The stack arguments of 800a3640 in order (the rectangles, sizes and offsets of the instruction).</summary>
    public int[] Arguments = [];
    public bool Coloured;
}
