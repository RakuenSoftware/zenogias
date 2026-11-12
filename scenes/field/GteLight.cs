using Godot;
using System;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The GTE's light on lit models as the engine draws it: retail lights a face in the texture's own (gamma) space, texel x
/// RGBC/80h x (BK + LCM max(0, L.n)) with BK and LCM in units of 800h = 1 (NCS's >> 4 makes 800h the GTE value 80h of an unchanged texel) (back colour SetBackColor, light colour
/// SetColorMatrix); the engine lights in linear space, so the ambient is BK^2.2 and the directional light
/// (BK + LCM)^2.2 - BK^2.2, which gives retail's brightness on the faces that face the light and on those that face away.
/// One conversion for every lit scene (the Gear merchant 801d5d38, the battle 801e74d0..801e7570).
/// </summary>
public static class GteLight
{
    /// <param name="back">The back colour per channel, 1 = 80h in a GTE colour byte (800h as BK).</param>
    /// <param name="colour">Light 0's colour per channel, 1 = 800h in the colour matrix.</param>
    /// <param name="direction">Light 0's direction in retail axes (y down); converted with y flipped.</param>
    public static Error Apply(FieldScene scene, string light, (double R, double G, double B) back, (double R, double G, double B) colour, Vector3 direction)
    {
        static float Linear(double value) => (float)Math.Pow(Math.Max(0, value), 2.2);
        var ambient = new Color(Linear(back.R), Linear(back.G), Linear(back.B));
        var lit = new Color(Linear(back.R + colour.R) - ambient.R, Linear(back.G + colour.G) - ambient.G, Linear(back.B + colour.B) - ambient.B);
        var toward = new Vector3(direction.X, -direction.Y, direction.Z);
        scene.PrepareDirectionalLight(light);
        var result = scene.SetAmbientLight(ambient, true);
        return result != Error.Ok ? result : scene.SetDirectionalLight(light, lit, toward.IsZeroApprox() ? Vector3.Down : toward.Normalized(), true);
    }
}
