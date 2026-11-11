using Xeno.Battling;

namespace Xeno.Field;

/// <summary>
/// The field's use of the one kernel geometry implementation (<see cref="BattlingMath"/>: RotMatrix 8003f738, CompMatrix
/// 8004931c, VectorNormalS 80048d68/80048dd8, ScaleMatrix 80049dcc, ApplyMatrixSV 80049cec / RotTrans 8004a6dc,
/// OuterProduct12 8004a480) on the projection's <see cref="GteMatrix"/>, and the field overlay's look-at 80073750 built
/// from them.
/// </summary>
public static class PsxGte
{
    private static BattlingMatrix B(in GteMatrix m) => new() { M00 = m.M11, M01 = m.M12, M02 = m.M13, M10 = m.M21, M11 = m.M22, M12 = m.M23, M20 = m.M31, M21 = m.M32, M22 = m.M33, Tx = m.TX, Ty = m.TY, Tz = m.TZ };
    private static GteMatrix G(in BattlingMatrix m) => new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, m.Tx, m.Ty, m.Tz);

    public static GteMatrix RotMatrix(short x, short y, short z) { var m = new BattlingMatrix(); BattlingMath.RotMatrix(x, y, z, ref m); return G(m); }
    public static GteMatrix CompMatrix(in GteMatrix m0, in GteMatrix m1) { BattlingMath.Compose(B(m0), B(m1), out var m); return G(m); }
    /// <summary>MulMatrix 80049bdc (the result replaces the second argument): m0.R * m1.R, m1's translation kept.</summary>
    public static GteMatrix MulMatrix(in GteMatrix m0, in GteMatrix m1) => CompMatrix(m0 with { TX = 0, TY = 0, TZ = 0 }, m1 with { TX = 0, TY = 0, TZ = 0 }) with { TX = m1.TX, TY = m1.TY, TZ = m1.TZ };
    public static GteMatrix ScaleMatrix(in GteMatrix m, int x, int y, int z) { var b = B(m); BattlingMath.ScaleMatrix(ref b, x, y, z); return G(b); }
    /// <summary>NCLIP (as NormalClip 8004a70c and the walkmesh routines issue it): three packed points (x low half, y high
    /// half), MAC0 kept to 32 bits.</summary>
    public static int NormalClip(int a, int b, int c)
    {
        long x0 = (short)a, y0 = (short)(a >> 16), x1 = (short)b, y1 = (short)(b >> 16), x2 = (short)c, y2 = (short)(c >> 16);
        return unchecked((int)(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1));
    }
    /// <summary>8004a54c (MVMVA RT*V0+TR, sf=1, lm=0): the point's IR1..IR3, each saturated to s16 (the SVECTOR it stores).</summary>
    public static (short X, short Y, short Z) RotTransShort(in GteMatrix m, int x, int y, int z)
    {
        var v = RotTrans(m, x, y, z);
        static short S(int value) => (short)System.Math.Clamp(value, -0x8000, 0x7fff);
        return (S(v.X), S(v.Y), S(v.Z));
    }
    public static (int X, int Y, int Z) RotTrans(in GteMatrix m, int x, int y, int z) { var v = BattlingMath.ApplyShort(B(m), x, y, z, true); return (v.X, v.Y, v.Z); }

    /// <summary>
    /// 80073750: the look-at from eye to target with up (16.16 words): forward = VectorNormal of the integer difference,
    /// right = VectorNormal(up x forward), up' = VectorNormal(forward x right); rows right, up', forward; translation
    /// -(R * 3 eye) (80049cec on the integer eye times three, s16).
    /// </summary>
    public static GteMatrix LookAt(Fixed3 eye, Fixed3 target, Fixed3 up)
    {
        static BattlingVector Normal(in BattlingVector v) { BattlingMath.Normalize(v.X, v.Y, v.Z, out var n); return new(n.X, n.Y, n.Z); }
        var f = Normal(new(unchecked(target.X - eye.X) >> 16, unchecked(target.Y - eye.Y) >> 16, unchecked(target.Z - eye.Z) >> 16));
        var r = Normal(BattlingMath.OuterProduct12(new(up.X >> 16, up.Y >> 16, up.Z >> 16), f));
        var u = Normal(BattlingMath.OuterProduct12(f, r));
        var m = new GteMatrix((short)r.X, (short)r.Y, (short)r.Z, (short)u.X, (short)u.Y, (short)u.Z, (short)f.X, (short)f.Y, (short)f.Z, 0, 0, 0);
        var t = BattlingMath.ApplyShort(B(m), (short)(eye.X >> 16) * 3, (short)(eye.Y >> 16) * 3, (short)(eye.Z >> 16) * 3, false);
        return m with { TX = unchecked(-t.X), TY = unchecked(-t.Y), TZ = unchecked(-t.Z) };
    }
}
