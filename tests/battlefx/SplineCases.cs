// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>`splinecases FILE`: each retail case (retail/retail_spline_cases.py: 800c08cc with five points in the MIPS
/// sandbox, the segment callback recorded) against <see cref="BattleSpline.Segments"/> with the overlay's weights.</summary>
internal static class SplineCases
{
    public static int Run(string path, string disc)
    {
        int[] weights; using (var image = Xeno.Disc.XenoDisc.OpenImage(disc)) weights = new Xeno.Disc.BattleOverlayTables(image).SplineWeights();
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, segments = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var points = item.GetProperty("points").EnumerateArray().Select(p => ((short)p[0].GetInt32(), (short)p[1].GetInt32(), (short)p[2].GetInt32())).ToArray();
            var ours = BattleSpline.Segments(weights, points);
            var retail = item.GetProperty("segments").EnumerateArray().Select(s => ((s[0][0].GetInt32(), s[0][1].GetInt32(), s[0][2].GetInt32()), (s[1][0].GetInt32(), s[1][1].GetInt32(), s[1][2].GetInt32()))).ToList();
            string? problem = ours.Count != retail.Count ? $"{ours.Count} segments, retail {retail.Count}" : null;
            for (int k = 0; problem == null && k < ours.Count; k++) if (ours[k] != retail[k]) problem = $"segment {k}: {ours[k]} retail {retail[k]}";
            segments += ours.Count;
            if (problem != null) { failed++; if (failed <= 8) Console.WriteLine($"case {total - 1}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_SPLINE cases={total} failed={failed} segments={segments}");
        return failed == 0 ? 0 : 1;
    }
}
