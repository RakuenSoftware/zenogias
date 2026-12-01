// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The field's light and depth-cue words, in retail units: the back (ambient) colour 800b225c..800b225e that fe 3f
/// writes and the draw passes hand to SetBackColor (8004a0ec at 80075248 / 80077b18; 0x1e each on field entry,
/// 8007167c); the depth cue e5 sets: colour 800b2190..800b2192, fog colour 800b2194..800b2196, near 800b2198 and far
/// 800b219a (s16), and 800b218e = 1, which switches every model to its depth-cued draw mode (80073e38).
/// </summary>
public sealed class FieldLighting
{
    public byte AmbientRed = 0x1e, AmbientGreen = 0x1e, AmbientBlue = 0x1e;
    public byte CueRed, CueGreen, CueBlue, FogRed, FogGreen, FogBlue;
    public int FogNear, FogFar, Fog;
    /// <summary>800b221c..800b225b as halfwords: the light matrix (rows = light directions, 4096 = 1; then its pad and
    /// translation words) and the colour matrix (column i = light i's red, green, blue). Field init (80071618..80071674,
    /// 80077844) sets light 0 to (0x1f8, -0xfc1, -0x1f8) and every colour row to (0x800, 0, 0): light 0 at half white.
    /// fe 3d writes a light row (index 3*row), fe 3e a colour column (indices 16+row, +3, +6); neither checks the row.</summary>
    public readonly short[] Matrices = [0x1f8, -0xfc1, -0x1f8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                                        0x800, 0, 0, 0x800, 0, 0, 0x800, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    public const int ColourMatrix = 16;
    /// <summary>800b21a0..800b21aa (fe 0c, field init 0x100 x3 then 0x200 x3): no reader in the field overlay or the
    /// executable; kept in their order 21a0, 21a2, 21a4, 21a6, 21a8, 21aa.</summary>
    public readonly short[] Words21a0 = [0x100, 0x100, 0x100, 0x200, 0x200, 0x200];
    /// <summary>The distance lights fe 88 / fe 89 describe, three rows: near colour 800b22e8 + 8 * row (r, g, b s16), far
    /// colour 800b2300 + 8 * row, distance 800b2318 + 4 * row (s32), anchor point 800b2324 + 8 * row (x, y, z s16 at +0,
    /// +2, +4) and anchor actor 800b22e2 + 2 * row (-1 none). Their reader 80086ba8 (colour column = (near - far) / distance
    /// * (distance - |anchor - actor|)) runs from the draw pass 80075224 only while 800b2264 is set, and nothing but field
    /// init (800706d0, 0) writes 800b2264: the rows are kept, never applied.</summary>
    public readonly short[] DistanceNear = new short[9], DistanceFar = new short[9], DistanceAnchor = new short[9];
    public readonly int[] DistanceRange = new int[3];
    public readonly short[] DistanceActor = [-1, -1, -1];
}
