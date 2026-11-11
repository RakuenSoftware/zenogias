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
/// matrix 800afa64 with the actor's model matrix (field entity +0xc) through CompMatrix 8004931c, set it as the GTE
/// rotation and translation (80049efc / 80049f8c) and project the local point (0, lift, 0) with RotTransPers 8004a64c.
/// The GTE parts (RTPS with the unsigned Newton-Raphson division, IR saturation) follow the hardware.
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

    /// <summary>CompMatrix 8004931c: m0.R * m1.R (each product &gt;&gt; 12, saturated to s16) and m0.R * m1.T &gt;&gt; 12 + m0.T.</summary>
    public static GteMatrix Compose(in GteMatrix m0, in GteMatrix m1)
    {
        var r = new short[9];
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
            {
                long sum = 0; for (int k = 0; k < 3; k++) sum += (long)m0[row, k] * m1[k, column];
                r[row * 3 + column] = (short)Saturate16(sum >> 12);
            }
        long[] t = new long[3]; int[] mt = [m1.TX, m1.TY, m1.TZ], ot = [m0.TX, m0.TY, m0.TZ];
        for (int row = 0; row < 3; row++) { long sum = 0; for (int k = 0; k < 3; k++) sum += (long)m0[row, k] * mt[k]; t[row] = (sum >> 12) + ot[row]; }
        return new(r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7], r[8], (int)t[0], (int)t[1], (int)t[2]);
    }

    /// <summary>RotTransPers 8004a64c (RTPS, sf=1, lm=0): the screen point of <paramref name="vector"/>.</summary>
    public static (int X, int Y) RotTransPers(in GteMatrix m, (int X, int Y, int Z) vector, int h)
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
        int sx = (int)Math.Clamp((n * ir1 + ((long)OffsetX << 16)) >> 16, -0x400, 0x3ff);
        int sy = (int)Math.Clamp((n * ir2 + ((long)OffsetY << 16)) >> 16, -0x400, 0x3ff);
        return (sx, sy);
    }

    /// <summary>8007f814 / 80086200: the screen point of the actor's local (0, lift, 0).</summary>
    public static (int X, int Y) ActorPoint(in GteMatrix view, in GteMatrix actor, int lift, int h) => RotTransPers(Compose(view, actor), (0, lift, 0), h);

    /// <summary>
    /// The view matrix of a look-at from <paramref name="eye"/> to <paramref name="target"/> (integer field units, y down):
    /// rows r = up x f, u = f x r, f with up (0, 0x1000, 0) (80073750, up stored at 800af8a4 by 80072658), each normalised
    /// to 4.12, translation -R * eye. The normalisation is computed in double precision, not by VectorNormal 80048d7c.
    /// </summary>
    public static GteMatrix LookAt((int X, int Y, int Z) eye, (int X, int Y, int Z) target)
    {
        double fx = target.X - eye.X, fy = target.Y - eye.Y, fz = target.Z - eye.Z;
        double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz); if (fl == 0) return GteMatrix.Identity;
        fx /= fl; fy /= fl; fz /= fl;
        // r = up x f with up = (0, 1, 0): (fz, 0, -fx)
        double rx = fz, ry = 0, rz = -fx, rl = Math.Sqrt(rx * rx + rz * rz); if (rl == 0) { rx = 1; rl = 1; }
        rx /= rl; rz /= rl;
        double ux = fy * rz - fz * ry, uy = fz * rx - fx * rz, uz = fx * ry - fy * rx;
        short Q(double value) => (short)Math.Clamp(Math.Round(value * 4096), -0x8000, 0x7fff);
        short[] r = [Q(rx), Q(ry), Q(rz), Q(ux), Q(uy), Q(uz), Q(fx), Q(fy), Q(fz)];
        int T(int row) => (int)-(((long)r[row * 3] * eye.X + (long)r[row * 3 + 1] * eye.Y + (long)r[row * 3 + 2] * eye.Z) >> 12);
        return new(r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7], r[8], T(0), T(1), T(2));
    }
}
