// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;

namespace Xeno.Battle;

/// <summary>25 (800ac194): Gears attached to a bone of this one; 800aab34: each frame an attached Gear follows it.</summary>
public sealed partial class GearVm
{
    partial void RegisterAttach()
    {
        // 25 800ac194: the selector (low byte, 800af438) names a Gear (slots 0..0ch); it is attached (+5c = this slot, +5d =
        // argument bit 1: it turns with the bone, +5e = the bone (high byte), +36 = 1). Its offset +6a..+6e: with argument
        // bit 0 its root's place against the bone along the bone's axes (800af2c4 for each pair of axes), else the three
        // operand words.
        Set(0x25, (c, f) =>
        {
            int word = f.U16(), bone = word >> 8;
            int mask = (short)(1 << (Select(c, word & 0xff) & 31));
            int ox = f.U16(), oy = f.U16(), oz = f.U16();
            for (int slot = 0; slot < 13; slot++)
            {
                if (((mask >> slot) & 1) == 0 || Host.Gear(slot) is not { } t) continue;
                t.Set16(0x5e, bone); t.Set8(0x5c, c.Slot); t.Set8(0x5d, f.Argument & 2); t.Set8(0x36, 1);
                if ((f.Argument & 1) == 0) { t.Set16(0x6a, ox); t.Set16(0x6c, oy); t.Set16(0x6e, oz); continue; }
                // 800ac284..800ac43c: the bone's axes are the columns of its +2c rotation (MVMVA of the unit vectors); the
                // root's place relative to the bone's +2c translation.
                var s = c.Skeleton;
                if (bone >= s.Count) throw new GearProgramException($"Gear 25 at 0x{f.Start:x}: bone {bone} of a {s.Count}-record skeleton.");
                var m = s.Matrix(bone, 0x2c);
                var x = new BattlingVector(m.M00, m.M10, m.M20); var y = new BattlingVector(m.M01, m.M11, m.M21); var z = new BattlingVector(m.M02, m.M12, m.M22);
                var ts = t.Skeleton;
                var relative = new BattlingVector(unchecked(ts.S32(0, GearSkeleton.Translation) - s.S32(bone, 0x40)), unchecked(ts.S32(0, GearSkeleton.Translation + 4) - s.S32(bone, 0x44)), unchecked(ts.S32(0, GearSkeleton.Translation + 8) - s.S32(bone, 0x48)));
                int scale = c.S16(0x1c);
                t.Set16(0x6a, Along(relative, y, z, scale)); t.Set16(0x6c, Along(relative, z, x, scale)); t.Set16(0x6e, Along(relative, x, y, scale));
            }
        });
    }

    /// <summary>800af2c4(v, a, b, scale): v along the normal a x b (OuterProduct12 8004a480): (v . n) * 16 /
    /// (SquareRoot0(n . n) + 1) * 256 / scale, as s16.</summary>
    private static int Along(in BattlingVector v, in BattlingVector a, in BattlingVector b, int scale)
    {
        var n = BattlingMath.OuterProduct12(a, b);
        int dot = unchecked(n.X * v.X + n.Y * v.Y + n.Z * v.Z);
        int length = BattlingMath.SquareRoot0(unchecked(n.X * n.X + n.Y * n.Y + n.Z * n.Z)) + 1;
        int value = Divide(unchecked(dot << 4), length);
        value = Divide(unchecked(value << 8), scale);
        return (short)value;
    }

    /// <summary>800aab34 (each battle frame after the controllers and the camera tracks, 800a9df4..800a9e30, for a Gear whose
    /// +5c is below ffh): the Gear it is attached to (800d3368[+5c]; none: +5c = ffh) gives its update switch +34 unless +4a
    /// bit 10h; while +34 is set, with +5d its root turns with the bone (MulMatrix2 80049bdc of the bone's world rotation onto
    /// the root's +0c and +2c), and its root is placed at the bone's drawing frame (+0c of the root, CompMatrix with the
    /// bone's +2c) applied to the offset +6a..+6e (into +0c's translation and the root's +5c..+64).</summary>
    public void Attach(GearController t)
    {
        if (Host.Gear(t.U8(0x5c)) is not { } s) { t.Set8(0x5c, 0xff); return; }
        if ((t.U16(0x4a) & 0x10) == 0) t.Set8(0x34, s.U8(0x34));
        if (t.U8(0x34) == 0) return;
        var ss = s.Skeleton; var ts = t.Skeleton; int bone = t.S16(0x5e);
        if (bone != 0 && bone >= ss.Count) throw new GearProgramException($"Gear {t.Name}: attached to bone {bone} of {s.Name}'s {ss.Count}-record skeleton.");
        if (t.U8(0x5d) != 0)
        {
            var rotation = bone != 0 ? Multiply(ss.Matrix(0, 0x2c), ss.Matrix(bone, 0x2c), default) : ss.Matrix(0, 0x2c);
            Store(ts, 0, 0x0c, Multiply(rotation, ts.Matrix(0, 0x0c), ts.Matrix(0, 0x0c)));
            Store(ts, 0, 0x2c, Multiply(rotation, ts.Matrix(0, 0x2c), ts.Matrix(0, 0x2c)));
        }
        BattlingMatrix frame;
        if (bone != 0) BattlingMath.Compose(ss.Matrix(0, 0x0c), ss.Matrix(bone, 0x2c), out frame); else frame = ss.Matrix(0, 0x0c);
        var p = BattlingMath.ApplyShort(frame, t.S16(0x6a), t.S16(0x6c), t.S16(0x6e), true);
        ts.Set32(0, 0x20, p.X); ts.Set32(0, 0x24, p.Y); ts.Set32(0, 0x28, p.Z);
        ts.Set32(0, GearSkeleton.Translation, p.X); ts.Set32(0, GearSkeleton.Translation + 4, p.Y); ts.Set32(0, GearSkeleton.Translation + 8, p.Z);
    }
}
