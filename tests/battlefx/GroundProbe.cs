// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`ground F.B X Z`: the arena terrain's triangle and height under a point (retail units).</summary>
internal static class GroundProbe
{
    public static int Run(string image, string battle, int x, int z)
    {
        using var disc = XenoDisc.OpenImage(image);
        var parts = battle.Split('.');
        var row = BattleArenaSource.Formation(FieldArchive.Load(disc, int.Parse(parts[0], CultureInfo.InvariantCulture)).Encounters, int.Parse(parts[1], CultureInfo.InvariantCulture));
        var config = disc.DirectoryFile(BattleArenaSource.ArenaDirectory, 5 + row[2] * 2)[4..];
        var terrain = new BattleTerrain(config);
        var (triangle, height) = terrain.Ground(x, 0, z, -1);
        Console.WriteLine($"BATTLEFX_GROUND battle={battle} arena={row[2]} triangles={terrain.Count} point=({x},{z}) triangle={triangle} height={height}");
        return 0;
    }
}
