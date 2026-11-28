// SPDX-License-Identifier: AGPL-3.0-only
using Wol.Engine.World;
using Xeno.Battle;

namespace Xeno;

/// <summary>A sprite primitive look (<see cref="SpritePrimitiveLook"/>) as the engine sprite style draws it.</summary>
public static class SpritePrimitiveStyle
{
    /// <summary>The engine sprite style's colour, opacity and blend for this look.</summary>
    public static void Apply(this SpritePrimitiveLook look, SpriteStyle style)
    {
        double gain = look.Rate == 3 ? .25 : 1;
        style.TintBypass = look.Raw && look.Rate != 3;
        style.Red = look.Raw ? gain : look.Red / 128.0 * gain; style.Green = look.Raw ? gain : look.Green / 128.0 * gain; style.Blue = look.Raw ? gain : look.Blue / 128.0 * gain;
        style.Opacity = look.Rate == 0 ? .5 : 1;
        style.Blend = look.Rate switch { 1 or 3 => "add", 2 => "subtract", _ => "mix" };
    }
}
