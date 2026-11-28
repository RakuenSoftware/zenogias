// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`shatterdrawcases FILE`: each retail case (retail/retail_shatter_draw_cases.py: module 3's draw 801fc1a8 in the
/// MIPS sandbox) rebuilt as a BattleShatterDrawing (kept matrix, fragments, the TMD's primitive modes): per fragment, in
/// order, the coprocessor matrix of the projection (BattleShatterDrawing.FragmentMatrix with the case's frame view) and the
/// corner vectors handed to it (FragmentCorners) must match.</summary>
internal static class ShatterDrawCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, fragments = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var tmd = Convert.FromHexString(item.GetProperty("tmd").GetString()!);
            int count = item.GetProperty("count").GetInt32();
            var drawing = new BattleShatterDrawing(new BattleEffectTask { Name = "case" }, tmd, 0, Convert.FromHexString(item.GetProperty("matrix").GetString()!), count, 0);
            Convert.FromHexString(item.GetProperty("fragments").GetString()!).CopyTo(drawing.Fragments, 0);
            int primitives = 12 + BitConverter.ToInt32(tmd, 12 + 0x10);
            for (int n = 0; n < count; n++) { drawing.Modes[n] = tmd[primitives + 3]; primitives += (tmd[primitives + 1] + 1) * 4; }
            var v = item.GetProperty("view").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var view = new GteMatrix((short)v[0], (short)v[1], (short)v[2], (short)v[3], (short)v[4], (short)v[5], (short)v[6], (short)v[7], (short)v[8], v[9], v[10], v[11]);
            var calls = item.GetProperty("calls").EnumerateArray().ToArray();
            string? problem = item.GetProperty("error").ValueKind == JsonValueKind.String ? "retail run: " + item.GetProperty("error").GetString() : null;
            if (problem == null && calls.Length != count) problem = $"retail projected {calls.Length} fragments of {count}";
            for (int n = 0; problem == null && n < count; n++)
            {
                var m = drawing.FragmentMatrix(view, n);
                int[] mine = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.TX, m.TY, m.TZ];
                int[] retail = [.. calls[n].GetProperty("rotation").EnumerateArray().Select(e => (int)(short)e.GetInt32()), .. calls[n].GetProperty("translation").EnumerateArray().Select(e => e.GetInt32())];
                if (!mine.SequenceEqual(retail)) problem = $"fragment {n} matrix [{string.Join(",", mine)}] retail [{string.Join(",", retail)}]";
                var corners = drawing.FragmentCorners(n).Select(c => $"{c.X},{c.Y},{c.Z}");
                var retailCorners = calls[n].GetProperty("vectors").EnumerateArray().Select(e => string.Join(",", e.EnumerateArray().Select(x => x.GetInt32())));
                if (problem == null && !corners.SequenceEqual(retailCorners)) problem = $"fragment {n} corners {string.Join(" ", corners)} retail {string.Join(" ", retailCorners)}";
                fragments++;
            }
            if (problem != null) { failed++; if (failed <= 10) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_SHATTER_DRAW cases={total} failed={failed} fragments={fragments}");
        return failed == 0 ? 0 : 1;
    }
}
