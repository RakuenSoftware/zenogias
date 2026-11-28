// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The GTE's light on lit models: retail lights each vertex by the normal-colour operations (NCS / NCT: IR = max(0, LLM.n &gt;&gt; 12),
/// MAC = BK + LCM.IR &gt;&gt; 12, colour = MAC &gt;&gt; 4 saturated to 8 bits, 80h leaving a texel as it is) and the GPU modulates
/// the texel by the colour interpolated in its own (gamma) space. Drawn as the engine's per-vertex display-space light
/// (<see cref="VertexLight"/>) over the models' light normals (<see cref="Xeno.Disc.MeshGroup.LightNormals"/>), with the
/// GTE's steps (<see cref="Xeno.Field.GteColourSteps"/>); BK and LCM in units of 800h = 1 (the colour's 80h).
/// The scene's ambient and directional light carry the same light for shaded surfaces without light normals (linear space:
/// the ambient BK^2.2, the light (BK + LCM)^2.2 - BK^2.2). One conversion for every lit scene (the Gear merchant 801d5d38,
/// the battle 801e74d0..801e7570).
/// </summary>
public static class GteLight
{
    /// <param name="back">The back colour per channel, 1 = 80h in a GTE colour byte (800h as BK).</param>
    /// <param name="colour">Light 0's colour per channel, 1 = 800h in the colour matrix.</param>
    /// <param name="direction">Light 0's row of the light matrix in retail axes (y down), 4096 = 1 (its length kept); converted with y flipped.</param>
    public static Error Apply(FieldScene scene, string light, (double R, double G, double B) back, (double R, double G, double B) colour, Vector3 direction)
    {
        static float Linear(double value) => (float)Math.Pow(Math.Max(0, value), 2.2);
        var ambient = new Color(Linear(back.R), Linear(back.G), Linear(back.B));
        var lit = new Color(Linear(back.R + colour.R) - ambient.R, Linear(back.G + colour.G) - ambient.G, Linear(back.B + colour.B) - ambient.B);
        var toward = new Vector3(direction.X, -direction.Y, direction.Z);
        scene.PrepareDirectionalLight(light);
        var result = scene.SetAmbientLight(ambient, true);
        if (result == Error.Ok) result = scene.SetDirectionalLight(light, lit, toward.IsZeroApprox() ? Vector3.Down : toward.Normalized(), true);
        if (result != Error.Ok) return result;
        return scene.SetVertexLight(new VertexLight(new Vector3((float)back.R, (float)back.G, (float)back.B), [toward / 4096f],
            [new Vector3((float)colour.R, (float)colour.G, (float)colour.B)], Xeno.Field.GteColourSteps.Normal, Xeno.Field.GteColourSteps.Shade, Xeno.Field.GteColourSteps.Limit));
    }
}
