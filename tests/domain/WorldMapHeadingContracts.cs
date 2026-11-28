// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class WorldMapHeadingContracts
{
    internal static void Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image); var rules = WorldMapProgram.Load(disc).Controls; int checks = 0;
        foreach (int camera in new[] { 0, 0x100, 0x200, 0x600, 0xf00, -0x100 })
            for (int heading = 0; heading < 0x1000; heading += 0x200)
            {
                string action = RouteWorldMapHeading.Button(rules, camera, heading);
                int pad = RouteWorldMapHeading.Directions.Single(p => p.Action == action).Pad, actual = 0;
                rules.Steer(pad, camera & 0xfff, ref actual, out int vx, out int vz);
                int wanted = (0x400 - heading) & 0xfff;
                if (Math.Abs(((actual - wanted + 0x800) & 0xfff) - 0x800) > 0x100) throw new Exception("Scheduled map heading is outside the native octant.");
                if (heading == 0x400 && vz >= 0) throw new Exception("World north did not clear the hull toward negative Z.");
                if (heading == 0 && vx <= 0) throw new Exception("World east did not move toward positive X.");
                checks++;
            }
        Console.WriteLine($"WORLD_MAP_HEADING_PASS checks={checks} native_controls=1 live_camera=1 north_negative_z=1");
    }
}
