// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// One screen colour effect layer (800b20fc + 0x58 * layer): the colour as 8.8 words (+0 red, +4 green, +8 blue),
/// its per-frame step (+0xc..+0x14), the blend mode (+0x18), active (+0x1a) and frames left (+0x1c), all as
/// 80071d08 sets them and the frame update 80071a8c advances them.
/// </summary>
public sealed class ScreenEffect
{
    public int Red, Green, Blue, RedStep, GreenStep, BlueStep, Mode, Active, Ticks;
}

/// <summary>The field's screen colour effects (f1 drives layer 1). Owned by the running field; the host hands each
/// change to the engine's screen effect.</summary>
public sealed class FieldScreen
{
    public const int Layers = 2;
    public readonly ScreenEffect[] Effects = [new(), new()];
    /// <summary>800b219c..800b219e: the clear colour of the frame (e7; the draw 800756f0 clears to it), black on field entry (80070770).</summary>
    public byte BackgroundRed, BackgroundGreen, BackgroundBlue;
    /// <summary>The fe 26 / fe 27 screen distortion (800b2078..800b20b2).</summary>
    public readonly FieldScreenWarp Warp = new();
    /// <summary>800b249c..800b24a2 (s16): the clip rectangle of draw environment 0 (x, y, width, height), which 80071f64
    /// also gives environment 1 (800ba590..800ba596) with y + 0x100. Field init sets (0, 0, 320, 224) (8007060c); fe 9e
    /// writes it.</summary>
    public short ClipX, ClipY, ClipWidth = 320, ClipHeight = 224;

    /// <summary>800adc08 (s16): 1 keeps a finished layer active (the screen stays black after a fade out). Field init
    /// sets it (80070980); the fade out 80071dcc sets it, the fade in 80071e58 clears it.</summary>
    public short Hold = 1;
    /// <summary>800adc04: the field loop's screen state, 2 while a field runs (80078028); the fades and the frame update
    /// 80071cb4 touch the layers only then.</summary>
    public int Loop = 2;

    /// <summary>
    /// 80071dcc(frames), the fade to black (b4; leaving styles 0 / 6): nothing while the hold is 1; else the hold
    /// becomes 1 and, in a running field, layer 0 starts from 0 towards 0xff00 (step 0xff00 / frames) in mode 2
    /// (subtractive) over the frames. Returns whether the layer started.
    /// </summary>
    public bool FadeOut(int frames)
    {
        if (Hold == 1) return false;
        Hold = 1;
        if (Loop != 2) return false;
        int step = Divide(0xff00, frames);
        Fade(0, step, frames);
        return true;
    }

    /// <summary>
    /// 80071e58(frames), the fade from black (b3; field entry 800a5f0c): nothing while the hold is 0; else the hold
    /// clears and, in a running field, layer 0 starts at 0xff00 with step 0xffff0000 / frames in mode 2 over the
    /// frames. Returns whether the layer started.
    /// </summary>
    public bool FadeIn(int frames)
    {
        if (Hold == 0) return false;
        Hold = 0;
        if (Loop != 2) return false;
        Fade(0xff00, Divide(unchecked((int)0xffff0000), frames), frames);
        return true;
    }

    /// <summary>8007d93c(layer): the layer's full-screen primitive is set up again (800b20dc + 0x58 * layer, drawn by the
    /// engine here) and the layer cleared: colour 0, inactive, no frames left, mode 2.</summary>
    public void Reset(int layer)
    {
        var effect = Effects[layer];
        effect.Red = effect.Green = effect.Blue = 0; effect.Active = 0; effect.Ticks = 0; effect.Mode = 2;
    }

    private void Fade(int value, int step, int frames)
    {
        var effect = Effects[0];
        effect.Red = effect.Green = effect.Blue = value;
        effect.RedStep = effect.GreenStep = effect.BlueStep = step;
        effect.Ticks = (short)frames; effect.Active = 1; effect.Mode = 2;
    }

    /// <summary>The R3000 <c>div</c>: a zero divisor leaves LO = -1 for a non-negative dividend, 1 for a negative one.</summary>
    internal static int Divide(int dividend, int divisor) => divisor == 0 ? (dividend >= 0 ? -1 : 1) : dividend == int.MinValue && divisor == -1 ? dividend : dividend / divisor;

    /// <summary>
    /// 80071d08(layer, frames, r, g, b, mode): the step of each channel is ((value &lt;&lt; 8) - current) / frames (the
    /// R3000 div: 0 frames gives LO -1 for a non-negative difference, 1 for a negative one; the unicorn oracle leaves LO
    /// stale there, so those cases are not generated), frames 800b2118, active 1, mode 800b2114 (layer 1 offsets).
    /// </summary>
    public void Start(int layer, int frames, int red, int green, int blue, int mode)
    {
        var effect = Effects[layer];
        effect.RedStep = Divide(unchecked((red << 8) - effect.Red), frames);           // 80071d30 (no zero check: R3000 div)
        effect.GreenStep = Divide(unchecked((green << 8) - effect.Green), frames);     // 80071d4c
        effect.BlueStep = Divide(unchecked((blue << 8) - effect.Blue), frames);        // 80071d6c
        effect.Ticks = (short)frames; effect.Active = 1; effect.Mode = (short)mode;
    }

    /// <summary>The frame update 80071a8c: an active layer with frames left adds its step to each channel (clamped
    /// to 0..0xff00) and counts down; with none left it stays active only while a channel is nonzero, or while the
    /// 800adc08 hold is 1.</summary>
    public void Frame(int layer, bool hold)
    {
        var effect = Effects[layer];
        if ((short)effect.Active == 0) return;
        if ((short)effect.Ticks <= 0)
        {
            effect.Ticks = 0;
            if (!hold && effect.Red == 0 && effect.Green == 0 && effect.Blue == 0) effect.Active = 0;
            return;
        }
        effect.Red = Clamp(unchecked(effect.Red + effect.RedStep));
        effect.Green = Clamp(unchecked(effect.Green + effect.GreenStep));
        effect.Blue = Clamp(unchecked(effect.Blue + effect.BlueStep));
        effect.Ticks = (short)(effect.Ticks - 1);
    }

    private static int Clamp(int value) => (value >> 8) >= 0x100 ? 0xff00 : value < 0 ? 0 : value;
}
