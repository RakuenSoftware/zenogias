// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>`ribboncases FILE`: each retail run (retail/retail_ribbon_quad_cases.py: 800b51b0 called per segment in the MIPS
/// sandbox with the projection stubbed) against <see cref="BattleRibbonDrawing.Quad"/> and <see cref="BattleRibbonDrawing.Texture"/>:
/// which segments are drawn (equal points skipped; the order-table entry and its gate), the entry, the corners (chained), u/v, texture page, CLUT and code, and the segment counter.</summary>
internal static class RibbonCases
{
    public static int Run(string path, string disc)
    {
        Xeno.Battling.BattlingArctangent arctangent; using (var image = Xeno.Disc.XenoDisc.OpenImage(disc)) arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(image.Executable());
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int runs = 0, failed = 0, quads = 0, entries = 0, behind = 0, gated = 0;
        foreach (var run in document.RootElement.EnumerateArray())
        {
            runs++; int width = run.GetProperty("width").GetInt32(), semi = run.GetProperty("semi").GetInt32(), n = 0, depth = run.GetProperty("depth").GetInt32();
            var layers = run.GetProperty("layers").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            ((int, int), (int, int))? previous = null; string? problem = null; int k = 0;
            foreach (var call in run.GetProperty("calls").EnumerateArray())
            {
                int[] a = call.GetProperty("a").EnumerateArray().Select(e => e.GetInt32()).ToArray(), b = call.GetProperty("b").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                int entry = BattleRibbonDrawing.Entry(depth, layers[(n >> 3) & 3]);
                bool made = !a.SequenceEqual(b) && BattleCamera.EntryDrawn(entry);
                if (made != call.GetProperty("made").GetBoolean()) { problem = $"segment {k}: drawn {made}, retail {!made} (entry {entry})"; break; }
                if (made && call.GetProperty("entry").GetInt32() != entry) { problem = $"segment {k}: entry {entry} retail {call.GetProperty("entry").GetInt32()}"; break; }
                if (made) { entries++; if (entry > depth) behind++; }
                else if (!a.SequenceEqual(b)) gated++;
                if (made)
                {
                    (int, int) P(string name) => (call.GetProperty(name)[0].GetInt32(), call.GetProperty(name)[1].GetInt32());
                    var q = BattleRibbonDrawing.Quad(arctangent, P("s0"), P("s1"), width, previous);
                    var corners = call.GetProperty("corners").EnumerateArray().Select(c => (c[0].GetInt32(), c[1].GetInt32())).ToArray();
                    if (!new[] { q.C0, q.C1, q.C2, q.C3 }.SequenceEqual(corners)) { problem = $"segment {k}: corners {q} retail {string.Join(" ", corners)}"; break; }
                    var t = BattleRibbonDrawing.Texture(n, semi);
                    var uv = call.GetProperty("uv").EnumerateArray().Select(c => (c[0].GetInt32(), c[1].GetInt32())).ToArray();
                    if (!new[] { (t.U0, t.V0), (t.U1, t.V0), (t.U0, t.V1), (t.U1, t.V1) }.SequenceEqual(uv) || t.Page != call.GetProperty("tpage").GetInt32() || t.Clut != call.GetProperty("clut").GetInt32() || call.GetProperty("code").GetInt32() != 0x2d)
                    { problem = $"segment {k}: texture {t} retail uv {string.Join(" ", uv)} page {call.GetProperty("tpage").GetInt32():x} clut {call.GetProperty("clut").GetInt32():x} code {call.GetProperty("code").GetInt32():x}"; break; }
                    previous = (q.C2, q.C3); n++; quads++;
                }
                if (n != call.GetProperty("counter").GetInt32()) { problem = $"segment {k}: counter {n} retail {call.GetProperty("counter").GetInt32()}"; break; }
                k++;
            }
            if (problem != null) { failed++; if (failed <= 8) Console.WriteLine($"run {runs - 1}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_RIBBON runs={runs} failed={failed} quads={quads} entries={entries} behind={behind} gated={gated}");
        return failed == 0 ? 0 : 1;
    }
}
