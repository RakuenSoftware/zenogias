using System;
using System.Buffers.Binary;

namespace Xeno.Field;

/// <summary>
/// The kernel geometry library the field camera and projection call (boot executable), with the geometry coprocessor's
/// arithmetic: MVMVA sums in 44 bits and keeps 32 (MAC), IR saturates to s16, inputs written to V/IR registers keep their
/// low 16 bits. One implementation for every caller; the tables (RotMatrix's sine/cosine pairs at 800523f0, VectorNormal's
/// reciprocal square roots at 80056b94) come from the executable.
/// </summary>
public sealed class PsxGte
{
    private const uint SineTable = 0x800523f0, RootTable = 0x80056b94;
    private readonly byte[] _executable;
    private readonly uint _load;

    private PsxGte(byte[] executable) { _executable = executable; _load = BinaryPrimitives.ReadUInt32LittleEndian(executable.AsSpan(24)); }
    public static PsxGte FromExecutable(byte[] executable) => new(executable);

    private int Word(uint address) => BinaryPrimitives.ReadInt32LittleEndian(_executable.AsSpan((int)(address - _load) + 2048));
    private short Half(uint address) => BinaryPrimitives.ReadInt16LittleEndian(_executable.AsSpan((int)(address - _load) + 2048));

    private static short S16(long value) => unchecked((short)value);
    private static int Saturate(long value) => (int)Math.Clamp(value, -0x8000, 0x7fff);
    /// <summary>One MVMVA row: three products summed in 44 bits (each partial sum wraps there), shifted, kept to 32.</summary>
    private static int Row(long start, long a0, long b0, long a1, long b1, long a2, long b2, int shift)
    {
        static long Wrap44(long value) => ((value + (1L << 43)) & ((1L << 44) - 1)) - (1L << 43);
        long sum = Wrap44(start + a0 * b0); sum = Wrap44(sum + a1 * b1); sum = Wrap44(sum + a2 * b2);
        return unchecked((int)(sum >> shift));
    }

    /// <summary>MVMVA sf=1 with the rotation matrix: MAC = (T &lt;&lt; 12 + R * V) &gt;&gt; 12 (T zero without translation).</summary>
    public static (int X, int Y, int Z) Mvmva(in GteMatrix m, short x, short y, short z, bool translate)
    {
        long tx = translate ? (long)m.TX << 12 : 0, ty = translate ? (long)m.TY << 12 : 0, tz = translate ? (long)m.TZ << 12 : 0;
        return (Row(tx, m.M11, x, m.M12, y, m.M13, z, 12), Row(ty, m.M21, x, m.M22, y, m.M23, z, 12), Row(tz, m.M31, x, m.M32, y, m.M33, z, 12));
    }

    /// <summary>RotMatrix 8003f738: the rotation for angles (x, y, z, 4096 per turn) from the sine/cosine pairs.</summary>
    public GteMatrix RotMatrix(short ax, short ay, short az)
    {
        (int Sin, int Cos) Pair(int angle) { int word = Word(SineTable + 4u * (uint)(angle & 0xfff)); return ((short)word, word >> 16); }
        var (sx, cx) = Pair(ax); var (sy, cy) = Pair(ay); var (sz, cz) = Pair(az);
        int nsy = -sy;
        int m11 = (cz * cy) >> 12;
        int t0 = (cz * nsy) >> 12;
        int m21 = ((sz * cx) >> 12) - ((t0 * sx) >> 12);
        int m31 = ((t0 * cx) >> 12) + ((sz * sx) >> 12);
        int m12 = (-(sz * cy)) >> 12;
        int t1 = (sz * nsy) >> 12;
        int m22 = ((cz * cx) >> 12) + ((t1 * sx) >> 12);
        int m32 = ((cz * sx) >> 12) - ((t1 * cx) >> 12);
        int m13 = sy, m23 = (-(cy * sx)) >> 12, m33 = (cy * cx) >> 12;
        return new(S16(m11), S16(m12), S16(m13), S16(m21), S16(m22), S16(m23), S16(m31), S16(m32), S16(m33), 0, 0, 0);
    }

    /// <summary>CompMatrix 8004931c: R = m0.R * m1.R (IR, saturated), T = m0.R * s16(m1.T) &gt;&gt; 12 (MAC) + m0.T.</summary>
    public static GteMatrix CompMatrix(in GteMatrix m0, in GteMatrix m1)
    {
        var c0 = Mvmva(m0, m1.M11, m1.M21, m1.M31, false); var c1 = Mvmva(m0, m1.M12, m1.M22, m1.M32, false); var c2 = Mvmva(m0, m1.M13, m1.M23, m1.M33, false);
        var t = Mvmva(m0, S16(m1.TX), S16(m1.TY), S16(m1.TZ), false);
        return new(S16(Saturate(c0.X)), S16(Saturate(c1.X)), S16(Saturate(c2.X)), S16(Saturate(c0.Y)), S16(Saturate(c1.Y)), S16(Saturate(c2.Y)),
            S16(Saturate(c0.Z)), S16(Saturate(c1.Z)), S16(Saturate(c2.Z)), unchecked(t.X + m0.TX), unchecked(t.Y + m0.TY), unchecked(t.Z + m0.TZ));
    }

    /// <summary>MulMatrix 80049bdc (the result replaces the second argument): m0.R * m1.R, m1's translation kept.</summary>
    public static GteMatrix MulMatrix(in GteMatrix m0, in GteMatrix m1) => CompMatrix(m0, m1 with { TX = 0, TY = 0, TZ = 0 }) with { TX = m1.TX, TY = m1.TY, TZ = m1.TZ };

    /// <summary>ScaleMatrix 80049dcc: column j of the rotation times scale j, &gt;&gt; 12, kept to 16 bits.</summary>
    public static GteMatrix ScaleMatrix(in GteMatrix m, int sx, int sy, int sz)
    {
        short S(short value, int scale) => S16(unchecked(value * scale) >> 12);
        return m with { M11 = S(m.M11, sx), M12 = S(m.M12, sy), M13 = S(m.M13, sz), M21 = S(m.M21, sx), M22 = S(m.M22, sy), M23 = S(m.M23, sz), M31 = S(m.M31, sx), M32 = S(m.M32, sy), M33 = S(m.M33, sz) };
    }

    /// <summary>RotTrans 8004a6dc: MAC of R * s16(v) + T.</summary>
    public static (int X, int Y, int Z) RotTrans(in GteMatrix m, int x, int y, int z) => Mvmva(m, S16(x), S16(y), S16(z), true);

    /// <summary>
    /// VectorNormal 80048d7c: the components as s16 squared (SQR sf=0) and summed; the sum's leading zeros (even) pick a
    /// reciprocal square root from the table (8 normalised bits, 80048e40), GPF sf=0 multiplies, each result &gt;&gt; (31 - lz) / 2.
    /// </summary>
    public (int X, int Y, int Z) VectorNormal(int x, int y, int z)
    {
        int vx = S16(x), vy = S16(y), vz = S16(z);
        int sum = unchecked(vx * vx + vy * vy + vz * vz);
        int zeros = sum >= 0 ? System.Numerics.BitOperations.LeadingZeroCount((uint)sum) : System.Numerics.BitOperations.LeadingZeroCount(~(uint)sum);
        int even = zeros & ~1, shift = (31 - even) >> 1;
        int top = even - 24 >= 0 ? sum << (even - 24) : sum >> (24 - even);
        short root = Half(RootTable + (uint)((top - 0x40) * 2));
        return (unchecked(root * vx) >> shift, unchecked(root * vy) >> shift, unchecked(root * vz) >> shift);
    }

    /// <summary>OuterProduct12 8004a480: a x b with a's components (s16) on the matrix diagonal and b (s16) in IR, OP sf=1.</summary>
    public static (int X, int Y, int Z) OuterProduct12((int X, int Y, int Z) a, (int X, int Y, int Z) b)
    {
        long d1 = S16(a.X), d2 = S16(a.Y), d3 = S16(a.Z), i1 = S16(b.X), i2 = S16(b.Y), i3 = S16(b.Z);
        return (unchecked((int)((d2 * i3 - d3 * i2) >> 12)), unchecked((int)((d3 * i1 - d1 * i3) >> 12)), unchecked((int)((d1 * i2 - d2 * i1) >> 12)));
    }

    /// <summary>
    /// 80073750: the look-at from eye to target with up (16.16 words): forward = normalised integer difference, right =
    /// normalised up x forward, up' = normalised forward x right; rows right, up', forward (s16); translation = -(R * 3 eye)
    /// (ApplyMatrixLV 80049cec on the integer eye times three, kept to 16 bits).
    /// </summary>
    public GteMatrix LookAt(Fixed3 eye, Fixed3 target, Fixed3 up)
    {
        var f = VectorNormal(unchecked(target.X - eye.X) >> 16, unchecked(target.Y - eye.Y) >> 16, unchecked(target.Z - eye.Z) >> 16);
        var r = VectorNormal(OuterProduct12((up.X >> 16, up.Y >> 16, up.Z >> 16), f));
        var u = VectorNormal(OuterProduct12(f, r));
        var m = new GteMatrix(S16(r.X), S16(r.Y), S16(r.Z), S16(u.X), S16(u.Y), S16(u.Z), S16(f.X), S16(f.Y), S16(f.Z), 0, 0, 0);
        var t = Mvmva(m, S16((short)(eye.X >> 16) * 3), S16((short)(eye.Y >> 16) * 3), S16((short)(eye.Z >> 16) * 3), false);
        return m with { TX = unchecked(-t.X), TY = unchecked(-t.Y), TZ = unchecked(-t.Z) };
    }

    private (int X, int Y, int Z) VectorNormal((int X, int Y, int Z) v) => VectorNormal(v.X, v.Y, v.Z);
}
