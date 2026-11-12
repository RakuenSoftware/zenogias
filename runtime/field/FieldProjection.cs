using System;

namespace Xeno.Field;

/// <summary>A GTE matrix: rotation in 4.12 (rows) and a translation in integer units.</summary>
public readonly record struct GteMatrix(short M11, short M12, short M13, short M21, short M22, short M23, short M31, short M32, short M33, int TX, int TY, int TZ)
{
    public static readonly GteMatrix Identity = new(0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000, 0, 0, 0);
    public short this[int row, int column] => (row * 3 + column) switch { 0 => M11, 1 => M12, 2 => M13, 3 => M21, 4 => M22, 5 => M23, 6 => M31, 7 => M32, _ => M33 };
}

/// <summary>One RTPS result: the screen point (SX2, SY2), the depth SZ3 and the FLAG bits the step raised.</summary>
public readonly record struct GteProjection(int X, int Y, int Z, uint Flag);

/// <summary>
/// The one field screen projection: 8007f814 (dialogue openers) and 80086200 (positional sound) both compose the view
/// matrix 800afa64 (<see cref="FieldCamera.ViewMatrix"/>) with the actor's model matrix (field entity +0xc) through
/// CompMatrix 8004931c (<see cref="PsxGte"/>), set it as the GTE rotation and translation (80049efc / 80049f8c) and project
/// the local point (0, lift, 0) with RotTransPers 8004a64c. RTPS follows the hardware (unsigned Newton-Raphson division,
/// IR saturation).
/// </summary>
public static class FieldProjection
{
    /// <summary>Screen offset (OFX, OFY) of the 320x224 field frame and the GTE H (SetGeomScreen, a0's distance).</summary>
    public const int OffsetX = 160, OffsetY = 112;

    private static readonly ushort[] Unr = BuildUnr();
    private static ushort[] BuildUnr()
    {
        var table = new ushort[0x101];
        for (int index = 0; index < table.Length; index++) table[index] = (ushort)Math.Max(0, (0x40000 / (index + 0x100) + 1) / 2 - 0x101);
        return table;
    }

    private static int Saturate16(long value) => (int)Math.Clamp(value, -0x8000, 0x7fff);

    /// <summary>RotTransPers 8004a64c (RTPS, sf=1, lm=0): the screen point of <paramref name="vector"/> with the GTE screen
    /// offset (OFX, OFY) of the caller's draw context (the field's by default).</summary>
    public static (int X, int Y) RotTransPers(in GteMatrix m, (int X, int Y, int Z) vector, int h, int offsetX = OffsetX, int offsetY = OffsetY)
    {
        var point = Rtps(m, vector, h, offsetX, offsetY); return (point.X, point.Y);
    }

    /// <summary>One RTPS step (sf=1, lm=0) as the hardware computes it: MAC1..3 = (TR &lt;&lt; 12 + R.V) &gt;&gt; 12, IR1/IR2
    /// saturated to s16, SZ3 = MAC3 clamped to 0..0xffff, the unsigned Newton-Raphson division of H by SZ3 (0x1ffff when
    /// H &gt;= SZ3 * 2), SX2/SY2 clamped to -0x400..0x3ff. <see cref="GteProjection.Flag"/> holds the FLAG bits this step
    /// raises: MAC1..3 overflow (30..25, beyond 44 bits), IR1 / IR2 saturated (24, 23), SZ3 clamped (18), the division
    /// overflow (17), SX2 / SY2 clamped (14, 13); bit 31 is their summary (bits 30..23 and 18..13). The depth-cue MAC0 /
    /// IR0 (16, 15, 12) are not computed (no caller reads them).</summary>
    public static GteProjection Rtps(in GteMatrix m, (int X, int Y, int Z) vector, int h, int offsetX, int offsetY)
    {
        uint flag = 0; long[] mac = new long[3]; int[] tr = [m.TX, m.TY, m.TZ]; int[] v = [(short)vector.X, (short)vector.Y, (short)vector.Z];
        for (int row = 0; row < 3; row++)
        {
            long sum = (long)tr[row] * 0x1000; for (int k = 0; k < 3; k++) sum += (long)m[row, k] * v[k];
            if (sum >= 1L << 43) flag |= 1u << (30 - row); else if (sum < -(1L << 43)) flag |= 1u << (27 - row);
            mac[row] = (long)(int)(sum >> 12);
        }
        if (mac[0] is < -0x8000 or > 0x7fff) flag |= 1u << 24;
        if (mac[1] is < -0x8000 or > 0x7fff) flag |= 1u << 23;
        int ir1 = Saturate16(mac[0]), ir2 = Saturate16(mac[1]);
        if (mac[2] is < 0 or > 0xffff) flag |= 1u << 18;
        int sz = (int)Math.Clamp(mac[2], 0, 0xffff);
        long n;
        if (h < sz * 2)
        {
            int shift = 0; while (shift < 16 && (sz << shift & 0x8000) == 0) shift++;
            long numerator = (long)h << shift, divisor = (long)sz << shift;
            long u = Unr[(divisor - 0x7fc0) >> 7] + 0x101;
            divisor = (0x2000080 - divisor * u) >> 8;
            divisor = (0x0000080 + divisor * u) >> 8;
            n = Math.Min(0x1ffff, (numerator * divisor + 0x8000) >> 16);
        }
        else { n = 0x1ffff; flag |= 1u << 17; }
        long x = (n * ir1 + ((long)offsetX << 16)) >> 16, y = (n * ir2 + ((long)offsetY << 16)) >> 16;
        if (x is < -0x400 or > 0x3ff) flag |= 1u << 14;
        if (y is < -0x400 or > 0x3ff) flag |= 1u << 13;
        if ((flag & 0x7f87e000) != 0) flag |= 0x80000000;
        return new((int)Math.Clamp(x, -0x400, 0x3ff), (int)Math.Clamp(y, -0x400, 0x3ff), sz, flag);
    }

    /// <summary>8007f814 / 80086200: CompMatrix(view 800afa64, the actor's model matrix field entity +0xc) and the screen
    /// point of the local (0, lift, 0).</summary>
    public static (int X, int Y) ActorPoint(in GteMatrix view, in GteMatrix actor, int lift, int h) => RotTransPers(PsxGte.CompMatrix(view, actor), (0, lift, 0), h);

    /// <summary>The actor's model matrix (field entity +0xc): RotMatrix of its rotation (+0x50/+0x52/+0x54) scaled by the
    /// script entity's scale (+0xf4/+0xf6/+0xf8, 0x1000 at creation 80080cc8; 80072254), translation its position in
    /// field units.</summary>
    public static GteMatrix ActorMatrix(FieldActor actor, Fixed3 position, int scaleX = 0x1000, int scaleY = 0x1000, int scaleZ = 0x1000)
        => PsxGte.ScaleMatrix(PsxGte.RotMatrix((short)actor.RotationX, (short)actor.RotationY, (short)actor.RotationZ), scaleX, scaleY, scaleZ) with { TX = position.X >> 16, TY = position.Y >> 16, TZ = position.Z >> 16 };
}
