// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The map menu's opening (WorldMapTasks.MenuOpening: <see cref="WorldMapEncounters.CopyGearBytes"/> and
/// <see cref="WorldMapEncounters.MenuBodyByte(WorldMapPackage, XenoWorld, int, int)"/>) against 800758c0..80075958 run by
/// tests/validate_worldmap_menu.py --export-cases over the installed Disc 1 map files.</summary>
internal static class WorldMapMenuContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var maps = new System.Collections.Generic.Dictionary<int, WorldMapPackage>();
        int cases = 0, terrain4 = 0, set1 = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            int configuration = item.GetProperty("configuration").GetInt32();
            if (!maps.TryGetValue(configuration, out var map)) maps[configuration] = map = WorldMapPackage.Load(set, 1, configuration);
            int x = item.GetProperty("x").GetInt32(), z = item.GetProperty("z").GetInt32(), body = item.GetProperty("body").GetInt32();
            var after = item.GetProperty("after"); var mounts = item.GetProperty("mounts");
            var world = new XenoWorld();
            for (int character = 0; character < 3; character++) world.Roster.AddInactive(new CharacterState(character));
            world.Roster.SetActive(new[] { 0, 1, 2 });
            for (int slot = 0; slot < 3; slot++) world.PartyRecord(slot)!.Mounted = mounts[slot].GetInt32() != 0;
            world.GearBodyByte = body;
            if (map.TerrainType(x, z) != item.GetProperty("terrain").GetInt32()) throw new Exception($"Map menu case {cases}: 80093f18 at {x:x},{z:x} gave {map.TerrainType(x, z)}, retail {item.GetProperty("terrain").GetInt32()}.");
            WorldMapEncounters.CopyGearBytes(world);
            int kept = WorldMapEncounters.MenuBodyByte(map, world, x, z);
            if (kept != after.GetProperty("kept").GetInt32() || world.GearBodyByte != after.GetProperty("body").GetInt32())
                throw new Exception($"Map menu case {cases} (configuration {configuration}, {x:x},{z:x}, body {body}): kept {kept} body {world.GearBodyByte}, retail 8009d14c {after.GetProperty("kept").GetInt32()} 80059179 {after.GetProperty("body").GetInt32()}.");
            for (int slot = 0; slot < 3; slot++)
                if (world.WorldMap.GearCopy[slot] != after.GetProperty("copy")[slot].GetInt32()) throw new Exception($"Map menu case {cases}: +0x{0x183c + 2 * slot:x} {world.WorldMap.GearCopy[slot]}, retail {after.GetProperty("copy")[slot].GetInt32()}.");
            if (after.GetProperty("resume").GetInt32() != 1 || after.GetProperty("camera").GetInt32() != ((item.GetProperty("yaw").GetInt32() + 0x2000) & 0x3fff))
                throw new Exception($"Map menu case {cases}: +0x1836 / +0x231c differ from the opening's rule.");
            cases++; if (item.GetProperty("terrain").GetInt32() == 4) terrain4++; if (body != 1 && world.GearBodyByte == 1) set1++;
        }
        Console.WriteLine($"XENO_WORLDMAP_MENU_PASS cases={cases} terrain4={terrain4} body_set={set1} maps={maps.Count}");
    }
}
