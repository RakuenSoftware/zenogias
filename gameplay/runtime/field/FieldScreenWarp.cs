// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The screen distortion of fe 26 / fe 27 (state 800b2078..800b20b2; drawn by 800a4dac each frame from the draw pass
/// 80075638). The frame is copied to VRAM (800a484c builds a 20 x 17 grid of 16-pixel textured quads over it) and redrawn
/// with every vertex of column i moved across by (rcos(800b20b0 + C * i) * A) &gt;&gt; 12 and every vertex of row j moved
/// down by (rcos(800b20b2 + D * j) * B) &gt;&gt; 12, rcos = 8003f8cc; the two phases advance by E and F each frame. The six
/// parameters A..F (800b2080..800b2094, 16.16; their high halves are used) move linearly to the targets 800a4cc4 sets
/// over 800b207c frames.
/// </summary>
public sealed class FieldScreenWarp
{
    public const int Parameters = 6;
    /// <summary>800b2078 (s16): the distortion is drawn. fe 26 sets it (800a4894); fe 27 2 / 3 and the end of a release clear it.</summary>
    public short Active;
    /// <summary>800b207a (s16): set by fe 27 0, the parameters run to 0 and the distortion then ends (800a4edc).</summary>
    public short Release;
    /// <summary>800b207c (s16): frames left of the parameter move.</summary>
    public short Ticks;
    /// <summary>800b2080..800b2094: A (x amplitude), B (y amplitude), C (column phase step), D (row phase step), E (x phase
    /// speed), F (y phase speed), 16.16.</summary>
    public readonly int[] Values = new int[Parameters];
    /// <summary>800b2098..800b20ac: the per-frame step of each parameter.</summary>
    public readonly int[] Steps = new int[Parameters];
    /// <summary>800b20b0 / 800b20b2 (16-bit): the column and row phases.</summary>
    public ushort PhaseX, PhaseY;

    /// <summary>800a4cc4(a..f, frames): frames 0 becomes 1; each step = ((target &lt;&lt; 16) - value) / frames.</summary>
    public void Retarget(System.ReadOnlySpan<int> targets, int frames)
    {
        if (frames == 0) frames = 1;
        for (int index = 0; index < Parameters; index++) Steps[index] = unchecked((targets[index] << 16) - Values[index]) / frames;
        Ticks = (short)frames;
    }

    /// <summary>
    /// The state part of 800a4dac, once a frame while <see cref="Active"/>: frames left step every parameter (one count);
    /// a release with none left zeroes them and ends the distortion; then the phases advance by E and F (high halves).
    /// Returns false when the distortion is not drawn this frame.
    /// </summary>
    public bool Frame()
    {
        if (Active == 0) return false;
        if (Ticks > 0)
        {
            for (int index = 0; index < Parameters; index++) Values[index] = unchecked(Values[index] + Steps[index]);
            Ticks--;
        }
        else if (Release != 0)
        {
            System.Array.Clear(Values); Active = 0;                                         // 800a4ef0..800a4f20
        }
        PhaseX = (ushort)(PhaseX + (short)(Values[4] >> 16));                               // 800a4fb0..800a4fbc
        PhaseY = (ushort)(PhaseY + (short)(Values[5] >> 16));                               // 800a4f5c..800a4fc4
        return true;
    }

    /// <summary>The high half of parameter <paramref name="index"/> as the draw reads it (lh 800b2082 + 4 * index).</summary>
    public short High(int index) => (short)(Values[index] >> 16);
}
