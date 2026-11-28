// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;
using Xeno.Field;

namespace Xeno.Tests.Domain;

/// <summary>The map's trees (runtime/worldmap/WorldMapTrees.cs: 8008615c and 80099bfc) against the retail draw run by
/// tests/validate_worldmap_trees.py --export-cases: per map record and case (view 8009c808, roll 8009bd3c, camera target, chunk
/// window 8009c838 / 8009c83c, screen offset y, the record's depth cue) every linked packet in link order: its depth SZ3, the
/// four screen corners, colour, code, page, CLUT and texels.</summary>
internal static class WorldMapTreesContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var program = WorldMapProgram.Load(set.Disc(1));
        var forests = new Dictionary<int, (WorldMapPackage Map, WorldMapTrees Trees)>();
        int cases = 0, packets = 0, fogged = 0; var records = new SortedSet<int>(); var cluts = new SortedSet<int>();
        foreach (var expected in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            int record = expected.GetProperty("record").GetInt32();
            if (!forests.TryGetValue(record, out var forest)) { var map = WorldMapPackage.Load(set, 1, record, program); forests[record] = forest = (map, new WorldMapTrees(map)); }
            var v = expected.GetProperty("view").EnumerateArray().Select(static e => e.GetInt32()).ToArray();
            var view = new BattlingMatrix { M00 = (short)v[0], M01 = (short)v[1], M02 = (short)v[2], M10 = (short)v[3], M11 = (short)v[4], M12 = (short)v[5], M20 = (short)v[6], M21 = (short)v[7], M22 = (short)v[8], Tx = v[9], Ty = v[10], Tz = v[11] };
            var target = expected.GetProperty("target"); var window = expected.GetProperty("window");
            // The window is the chunk 800980d4 kept: one chunk in 20.12 is 1 << 23.
            forest.Trees.Keep(window[0].GetInt32() << 23, window[1].GetInt32() << 23);
            var quads = new List<WorldMapQuad>();
            forest.Trees.Draw(view, expected.GetProperty("roll").GetInt32(), target[0].GetInt32() >> 12, target[1].GetInt32() >> 12, program.Projection, expected.GetProperty("centre").GetInt32(), WorldMapTrees.Cue(forest.Map), quads);
            var rows = expected.GetProperty("packets").EnumerateArray().Select(static p => p.EnumerateArray().Select(static e => e.GetInt32()).ToArray()).ToArray();
            string at = $"record {record} case {cases}";
            if (rows.Length != quads.Count) throw new Exception($"{at}: retail linked {rows.Length} trees, the draw {quads.Count}.");
            for (int index = 0; index < rows.Length; index++)
            {
                var q = quads[index];
                int[] ours = [q.Depth, q.X0, q.Y0, q.X1, q.Y1, q.X2, q.Y2, q.X3, q.Y3, q.R, q.G, q.B, q.SemiTransparent ? 0x2e : 0x2c, q.Page, q.Clut, q.Uv0, q.Uv1, q.Uv2, q.Uv3];
                if (!ours.SequenceEqual(rows[index])) throw new Exception($"{at} packet {index}: retail [{string.Join(',', rows[index])}], ours [{string.Join(',', ours)}].");
                cluts.Add(q.Clut); if (q.Clut != 0x7c0f) fogged++;
            }
            cases++; packets += rows.Length; records.Add(record);
        }
        if (cases == 0 || packets == 0 || fogged == 0) throw new Exception("The tree cases draw nothing, or nothing fogged.");
        Console.WriteLine($"XENO_WORLDMAP_TREES_PASS records={records.Count} cases={cases} packets={packets} fogged={fogged} cluts={cluts.Count}");
    }
}
