// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;

namespace Xeno;

/// <summary>
/// The light the battle gives its lit models (the Gears): the combat interface program reads it from the arena configuration
/// ([800658c8], the same block the camera reads at +47ch / +482h) at battle start (801e74d0..801e7570):
/// <list type="bullet">
/// <item>the light matrix (SetLightMatrix): light 0's direction (+464h, +466h, +468h), 4096 = 1, the other rows 0;</item>
/// <item>the colour matrix (SetColorMatrix 80049f5c, pointer kept at 800d2fc0 and set again each frame at 800a9e50):
/// light 0's red, green and blue (+46ch, +46eh, +470h), the other columns 0;</item>
/// <item>the back colour (SetBackColor 8004a0ec, again each frame per model at 800a9ec8): (+474h, +475h, +476h).</item>
/// </list>
/// The models' faces are lit by the GTE's normal-colour operations: (back colour × 16 + colour × max(0, light · normal)) / 16,
/// where 80h leaves a texel as it is; so the ambient is the back byte / 80h and the light colour word / 800h. Drawn as the
/// engine's ambient and one directional light, which reach only the shaded materials (rig parts: the arena and the sprites
/// are unshaded), through the one GTE light conversion (<see cref="GteLight"/>, shared with the Gear merchant). Not modelled: 800a9e9c's per-model back colour
/// while bit (model) of 800c3d14 is set (the arena tint's fade, 800a9ba0).
/// </summary>
public partial class DiscBattleView
{
    private const string GearLight = "battle-light-0";

    private void LightModels(byte[] configuration)
    {
        short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(configuration.AsSpan(at));
        int lx = S(0x464), ly = S(0x466), lz = S(0x468), red = (ushort)S(0x46c), green = (ushort)S(0x46e), blue = (ushort)S(0x470);
        byte backRed = configuration[0x474], backGreen = configuration[0x475], backBlue = configuration[0x476];
        GD.Print($"XENO_BATTLE_LIGHT direction=({lx},{ly},{lz}) colour=({red:x},{green:x},{blue:x}) back=({backRed:x},{backGreen:x},{backBlue:x})");
        // The back bytes: 80h = 1; the configuration's light colour words: 800h = 1 (as this light has been drawn since battlehud1).
        if (GteLight.Apply(Field, GearLight, (backRed / 128.0, backGreen / 128.0, backBlue / 128.0), (red / 2048.0, green / 2048.0, blue / 2048.0), new Vector3(lx, ly, lz)) != Error.Ok)
            throw new InvalidOperationException("Cannot light the battle's models.");
    }

    /// <summary>A Gear's back colour this frame (800a9e84..800a9ec8): while its bit of 800c3d14 is set, the pulsing one 800a9a50
    /// computes (sp + 20h..22h), else the arena's (+474h..+476h: the light's own, null). 80h = 1.</summary>
    private Vector3? GearTargetBack(int slot) =>
        Playback.Gears is { } gears && gears.TargetBack(slot, out byte r, out byte g, out byte b) ? new Vector3(r / 128f, g / 128f, b / 128f) : null;
}
