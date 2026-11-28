// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>`stretchdrawcases FILE`: each retail case (retail/retail_stretch_draw_cases.py: module 4's draw 801fc508 in the
/// MIPS sandbox, the projection a known line) run as BattleStretchDrawing.Copies with the same projection and PartCorners
/// per copy and part: the corner vectors handed to RotTransPers4, in order, must match (handed as vertices 0, 1, 3, 2), and each POLY_FT4's u/v (u .. u + w -
/// 1, v .. v + h - 1), texture page (+0a), CLUT (+0c) and colour word (+10) must be its part's, filed at the sprite's entry +2e (nothing outside
/// entries 1 .. fffh).</summary>
internal static class StretchDrawCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, quads = 0, entries = 0, gated = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var parts = new byte[64 * Xeno.Disc.SpriteBank.PartSize];
            Convert.FromHexString(item.GetProperty("parts").GetString()!).CopyTo(parts, 0);
            int count = item.GetProperty("count").GetInt32(), shift = item.GetProperty("shift").GetInt32(), k = item.GetProperty("k").GetInt32(), b = item.GetProperty("b").GetInt32();
            var offset = item.GetProperty("offset").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var drawing = new BattleStretchDrawing(new BattleEffectTask { Name = "case" }) { X = offset[0], Y = offset[1] };
            var copies = drawing.Copies(parts, count, (x, y) => Math.Clamp(x * k + b, -0x8000, 0x7fff));
            var retail = item.GetProperty("corners").EnumerateArray().ToArray(); var packets = item.GetProperty("packets").EnumerateArray().ToArray();
            string? problem = item.GetProperty("error").ValueKind == JsonValueKind.String ? "retail run: " + item.GetProperty("error").GetString() : null;
            // 801fc57c..801fc5c0: the sprite's entry +2e; 801fc674: nothing is drawn outside entries 1 .. fffh.
            int entry = BattleCamera.OtzEntry(item.GetProperty("otz").GetInt32(), (short)item.GetProperty("bias").GetInt32());
            bool drawn = BattleCamera.EntryDrawn(entry);
            if (drawn) entries++; else { gated++; copies = []; }
            if (problem == null && item.GetProperty("depth").GetInt32() != entry) problem = $"entry +2e {entry} retail {item.GetProperty("depth").GetInt32()}";
            if (problem == null && retail.Length != copies.Count * count) problem = $"retail drew {retail.Length} parts, C# {copies.Count} copies of {count}";
            int index = 0;
            foreach (int dx in copies)
                for (int n = 0; problem == null && n < count; n++, index++)
                {
                    // RotTransPers4 takes them as (x, y), (x + w, y), (x + w, y + h), (x, y + h) and writes vertices 0, 1, 3, 2.
                    var c = BattleStretchDrawing.PartCorners(parts, n, dx, (short)(offset[1] >> 16), shift);
                    var mine = string.Join(" ", new[] { c[0], c[1], c[3], c[2] }.Select(q => $"{q.X},{q.Y},0"));
                    var theirs = string.Join(" ", retail[index].EnumerateArray().Select(v => string.Join(",", v.EnumerateArray().Select(x => x.GetInt32()))));
                    if (mine != theirs) { problem = $"copy at {dx} part {n}: {mine} retail {theirs}"; break; }
                    int at = n * Xeno.Disc.SpriteBank.PartSize, u = parts[at + 4], v = parts[at + 5], w = parts[at + 6], h = parts[at + 7];
                    var p = packets[index]; var uv = p.GetProperty("uv").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
                    int[][] want = [[u, v], [(u + w - 1) & 0xff, v], [u, (v + h - 1) & 0xff], [(u + w - 1) & 0xff, (v + h - 1) & 0xff]];
                    if (!uv.Zip(want).All(z => z.First.SequenceEqual(z.Second)) || p.GetProperty("tpage").GetInt32() != (parts[at + 0xa] | parts[at + 0xb] << 8)
                        || p.GetProperty("clut").GetInt32() != (parts[at + 0xc] | parts[at + 0xd] << 8) || (p.GetProperty("colour").GetUInt32() & 0xffffff) != (BitConverter.ToUInt32(parts, at + 0x10) & 0xffffff))
                        problem = $"copy at {dx} part {n}: packet {p} differs from the part";
                    if (p.GetProperty("entry").GetInt32() != entry) problem = $"copy at {dx} part {n}: filed at entry {p.GetProperty("entry").GetInt32()}, C# {entry}";
                    quads++;
                }
            if (problem != null) { failed++; if (failed <= 10) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_STRETCH_DRAW cases={total} failed={failed} quads={quads} drawn_entries={entries} gated={gated}");
        return failed == 0 ? 0 : 1;
    }
}
