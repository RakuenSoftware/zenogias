// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests.Domain;

/// <summary>Whether any non-hull cylinder can be reached on foot, so that circle on foot (80090a84 -> 3, 8008a874..8008a8a4)
/// starts the walk to the Gears (phase 0x10): the only registrations are 8008bfd4's six callers in the program (80088538 the
/// Thames, 80088ad4 the drift, 80088e04 / 80088e88 / 80088f3c the standing cylinders, 8008eb54 the parked Yggdrasil, owner
/// 7). For every story configuration the object tasks (8009a034's list) run Sample frames at each progress band's first
/// value; every cylinder they register is tested against every cell a party on foot may enter (travel mode 1, either half of
/// the cell): the leader's test (8008c040 from 8008a9dc / 8008aaec, own radius 0x10) reports a hit within the summed radii
/// plus 0x10, so a cell whose nearest point lies closer than the cylinder's radius + 0x20 is in reach. The height test is
/// left out (it can only remove hits). Reports, per configuration, the cylinders seen and those in reach of a foot cell and of a
/// cell connected on foot to an entry point. Sample (50000 frames) exceeds the drift's pass round the map (0x8000 units at
/// 0xb50 / 4096 a frame: 46341 frames); the Thames, from progress 0xcd, is sailed until it has gone round its route.</summary>
internal static class WorldMapCylinderReachContracts
{
    private const int Sample = 50000;

    public static void Run(string discs)
    {
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var program = WorldMapPackage.Load(set, 1, 0).Program;
        int total = 0, reach = 0, connected = 0; var lines = new List<string>();
        for (int configuration = 0; configuration < program.Configurations.Length; configuration++)
        {
            var map = WorldMapPackage.Load(set, 1, configuration);
            var cells = map.Cells; var open = new bool[256 * 256];
            for (int cell = 0; cell < open.Length; cell++) open[cell] = map.MayEnter(1, cells[cell * 4 + 1]) || map.MayEnter(1, cells[cell * 4 + 2]);
            var linked = Flood(map, open);
            var seen = new Dictionary<(int Owner, int X, int Z, int Radius), (bool Open, bool Linked)>();
            int first = configuration == 0 ? 0 : program.ProgressThresholds[configuration - 1];
            var travel = new WorldMapTravelState();
            var objects = WorldMapSeaObjectSet.Start(map, travel, first);
            if (objects == null) { lines.Add($"{configuration}:none"); continue; }
            for (int frame = 0; frame < Sample; frame++)
            {
                objects.Cylinders.Count = 0;
                objects.Advance(objects.Frame(travel, first));
                for (int index = 0; index < objects.Cylinders.Count; index++)
                {
                    var c = objects.Cylinders.Entries[index]; var key = (c.Owner, c.X >> 12, c.Z >> 12, (int)c.Radius);
                    if (seen.ContainsKey(key)) continue;
                    seen[key] = Near(map, open, linked, key.Item2, key.Item3, c.Radius + 0x20, c.Y, c.Height);
                }
            }
            // The Thames (owner = its slot) stands docked at (0xd8, 0x728) below progress 0xcd (80087cec) and from 0xcd sails its
            // eight-point route 8009af80 / 8009af90 (WorldMapThames): a configuration whose progress band reaches 0xcd runs its
            // objects again from 0xcd for Sample frames.
            int sails = 0xcd;
            if (objects.Thames != null && first < sails && (map.ProgressBefore is not int before || before > sails))
            {
                var sailing = new WorldMapTravelState(); var again = WorldMapSeaObjectSet.Start(map, sailing, sails)!;
                // Until the route has been sailed round once: every point taken (+0x1848) and back at the first.
                var points = new HashSet<int>(); int laps = 0, last = sailing.ThamesRoute, frame = 0;
                for (; frame < 1_000_000 && laps < 1; frame++)
                {
                    points.Add(sailing.ThamesRoute);
                    if (sailing.ThamesRoute != last) { if (sailing.ThamesRoute == 0 && points.Count == 8) laps++; last = sailing.ThamesRoute; }
                    again.Cylinders.Count = 0;
                    again.Advance(again.Frame(sailing, sails));
                    for (int index = 0; index < again.Cylinders.Count; index++)
                    {
                        var c = again.Cylinders.Entries[index]; var key = (c.Owner, c.X >> 12, c.Z >> 12, (int)c.Radius);
                        if (!seen.ContainsKey(key)) seen[key] = Near(map, open, linked, key.Item2, key.Item3, c.Radius + 0x20, c.Y, c.Height);
                    }
                }
                if (laps < 1) throw new Exception($"Configuration {configuration}: the Thames did not sail its route round in {frame} frames (points {string.Join(',', points)}).");
                lines.Add($"{configuration}:thames_lap_frames={frame}");
            }
            int r = 0, l = 0;
            foreach (var (key, near) in seen) { if (near.Open) r++; if (near.Linked) l++; }
            total += seen.Count; reach += r; connected += l;
            var owners = string.Join('/', seen.Keys.GroupBy(k => k.Owner).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"));
            lines.Add($"{configuration}:cylinders={seen.Count},owners={owners},foot_reach={r},entry_reach={l}");
            foreach (var (key, near) in seen) if (near.Open) Console.WriteLine($"XENO_WORLDMAP_CYLINDER_REACH configuration={configuration} owner={key.Owner} at=({key.X},{key.Z}) radius={key.Radius} entry_connected={near.Linked}");
        }
        Console.WriteLine($"XENO_WORLDMAP_CYLINDER_REACH_DONE cylinders={total} foot_reach={reach} entry_reach={connected} {string.Join(' ', lines)}");
    }

    private static bool[] Flood(WorldMapPackage map, bool[] open)
    {
        var seen = new bool[open.Length]; var pending = new Stack<int>();
        foreach (var entry in map.Entries)
        {
            int cell = (entry.Z >> 7) * 256 + (entry.X >> 7);
            if ((uint)cell < (uint)open.Length && open[cell] && !seen[cell]) { seen[cell] = true; pending.Push(cell); }
        }
        while (pending.Count > 0)
        {
            int cell = pending.Pop(), z = cell / 256, x = cell % 256;
            foreach (var (nz, nx) in new[] { (z - 1, x), (z + 1, x), (z, x - 1), (z, x + 1) })
            {
                if ((uint)nz >= 256 || (uint)nx >= 256) continue;
                int next = nz * 256 + nx;
                if (open[next] && !seen[next]) { seen[next] = true; pending.Push(next); }
            }
        }
        return seen;
    }

    /// <summary>Open cells within <paramref name="reach"/> of (x, z) where the leader's own test (8008c040: its place at the
    /// ground less 0x4000, 80093978 at 8008a9dc, own height 0x20) also meets the cylinder's height span (y, height): the ground
    /// is sampled at the cell's corners, centre and edge midpoints.</summary>
    private static (bool Open, bool Linked) Near(WorldMapPackage map, bool[] open, bool[] linked, int x, int z, int reach, int y, int height)
    {
        bool any = false, link = false;
        for (int row = Math.Max(0, (z - reach) >> 7); row <= Math.Min(255, (z + reach) >> 7); row++)
            for (int column = Math.Max(0, (x - reach) >> 7); column <= Math.Min(255, (x + reach) >> 7); column++)
            {
                int cell = row * 256 + column; if (!open[cell]) continue;
                int dx = Math.Max(0, Math.Max(column * 128 - x, x - (column * 128 + 127))), dz = Math.Max(0, Math.Max(row * 128 - z, z - (row * 128 + 127)));
                if (dx * dx + dz * dz >= reach * reach) continue;
                bool meets = false;
                for (int sx = 0; sx <= 2 && !meets; sx++) for (int sz = 0; sz <= 2 && !meets; sz++)
                {
                    int px = (column * 128 + Math.Min(127, sx * 64)) << 12, pz = (row * 128 + Math.Min(127, sz * 64)) << 12;
                    int ly = unchecked(map.GroundHeight(px, pz) - 0x4000);
                    int span = unchecked(ly < y ? y - (ly - (0x20 << 12)) : ly - (y - (height << 12)));
                    meets = (span >> 12) < 0x20 + height;
                }
                if (meets) { any = true; link |= linked[cell]; }
            }
        return (any, link);
    }
}
