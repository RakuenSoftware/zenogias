// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>800848f4's draw test (WorldMapLandmarkCull) against tests/validate_worldmap_landmark_cull.py --export-cases: per
/// cutscene frame, the instances retail hands the model draw 8002c700 are exactly the shown instances the cull keeps.</summary>
internal static class WorldMapLandmarkCullContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var maps = new System.Collections.Generic.Dictionary<int, WorldMapPackage>();
        int rows = 0, checks = 0, culled = 0;
        foreach (var row in document.RootElement.EnumerateArray())
        {
            int record = row.GetProperty("record").GetInt32();
            if (!maps.TryGetValue(record, out var map)) maps[record] = map = WorldMapPackage.Load(set, 1, record);
            var v = row.GetProperty("view").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var view = new BattlingMatrix { M00 = (short)v[0], M01 = (short)v[1], M02 = (short)v[2], M10 = (short)v[3], M11 = (short)v[4], M12 = (short)v[5], M20 = (short)v[6], M21 = (short)v[7], M22 = (short)v[8], Tx = v[9], Ty = v[10], Tz = v[11] };
            var target = row.GetProperty("target").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var rowsOf = row.GetProperty("instances").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
            var instances = rowsOf.Select(r => new WorldMapLandmarkInstance
            {
                Rotation = new BattlingMatrix { M00 = (short)r[0], M01 = (short)r[1], M02 = (short)r[2], M10 = (short)r[3], M11 = (short)r[4], M12 = (short)r[5], M20 = (short)r[6], M21 = (short)r[7], M22 = (short)r[8] },
                X = r[9], Y = r[10], Z = r[11], Parent = r[12], Hidden = r[13],
            }).ToArray();
            var drawn = row.GetProperty("drawn").EnumerateArray().Select(e => e.GetInt32()).ToHashSet();
            int h = row.GetProperty("h").GetInt32(), centre = row.GetProperty("centre").GetInt32();
            if (h != map.Program.Projection) throw new Exception($"mode {row.GetProperty("mode")} frame {row.GetProperty("frame")}: the oracle projects with H {h}, the program's is {map.Program.Projection}.");
            for (int index = 0; index < instances.Length; index++)
            {
                if (instances[index].Hidden != 0) continue;
                bool ours = WorldMapLandmarkCull.Drawn(map, instances, index, view, target[0] >> 12, target[2] >> 12, h, centre);
                if (ours != drawn.Contains(index)) throw new Exception($"mode {row.GetProperty("mode")} frame {row.GetProperty("frame")} instance {index}: retail {(drawn.Contains(index) ? "draws" : "skips")} it, the cull {(ours ? "draws" : "skips")} it (origin {WorldMapLandmarkCull.Origin(map, instances, index, view, target[0] >> 12, target[2] >> 12, h, centre)}; instance {string.Join(',', rowsOf[index])}; view {string.Join(',', v)}; target {string.Join(',', target)}).");
                checks++; if (!ours) culled++;
            }
            rows++;
        }
        Console.WriteLine($"XENO_WORLDMAP_LANDMARK_CULL_PASS rows={rows} checks={checks} culled={culled}");
    }
}
