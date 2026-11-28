// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno.Tests.FieldVm;

/// <summary>lighting: every field's light rows (8006fdec) through the one kernel VectorNormalS (BattlingMath.Normalize),
/// compared with the float normalization the field lighting used before (reports the rows and model colours that differ).</summary>
internal static class LightingCheck
{
    private static (int, int, int) Float(int x, int y, int z)
    {
        double length = Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
        if (length == 0) return (0, 0, 0);
        return ((int)(x * 4096 / length), (int)(y * 4096 / length), (int)(z * 4096 / length));
    }

    public static int Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        int fields = 0, lit = 0, rows = 0, differing = 0, maxDelta = 0, samples = 0, colourDiffers = 0, colourDelta = 0;
        for (int field = 0; field < 730; field++)
        {
            FieldArchive archive;
            try { archive = FieldArchive.Load(disc, field); } catch (Exception) { continue; }
            fields++;
            var view = FieldViewSetup.Read(archive.View); var lighting = new FieldLighting(view);
            int[] order = [0, 1, 0]; bool any = false;
            for (int row = 0; row < 3; row++)
            {
                var light = view.Lights[order[row]]; if (light.X == 0 && light.Y == 0 && light.Z == 0) continue;
                any = true; rows++;
                var (x, y, z) = Float(-light.X, -light.Y, -light.Z);
                int delta = Math.Max(Math.Abs(x - lighting.Llm[row, 0]), Math.Max(Math.Abs(y - lighting.Llm[row, 1]), Math.Abs(z - lighting.Llm[row, 2])));
                if (delta != 0) { differing++; maxDelta = Math.Max(maxDelta, delta); }
            }
            if (any)
            {
                lit++;
                var old = new FieldLighting(view);
                for (int row = 0; row < 3; row++) { var l = view.Lights[order[row]]; var (x, y, z) = Float(-l.X, -l.Y, -l.Z); old.Llm[row, 0] = x; old.Llm[row, 1] = y; old.Llm[row, 2] = z; }
                for (int a = -4096; a <= 4096; a += 512) for (int b = -4096; b <= 4096; b += 512) for (int c = -4096; c <= 4096; c += 1024)
                {
                    samples++; var n = old.Light((short)a, (short)b, (short)c); var m = lighting.Light((short)a, (short)b, (short)c);
                    int d = Math.Max(Math.Abs(n.R - m.R), Math.Max(Math.Abs(n.G - m.G), Math.Abs(n.B - m.B)));
                    if (d != 0) { colourDiffers++; colourDelta = Math.Max(colourDelta, d); }
                }
            }
        }
        Console.WriteLine($"LIGHTING fields={fields} lit={lit} rows={rows} differing_rows={differing} max_delta={maxDelta} colour_samples={samples} colours_differing={colourDiffers} max_colour_delta={colourDelta}");
        return 0;
    }
}
