// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`arenaprobe`: every arena of directory 15 (models 4 + 2n): its geometry's untextured and textured triangle groups
/// (the arena tint's question: retail's tint 800a6ae8 rewrites CLUTs and background / clear colours only).</summary>
internal static class ArenaProbe
{
    public static int Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        int arenas = 0, untexturedArenas = 0; long untextured = 0, textured = 0;
        for (int arena = 0; arena < 200; arena++)
        {
            BattleArenaData data;
            try { data = BattleArenaSource.Load(disc, [0, 0, (byte)arena, 0]); } catch (Exception) { continue; }
            arenas++; long u = 0, t = 0;
            foreach (var block in data.Geometry.Blocks) foreach (var group in block.Groups) { long tris = group.Vertices.Count / 9; if (group.Texture == "") u += tris; else t += tris; }
            if (u > 0) { untexturedArenas++; Console.WriteLine($"arena {arena}: untextured triangles {u}, textured {t}"); }
            untextured += u; textured += t;
        }
        Console.WriteLine($"ARENA_PROBE arenas={arenas} with_untextured={untexturedArenas} untextured_triangles={untextured} textured_triangles={textured}");
        return 0;
    }
}
