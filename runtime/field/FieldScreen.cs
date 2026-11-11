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

    /// <summary>
    /// 80071d08(layer, frames, r, g, b, mode): the step of each channel is ((value &lt;&lt; 8) - current) / frames,
    /// frames 800b2118, active 1, mode 800b2114 (layer 1 offsets).
    /// </summary>
    public void Start(int layer, int frames, int red, int green, int blue, int mode)
    {
        if (frames == 0) throw new System.InvalidOperationException("Screen effect over 0 frames (80071d08 divides by it).");
        var effect = Effects[layer];
        effect.RedStep = unchecked((int)((long)unchecked((red << 8) - effect.Red) / frames));
        effect.GreenStep = unchecked((int)((long)unchecked((green << 8) - effect.Green) / frames));
        effect.BlueStep = unchecked((int)((long)unchecked((blue << 8) - effect.Blue) / frames));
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
