// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>tests/validate_worldmap_shadows.py: the ground-shadow ring (80074794) and its draw 800747dc row for row: every
/// case's records registered through <see cref="WorldMapShadows.Register"/>, drawn with the case's view, target, Yggdrasil
/// heading and offset; the packets (slot, corners, colour, page, CLUT, texels, code 0x2e) in the GPU's order must equal the
/// retail ordering table's, and the count must be cleared.</summary>
internal static class WorldMapShadowsContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var program = WorldMapProgram.Load(set.Disc(1)); var maps = new Dictionary<int, WorldMapPackage>();
        int cases = 0, packets = 0, kinds = 0;
        var quads = new List<WorldMapQuad>();
        foreach (var c in document.RootElement.EnumerateArray())
        {
            int configuration = c.GetProperty("configuration").GetInt32();
            if (!maps.TryGetValue(configuration, out var map)) maps[configuration] = map = WorldMapPackage.Load(set, 1, configuration, program);
            var shadows = new WorldMapShadows();
            foreach (var r in c.GetProperty("records").EnumerateArray()) { shadows.Register(r[0].GetInt32(), r[1].GetInt32() << 12, r[2].GetInt32() << 12); kinds++; }
            var v = c.GetProperty("view").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var view = new BattlingMatrix { M00 = (short)v[0], M01 = (short)v[1], M02 = (short)v[2], M10 = (short)v[3], M11 = (short)v[4], M12 = (short)v[5], M20 = (short)v[6], M21 = (short)v[7], M22 = (short)v[8], Tx = v[9], Ty = v[10], Tz = v[11] };
            var target = c.GetProperty("target");
            shadows.Draw(map, view, target[0].GetInt32(), target[1].GetInt32(), c.GetProperty("heading").GetInt32(), c.GetProperty("centre").GetInt32(), quads);
            if (shadows.Count != 0) throw new Exception($"case {cases}: the draw left the count {shadows.Count}.");
            var retail = c.GetProperty("packets").EnumerateArray().Select(p =>
            {
                var xy = p.GetProperty("xy"); var rgb = p.GetProperty("rgb"); var uv = p.GetProperty("uv");
                return $"{p.GetProperty("slot").GetInt32()}:{p.GetProperty("code").GetInt32():x}:{string.Join(',', xy.EnumerateArray().Select(q => $"{q[0].GetInt32()}/{q[1].GetInt32()}"))}:{rgb[0]},{rgb[1]},{rgb[2]}:{p.GetProperty("page").GetInt32():x}:{p.GetProperty("clut").GetInt32():x}:{string.Join(',', uv.EnumerateArray().Select(e => e.GetInt32().ToString("x")))}";
            }).ToList();
            var own = quads.Select(q => $"{q.Depth >> 4}:{(q.SemiTransparent ? 0x2e : 0x2c):x}:{q.X0}/{q.Y0},{q.X1}/{q.Y1},{q.X2}/{q.Y2},{q.X3}/{q.Y3}:{q.R},{q.G},{q.B}:{q.Page:x}:{q.Clut:x}:{q.Uv0:x},{q.Uv1:x},{q.Uv2:x},{q.Uv3:x}").ToList();
            if (!own.SequenceEqual(retail)) throw new Exception($"case {cases} (configuration {configuration}): shadows [{string.Join(' ', own)}], retail [{string.Join(' ', retail)}].");
            cases++; packets += own.Count;
        }
        // The texels the packets name, from each record's VRAM (its texture files b+3, b+2).
        var texels = new System.Text.StringBuilder();
        foreach (var (configuration, map) in maps)
        {
            var picture = WorldMapScene.LoadVram(set.Disc(1), map).DecodePage(WorldMapShadows.Page, WorldMapShadows.Clut, 0x80, 0xf0, 16, 16, semiTransparent: true);
            long r = 0, g = 0, b = 0; int shown = 0;
            for (int at = 0; at < 256; at++) if (picture.Pixels[at * 4 + 3] != 0) { shown++; r += picture.Pixels[at * 4]; g += picture.Pixels[at * 4 + 1]; b += picture.Pixels[at * 4 + 2]; }
            texels.Append($" texels{configuration}={shown}/256:{(shown == 0 ? 0 : r / shown)},{(shown == 0 ? 0 : g / shown)},{(shown == 0 ? 0 : b / shown)}");
        }
        Console.WriteLine($"XENO_WORLDMAP_SHADOWS_PASS cases={cases} records={kinds} packets={packets}{texels}");
    }
}
