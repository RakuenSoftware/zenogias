// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`traildrawcases FILE`: each retail case (retail/retail_trail_draw_cases.py: module 5's draw 801fc5c4 in the MIPS
/// sandbox, RotTransPers4 stubbed) against BattleTrailDrawing: the task's place after the draw (<see cref="BattleTrailDrawing.Draw"/>),
/// per copy (<see cref="BattleTrailDrawing.Offsets"/> of <see cref="BattleTrailDrawing.Width"/>) and part the projection's
/// matrix (<see cref="BattleTrailDrawing.Matrix"/>) and corner vectors (<see cref="BattleTrailDrawing.PartCorners"/>, none for
/// a part retail skips), the packet's u/v, texture page, CLUT and colour, and the entry it is filed at
/// (<see cref="BattleCamera.QuadEntry"/> of the otz handed back; not filed outside 1 .. fffh).</summary>
internal static class TrailDrawCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, quads = 0, skipped = 0, gated = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            int[] Ints(string name) => item.GetProperty(name).EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var parts = new byte[64 * Xeno.Disc.SpriteBank.PartSize];
            Convert.FromHexString(item.GetProperty("parts").GetString()!).CopyTo(parts, 0);
            int count = item.GetProperty("count").GetInt32(), shift = item.GetProperty("shift").GetInt32(), bit0 = item.GetProperty("bit0").GetInt32();
            short bias = (short)item.GetProperty("bias").GetInt32();
            var task = new BattleEffectTask { Name = "case" };
            var angles = Ints("angles"); var scales = Ints("scales");
            for (int k = 0; k < 3; k++) { task.SetObject16(k * 2, angles[k]); task.SetObject16(6 + k * 2, scales[k]); }
            task.Set32(0x3c, 0x10000001); task.Set32(0x40, count << 2 | shift << 8 | bit0); task.Set16(0x30, bias);
            var start = Ints("start");
            var trail = new BattleTrailDrawing(task, start[0], start[1], start[2]) { Length = item.GetProperty("length").GetInt32() };
            var v = Ints("view");
            var view = new GteMatrix((short)v[0], (short)v[1], (short)v[2], (short)v[3], (short)v[4], (short)v[5], (short)v[6], (short)v[7], (short)v[8], v[9], v[10], v[11]);
            string? problem = item.GetProperty("error").ValueKind == JsonValueKind.String ? "retail run: " + item.GetProperty("error").GetString() : null;
            trail.Draw();
            var place = Ints("place");
            if (problem == null && !(task.S32(0) == place[0] && task.S32(4) == place[1] && task.S32(8) == place[2])) problem = $"place {task.S32(0)},{task.S32(4)},{task.S32(8)} retail {string.Join(",", place)}";
            if (problem == null && task.U32(0x3c) != item.GetProperty("after").GetUInt32()) problem = $"+3c {task.U32(0x3c):x} retail {item.GetProperty("after").GetUInt32():x}";
            var m = trail.Matrix(view);
            int[] rotation = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33], translation = [m.TX, m.TY, m.TZ];
            var calls = item.GetProperty("calls").EnumerateArray().ToArray(); var packets = item.GetProperty("packets").EnumerateArray().ToArray();
            int call = 0, packet = 0;
            foreach (int dx in trail.Offsets(BattleTrailDrawing.Width(parts, count)))
                for (int n = 0; problem == null && n < count; n++, packet++)
                {
                    var corners = BattleTrailDrawing.PartCorners(parts, n, dx, shift);
                    if (packet >= packets.Length) { problem = $"copy at {dx} part {n}: retail made {packets.Length} packets"; break; }
                    var p = packets[packet];
                    if (corners == null) { skipped++; if (p.GetProperty("entry").GetInt32() != -1) problem = $"copy at {dx} part {n}: skipped, retail filed it"; continue; }
                    if (call >= calls.Length) { problem = $"copy at {dx} part {n}: retail projected {calls.Length} parts"; break; }
                    var c = calls[call++];
                    var mine = string.Join(" ", corners.Select(q => $"{q.X},{q.Y},0"));
                    var theirs = string.Join(" ", c.GetProperty("vectors").EnumerateArray().Select(e => string.Join(",", e.EnumerateArray().Select(x => x.GetInt32()))));
                    if (mine != theirs) { problem = $"copy at {dx} part {n}: corners {mine} retail {theirs}"; break; }
                    if (!rotation.SequenceEqual(c.GetProperty("rotation").EnumerateArray().Select(e => e.GetInt32())) || !translation.SequenceEqual(c.GetProperty("translation").EnumerateArray().Select(e => e.GetInt32())))
                    { problem = $"copy at {dx} part {n}: matrix {string.Join(",", rotation)} / {string.Join(",", translation)} retail {c.GetProperty("rotation")} / {c.GetProperty("translation")}"; break; }
                    int entry = BattleCamera.QuadEntry(c.GetProperty("otz").GetInt32(), bias);
                    int filed = p.GetProperty("entry").GetInt32();
                    if (!BattleCamera.EntryDrawn(entry)) { gated++; if (filed != -1) problem = $"copy at {dx} part {n}: entry {entry} not drawn, retail filed at {filed}"; continue; }
                    if (filed != entry) { problem = $"copy at {dx} part {n}: entry {entry} retail {filed}"; break; }
                    int at = n * Xeno.Disc.SpriteBank.PartSize, u = parts[at + 4], vv = parts[at + 5], w = parts[at + 6], h = parts[at + 7];
                    var uv = p.GetProperty("uv").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
                    int[][] want = [[u, vv], [(u + w - 1) & 0xff, vv], [u, (vv + h - 1) & 0xff], [(u + w - 1) & 0xff, (vv + h - 1) & 0xff]];
                    if (!uv.Zip(want).All(z => z.First.SequenceEqual(z.Second)) || p.GetProperty("tpage").GetInt32() != (parts[at + 0xa] | parts[at + 0xb] << 8)
                        || p.GetProperty("clut").GetInt32() != (parts[at + 0xc] | parts[at + 0xd] << 8) || (p.GetProperty("colour").GetUInt32() & 0xffffff) != (BitConverter.ToUInt32(parts, at + 0x10) & 0xffffff))
                        problem = $"copy at {dx} part {n}: packet {p} differs from the part";
                    quads++;
                }
            if (problem == null && call != calls.Length) problem = $"C# projected {call} parts, retail {calls.Length}";
            if (problem != null) { failed++; if (failed <= 10) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_TRAIL_DRAW cases={total} failed={failed} quads={quads} skipped={skipped} gated={gated}");
        return failed == 0 ? 0 : 1;
    }
}
