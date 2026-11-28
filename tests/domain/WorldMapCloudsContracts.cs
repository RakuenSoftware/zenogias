// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>The clouds (WorldMapClouds) against tests/validate_worldmap_clouds.py: the set-up's clouds and the generator after
/// it, then every frame's linked quads (depth, corners, colour, code, page, CLUT, texels) row for row in link order, and the
/// clouds after the last frame.</summary>
internal static class WorldMapCloudsContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        int cases = 0, frames = 0, quads = 0; var forms = new SortedSet<int>();
        foreach (var expected in document.RootElement.EnumerateArray())
        {
            string name = $"{expected.GetProperty("kind").GetString()} progress {expected.GetProperty("progress").GetInt32()}";
            var package = WorldMapPackage.Load(set, 1, expected.GetProperty("record").GetInt32()); var program = package.Program;
            var world = new XenoWorld { RandomSeed = expected.GetProperty("seed").GetUInt32() };
            var clouds = WorldMapClouds.Start(program, world.NextRandom);
            if (world.RandomSeed != expected.GetProperty("after").GetUInt32()) throw new Exception($"{name}: the generator after 800863e0 is {world.RandomSeed:x8}, retail {expected.GetProperty("after").GetUInt32():x8}.");
            Compare(name + " set-up", clouds, expected.GetProperty("clouds"));
            int h = program.Projection; var cue = WorldMapTrees.Cue(package); int frame = 0; var drawn = new List<WorldMapQuad>();
            foreach (var row in expected.GetProperty("frames").EnumerateArray())
            {
                var v = row.GetProperty("view").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                var view = new BattlingMatrix { M00 = (short)v[0], M01 = (short)v[1], M02 = (short)v[2], M10 = (short)v[3], M11 = (short)v[4], M12 = (short)v[5], M20 = (short)v[6], M21 = (short)v[7], M22 = (short)v[8], Tx = v[9], Ty = v[10], Tz = v[11] };
                var angles = row.GetProperty("angles"); var camera = row.GetProperty("camera").EnumerateArray().Select(e => (short)e.GetInt32()).ToArray(); var target = row.GetProperty("target");
                drawn.Clear();
                clouds.Draw(program, row.GetProperty("hook").GetUInt32(), view, camera, (short)angles[0].GetInt32(), (short)angles[1].GetInt32(), target[0].GetInt32(), target[2].GetInt32(), h, row.GetProperty("centre").GetInt32(), cue, drawn);
                var retail = row.GetProperty("quads").EnumerateArray().ToArray();
                string where = $"{name} frame {frame}";
                if (retail.Length != drawn.Count) throw new Exception($"{where}: {drawn.Count} quads linked, retail {retail.Length}.");
                for (int i = 0; i < drawn.Count; i++)
                {
                    var k = drawn[i];
                    int[] ours = [k.Depth, k.X0, k.Y0, k.X1, k.Y1, k.X2, k.Y2, k.X3, k.Y3, k.R, k.G, k.B, k.SemiTransparent ? 0x2e : 0x2c, k.Page, k.Clut, k.Uv0, k.Uv1, k.Uv2, k.Uv3];
                    var theirs = retail[i].EnumerateArray().Select(e => e.GetInt32()).ToArray();
                    if (!ours.SequenceEqual(theirs)) throw new Exception($"{where} quad {i}: [{string.Join(',', ours)}], retail [{string.Join(',', theirs)}].");
                    forms.Add(k.Uv1 - k.Uv0);
                }
                quads += drawn.Count; frames++; frame++;
            }
            Compare(name + " final", clouds, expected.GetProperty("final"));
            cases++;
        }
        Console.WriteLine($"XENO_WORLDMAP_CLOUDS_CONTRACT_PASS cases={cases} frames={frames} quads={quads} texel_sizes={string.Join(',', forms)}");
    }

    private static void Compare(string where, WorldMapClouds clouds, JsonElement expected)
    {
        int index = 0;
        foreach (var cloud in expected.EnumerateArray())
        {
            var w = cloud.EnumerateArray().Select(e => e.GetInt32()).ToArray();
            int[] ours = [clouds.X[index], clouds.Y[index], clouds.Z[index], clouds.DriftX[index], clouds.Look[index], clouds.DriftZ[index]];
            if (!ours.SequenceEqual(w)) throw new Exception($"{where}: cloud {index} [{string.Join(',', ours)}], retail [{string.Join(',', w)}].");
            index++;
        }
    }
}
