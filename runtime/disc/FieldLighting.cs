using System;

namespace Xeno.Disc;

/// <summary>
/// The GTE light state a field builds its models with, and the GTE lighting operations the model builders use.
/// 8006fdec sets three lights through 80030a30: light row i = VectorNormalSS(-direction) (80048d68), light colour
/// column i = colour &lt;&lt; 3; it reads all three, then copies light 0 over the stored lights 1 and 2 before setting
/// light 2, so the third row and column repeat light 0. The ambient (back) colour is the stored colour &lt;&lt; 4. It
/// ends with LLM = L x RotMatrix(0,0,0) (80030b14; the angles at 800af990+0xc4 are cleared at 80070bf0), so models
/// built at field load (800714bc) are lit with the world-space light matrix.
/// </summary>
public sealed class FieldLighting
{
    /// <summary>LLM rows (4.12), LCM [channel, light] (4.12), BK per channel.</summary>
    public int[,] Llm { get; } = new int[3, 3];
    public int[,] Lcm { get; } = new int[3, 3];
    public int[] Bk { get; } = new int[3];

    public FieldLighting(FieldViewSetup view)
    {
        int[] order = [0, 1, 0];
        for (int row = 0; row < 3; row++)
        {
            var light = view.Lights[order[row]];
            var (x, y, z) = Normalize(-light.X, -light.Y, -light.Z);
            Llm[row, 0] = x; Llm[row, 1] = y; Llm[row, 2] = z;
            Lcm[0, row] = light.Red << 3; Lcm[1, row] = light.Green << 3; Lcm[2, row] = light.Blue << 3;
        }
        Bk[0] = view.AmbientRed << 4; Bk[1] = view.AmbientGreen << 4; Bk[2] = view.AmbientBlue << 4;
    }

    /// <summary>VectorNormalSS: the vector scaled to length 4096 (rounded toward zero).</summary>
    private static (int, int, int) Normalize(int x, int y, int z)
    {
        double length = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
        if (length == 0) return (0, 0, 0);
        return ((int)(x * 4096 / length), (int)(y * 4096 / length), (int)(z * 4096 / length));
    }

    /// <summary>
    /// NCS/NCT colour for one normal (4.12): IR = clamp0(LLM n >> 12), IR' = clamp0(BK + LCM IR >> 12), out = IR' >> 4
    /// (0..255). NCCS/NCCT multiply by the primitive colour: out = rgb * IR' >> 12.
    /// </summary>
    public (int R, int G, int B) Light(short nx, short ny, short nz, (int R, int G, int B)? color = null)
    {
        Span<long> ir = stackalloc long[3];
        for (int row = 0; row < 3; row++) ir[row] = Math.Clamp(((long)Llm[row, 0] * nx + (long)Llm[row, 1] * ny + (long)Llm[row, 2] * nz) >> 12, 0, 0x7fff);
        Span<int> result = stackalloc int[3];
        for (int channel = 0; channel < 3; channel++)
        {
            long value = Math.Clamp(((long)Bk[channel] * 4096 + Lcm[channel, 0] * ir[0] + Lcm[channel, 1] * ir[1] + Lcm[channel, 2] * ir[2]) >> 12, 0, 0x7fff);
            int input = color is { } c ? channel switch { 0 => c.R, 1 => c.G, _ => c.B } : -1;
            result[channel] = (int)Math.Clamp(input < 0 ? value >> 4 : (input * value) >> 12, 0, 255);
        }
        return (result[0], result[1], result[2]);
    }
}
