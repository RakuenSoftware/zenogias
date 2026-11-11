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
}
