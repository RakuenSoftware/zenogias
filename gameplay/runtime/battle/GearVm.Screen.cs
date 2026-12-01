// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>The Gear's VRAM moves, screen slots (+118) and emitters (+110): 1a 1b 1c and timeline records 3/4 and 9.</summary>
public sealed partial class GearVm
{
    partial void RegisterScreen()
    {
        // 1a 800abc08: MoveImage (8004495c) of the rectangle (w0, w1, (s16 w4 + 1) rounded down to even, w5) to (w2, w3);
        // with argument bit 0 the rectangle and the target move by +90/+92, and nothing moves while +90 is negative.
        Set(0x1a, (c, f) =>
        {
            int x = f.U16(), y = f.U16(), toX = f.U16(), toY = f.U16(), width = f.S16() + 1, height = f.U16();
            width = (width + (width < 0 ? 1 : 0)) & 0xfffe;
            if ((f.Argument & 1) != 0)
            {
                if (c.S16(0x90) < 0) return;
                x += c.U16(0x90); y += c.U16(0x92); toX += c.U16(0x90); toY += c.U16(0x92);
            }
            Host.MoveImage((short)x, (short)y, (short)width, (short)height, (short)toX, (short)toY);
        });
        // 1b 800abccc (the field copy's table maps 1b and 1c to the loop's continuation 801e5974: a two-byte no-op, see
        // IGearHost.HasScreenSlots): with the argument below +10e, screen slot argument starts (800a3640) from the operands; else the
        // 15 operand words are passed over (800abef4).
        Set(0x1b, (c, f) =>
        {
            if (!Host.HasScreenSlots) return;
            if (f.Argument >= c.U8(0x10e)) { f.Cursor += 0x1e; return; }
            int word = f.U16(), source = word & 0xff, mode = (sbyte)(word >> 8);
            int curveWord = f.U16(), flags = curveWord & 0xff, curve = curveWord >> 8;
            var w = new int[8]; for (int i = 0; i < 8; i++) w[i] = f.U16();
            if ((mode & 0x80) != 0)
            {
                // 800abdb8: no slot while +90 is negative (the five words after are passed over).
                if (c.S16(0x90) < 0) { f.Cursor += 0xa; return; }
                w[6] += c.U16(0x94); w[7] += c.U16(0x96);
                if ((flags & 0xf) == 1) { w[0] += c.U16(0x94); w[1] += c.U16(0x96); }
                if (flags >> 4 == 1) { w[3] += c.U16(0x94); w[4] += c.U16(0x96); }
            }
            var tail = new int[5]; for (int i = 0; i < 5; i++) tail[i] = f.S16();
            int[] arguments = [(short)w[0], (short)w[1], (short)w[2], (short)w[3], (short)w[4], (short)w[5], (short)w[6], (short)w[7], .. tail];
            StartScreen(c, f.Argument, source, mode, flags, curve, arguments);
        });
        // 1c 800abefc: with the argument below +10e the screen slot is released (800a429c).
        Set(0x1c, (c, f) => { if (Host.HasScreenSlots && f.Argument < c.U8(0x10e)) c.ScreenSlots[f.Argument].Active = false; });
    }

    /// <summary>800a3640 for 1b and record 9: an inactive slot (+1a clear) becomes active with the parameters; the source
    /// is the slot named (ffh or one past +10e: none), the colour matrix [800d2fc0] is taken for modes 4 and up.</summary>
    private static void StartScreen(GearController c, int index, int source, int mode, int flags, int curve, int[] arguments)
    {
        var slot = c.ScreenSlots[index];
        if (slot.Active) return;
        slot.Active = true;
        slot.Source = source != 0xff && source < c.U8(0x10e) ? source : -1;
        slot.Mode = mode & 0x7f; slot.Coloured = (mode & 0x7f) >= 4; slot.Flags = flags | 0x700; slot.Curve = curve;
        slot.Arguments = arguments;
    }

    /// <summary>800ae824 (records 3 and 4; field copy 801e5f88): emitter +3 stops (800a3484 / 801e0844; an index at or past
    /// +10c stores past the emitter block, which the host resolves); enabled (+4) the host starts it (the battle's 800a32d8
    /// below +10c; the field copy has no start). Returns the record's size.</summary>
    private int TimelineEmitter(GearController c, int type, byte[] d, int at)
    {
        int index = d[at + 3];
        if (index >= c.Emitters.Length) Host.StopEmitterPast(c, index);
        else c.Emitters[index].Stop();
        if (d[at + 4] == 0) return 6;
        Host.StartEmitter(c, index, type - 3, d, at);
        return 0x1c;
    }

    /// <summary>800aec88 (record 9): enabled (+4) and below +10e, screen slot +3 starts (800a3640) from +5 (source), +6 (mode),
    /// +7 (curve), +8..+11 (words), +12 (flags), +13 +14 (bytes) and +16..+1a; with mode bit 80h the words move by +94/+96 and
    /// nothing starts while +90 is negative (the record is not passed: 800aed38 -> 800aee5c). Disabled: the slot is released
    /// (800a429c). Returns the record's size (0: stays).</summary>
    private static int TimelineScreen(GearController c, byte[] d, int at)
    {
        int index = d[at + 3];
        if (d[at + 4] == 0)
        {
            if (index >= c.ScreenSlots.Length) throw new GearProgramException($"Gear {c.Name}: timeline screen slot {index} at 0x{at:x} released past its {c.ScreenSlots.Length} (+10e); 800a429c would read outside +118.");
            c.ScreenSlots[index].Active = false;
            return 6;
        }
        if (index >= c.U8(0x10e)) return 0x1c;
        int mode = d[at + 6], flags = d[at + 0x12];
        int U(int o) => d[at + o] | d[at + o + 1] << 8;
        int a = U(8), b = U(0xa), e = U(0xc), g = U(0xe), h = U(0x10);
        if ((mode & 0x80) != 0)
        {
            if (c.S16(0x90) < 0) return 0;
            a += c.U16(0x94); b += c.U16(0x96);
            if (flags >> 4 == 1) { e += c.U16(0x94); g += c.U16(0x96); }
        }
        int[] arguments = [(short)a, (short)b, 0, (short)e, (short)g, (short)h, (short)a, (short)b, d[at + 0x13], d[at + 0x14], (short)U(0x16), (short)U(0x18), (short)U(0x1a)];
        StartScreen(c, index, d[at + 5], mode, flags, d[at + 7], arguments);
        return 0x1c;
    }
}
