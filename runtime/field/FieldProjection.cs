using System;

namespace Xeno.Field;

/// <summary>A GTE matrix: rotation in 4.12 (rows) and a translation in integer units.</summary>
public readonly record struct GteMatrix(short M11, short M12, short M13, short M21, short M22, short M23, short M31, short M32, short M33, int TX, int TY, int TZ)
{
    public static readonly GteMatrix Identity = new(0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000, 0, 0, 0);
    public short this[int row, int column] => (row * 3 + column) switch { 0 => M11, 1 => M12, 2 => M13, 3 => M21, 4 => M22, 5 => M23, 6 => M31, 7 => M32, _ => M33 };
}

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
        long[] mac = new long[3]; int[] tr = [m.TX, m.TY, m.TZ]; int[] v = [vector.X, vector.Y, vector.Z];
        for (int row = 0; row < 3; row++) { long sum = (long)tr[row] * 0x1000; for (int k = 0; k < 3; k++) sum += (long)m[row, k] * v[k]; mac[row] = sum >> 12; }
        int ir1 = Saturate16(mac[0]), ir2 = Saturate16(mac[1]); int sz = (int)Math.Clamp(mac[2], 0, 0xffff);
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
        else n = 0x1ffff;
        int sx = (int)Math.Clamp((n * ir1 + ((long)offsetX << 16)) >> 16, -0x400, 0x3ff);
        int sy = (int)Math.Clamp((n * ir2 + ((long)offsetY << 16)) >> 16, -0x400, 0x3ff);
        return (sx, sy);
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
