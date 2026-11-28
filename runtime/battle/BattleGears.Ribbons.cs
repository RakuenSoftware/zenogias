// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>One of the battle's two Gear ribbons (800d330a + n*14h; colour columns in the matrix [800d2fc0]).</summary>
public sealed class GearRibbon
{
    /// <summary>+0 (800d330a): the width; 0 = off.</summary>
    public int Width;
    /// <summary>+a: the owning Gear's slot, -1 detached (record +5 set); +c: its bone.</summary>
    public int Owner = -1, Bone;
    /// <summary>+2..+6: the point on the bone (s16).</summary>
    public readonly int[] Offset = new int[3];
    /// <summary>800d3304 + n*14h (-6..-2): the position 800a44c0 gives a lit one each frame (s16).</summary>
    public readonly int[] Position = new int[3];
    /// <summary>[800d2fc0] +2/+8/+e (+ n*2): the colour (record bytes * 10h).</summary>
    public readonly int[] Colour = new int[3];
}

/// <summary>Timeline record 2 (800ae68c) and the VRAM moves of 1a on the battle's state.</summary>
public sealed partial class BattleGears
{
    /// <summary>800d330a + n*14h: the two ribbons the battle draws behind a Gear's bone.</summary>
    public readonly GearRibbon[] Ribbons = [new(), new()];

    /// <summary>800ae68c: enabled (+4): for ribbon +3 below 2, the owner (+5 set: none, else this Gear's slot), bone +6, colour
    /// +7..+9 (* 10h, into the colour matrix's columns), point +a..+e and width +10 (12h bytes); for 2 and up nothing is
    /// written. Disabled: the ribbon's width becomes 0 (6 bytes; retail writes past the two for 2 and up).</summary>
    private void TimelineRibbon(GearController c, byte[] d, int at)
    {
        int n = d[at + 3];
        if (d[at + 4] == 0)
        {
            if (n >= Ribbons.Length) throw new GearProgramException($"Gear {c.Name}: timeline ribbon {n} at 0x{at:x} is switched off past the two ribbons (800d330a + n*14h writes outside them).");
            Ribbons[n].Width = 0; return;
        }
        if (n >= Ribbons.Length) return;
        var r = Ribbons[n];
        r.Owner = d[at + 5] != 0 ? -1 : c.Slot; r.Bone = d[at + 6];
        for (int i = 0; i < 3; i++) { r.Colour[i] = d[at + 7 + i] << 4; r.Offset[i] = (short)(d[at + 0xa + i * 2] | d[at + 0xb + i * 2] << 8); }
        r.Width = d[at + 0x10] | d[at + 0x11] << 8;
    }

    /// <summary>1b / 1c run on the controllers' screen slots (800abccc / 800abefc).</summary>
    public bool HasScreenSlots => true;
    /// <summary>800ae854..800ae928: below +10c the emitter starts (800a32d8).</summary>
    public void StartEmitter(GearController c, int index, int mode, byte[] d, int at) { if (index < c.U8(0x10c)) c.Emitters[index].Set(d[at + 5], mode, d, at); }

    /// <summary>1a -> 8004495c: the presentation owns VRAM (the disc view's decoded textures); headless there is none.</summary>
    public void MoveImage(int x, int y, int width, int height, int toX, int toY) => VramMove?.Invoke(x, y, width, height, toX, toY);
    public Action<int, int, int, int, int, int>? VramMove;
}
