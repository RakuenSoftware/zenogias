// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The playable map's fader (slot 0: 800923a8 / 800925a0) as the map's entry and a battle's return start it, against
/// tests/validate_worldmap_fader.py --export-cases: frame by frame, the level <see cref="WorldMapEncounters.FadeLevel"/> draws is
/// the tile's colour the update linked, the busy flag 8009c178 is <see cref="WorldMapEncounters.FadeFrames"/> &gt; 0, and the
/// draw mode is the set-up's abr (<see cref="WorldMapProgram.FadeBlend"/>).</summary>
internal static class WorldMapFaderContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var map = WorldMapPackage.Load(set, 1, 0);
        int cases = 0, frames = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var setup = item.GetProperty("setup");
            if (setup.GetProperty("step").GetInt32() != map.Program.FadeStep || setup.GetProperty("blend").GetInt32() != map.Program.FadeBlend)
                throw new Exception($"Fader set-up: step {map.Program.FadeStep} blend {map.Program.FadeBlend}, retail 8009d3cc {setup.GetProperty("step")} 8009cca4 {setup.GetProperty("blend")}.");
            var owner = new WorldMapEncounters(map, true); var world = new XenoWorld();
            int x = 0x4000 << 12, z = 0x4000 << 12;
            foreach (var row in item.GetProperty("rows").EnumerateArray())
            {
                owner.Advance(world, x, z, 0, true);
                int frame = row.GetProperty("frame").GetInt32();
                if (row.GetProperty("abr").GetInt32() != map.Program.FadeBlend) throw new Exception($"Fader frame {frame}: draw mode abr {row.GetProperty("abr")}, ours {map.Program.FadeBlend}.");
                int drawn = row.GetProperty("linked").GetInt32() != 0 ? row.GetProperty("colour")[0].GetInt32() : 0;
                if (owner.FadeLevel != drawn) throw new Exception($"Fader frame {frame}: level {owner.FadeLevel}, retail tile {drawn}.");
                if ((owner.FadeFrames > 0) != (row.GetProperty("busy").GetInt32() != 0)) throw new Exception($"Fader frame {frame}: busy {owner.FadeFrames > 0}, retail 8009c178 {row.GetProperty("busy")}.");
                frames++;
            }
            if (owner.FadeFrames != 0 || owner.FadeLevel != 0) throw new Exception("The fade has not ended where retail's update returned 3.");
            cases++;
        }
        Console.WriteLine($"XENO_WORLDMAP_FADER_PASS cases={cases} frames={frames} step={map.Program.FadeStep} abr={map.Program.FadeBlend} top={map.Program.FadeTop}");
    }
}
