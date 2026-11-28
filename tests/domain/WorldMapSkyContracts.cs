// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>The sky (WorldMapSky) against tests/validate_worldmap_sky.py: per frame the horizon's quads (80073b04) and the
/// gradient's bands (800737ec) row for row in link order (slot, corners, colours, code, page, CLUT, texels), and the
/// horizon's draw-mode packets (texture window 128 texels wide, then cleared).</summary>
internal static class WorldMapSkyContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        int cases = 0, frames = 0, bands = 0, horizon = 0, skipped = 0;
        foreach (var expected in document.RootElement.EnumerateArray())
        {
            string name = $"progress {expected.GetProperty("progress").GetInt32()}";
            var package = WorldMapPackage.Load(set, 1, expected.GetProperty("record").GetInt32()); var program = package.Program;
            var modes = expected.GetProperty("modes").EnumerateArray().Select(e => e.GetString()!).ToArray();
            // 800453ac: {len 2} then GP0 e2: the window mask x (-w &amp; 0xff) >> 3 = 0x10 for w 0x80, then 0 (cleared).
            if (modes[0][8..16] != "100000e2" || modes[1][8..16] != "000000e2") throw new Exception($"{name}: the horizon's draw-mode packets are {modes[0]} / {modes[1]}, not a 128-texel window and its reset.");
            int h = program.Projection; var cue = WorldMapTrees.Cue(package); int frame = 0;
            var ownBands = new List<WorldMapGouraudQuad>(); var ownHorizon = new List<WorldMapQuad>();
            foreach (var row in expected.GetProperty("frames").EnumerateArray())
            {
                var v = row.GetProperty("view").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                var view = new BattlingMatrix { M00 = (short)v[0], M01 = (short)v[1], M02 = (short)v[2], M10 = (short)v[3], M11 = (short)v[4], M12 = (short)v[5], M20 = (short)v[6], M21 = (short)v[7], M22 = (short)v[8], Tx = v[9], Ty = v[10], Tz = v[11] };
                int yaw = row.GetProperty("yaw_word").GetInt32(), centre = row.GetProperty("centre").GetInt32();
                WorldMapSky.Horizon(program, view, yaw, h, centre, cue, ownHorizon);
                WorldMapSky.Gradient(program, view, yaw, h, centre, cue, ownBands);
                var ours = new List<int[]>();
                foreach (var k in ownHorizon) ours.Add([1, (k.Depth >> 2) >> WorldMapSky.Shift, k.X0, k.Y0, k.X1, k.Y1, k.X2, k.Y2, k.X3, k.Y3, k.R, k.G, k.B, k.SemiTransparent ? 0x2e : 0x2c, k.Page, k.Clut, k.Uv0, k.Uv1, k.Uv2, k.Uv3]);
                foreach (var k in ownBands) ours.Add([0, (k.Depth >> 2) >> WorldMapSky.Shift, k.X0, k.Y0, k.X1, k.Y1, k.X2, k.Y2, k.X3, k.Y3, 0x38, (int)k.C0, (int)k.C1, (int)k.C2, (int)k.C3]);
                var retail = row.GetProperty("packets").EnumerateArray().Select(r => r.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? (e.GetString() == "ft4" ? 1 : 0) : e.GetInt32()).ToArray()).ToArray();
                string where = $"{name} frame {frame}";
                if (retail.Length != ours.Count) throw new Exception($"{where}: {ours.Count} packets linked ({ownHorizon.Count} horizon, {ownBands.Count} bands), retail {retail.Length}.");
                for (int i = 0; i < ours.Count; i++)
                    if (!ours[i].SequenceEqual(retail[i])) throw new Exception($"{where} packet {i}: [{string.Join(',', ours[i])}], retail [{string.Join(',', retail[i])}].");
                bands += ownBands.Count; horizon += ownHorizon.Count; skipped += 4 - ownBands.Count; frames++; frame++;
            }
            cases++;
        }
        Console.WriteLine($"XENO_WORLDMAP_SKY_PASS cases={cases} frames={frames} bands={bands} skipped_bands={skipped} horizon={horizon}");
    }
}
