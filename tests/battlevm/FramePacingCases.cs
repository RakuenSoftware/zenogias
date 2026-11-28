// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Replays tests/battlevm/retail_frame_pacing.py's cases (the battle frame 800be790 under unicorn) on
/// <see cref="BattleFrameClock"/>: per frame the camera (800bbab8) and update list (8001c964) passes, the HUD ticks
/// (8008a9c0's arguments), one Gear controller and draw list pass, VSync's wait argument and the carried count 80059494.
/// </summary>
internal static class FramePacingCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int cases = 0, frames = 0, failed = 0;
        foreach (var c in document.RootElement.EnumerateArray())
        {
            cases++;
            var clock = new BattleFrameClock(); int pause = 0;
            foreach (var f in c.GetProperty("frames").EnumerateArray())
            {
                frames++;
                int elapsed = f.GetProperty("elapsed").GetInt32(), set = f.GetProperty("pause").GetInt32();
                if (set != 0) pause = set;
                // 8001c964 runs once per update pass; a running global pause counts down instead of running the list and
                // zeroes the count when it runs out (BattleFrameClock.PauseEnded).
                void Pass() { if (pause > 0 && --pause == 0) clock.PauseEnded(); }
                Pass();
                int extra = clock.CatchUp;
                for (int pass = 0; pass < extra; pass++) Pass();
                int passes = 1 + extra, hud = clock.HudTicks;
                var expectedHud = f.GetProperty("hud").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                var hudArgs = Enumerable.Range(0, hud).Select(i => i == 0 ? 0 : 1).ToArray();
                var waits = f.GetProperty("vsync_wait").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                clock.End(elapsed);
                var problems = new System.Collections.Generic.List<string>();
                if (f.GetProperty("camera").GetInt32() != passes) problems.Add($"camera {f.GetProperty("camera").GetInt32()} != {passes}");
                if (f.GetProperty("update").GetInt32() != passes) problems.Add($"update {f.GetProperty("update").GetInt32()} != {passes}");
                if (!expectedHud.SequenceEqual(hudArgs)) problems.Add($"hud [{string.Join(',', expectedHud)}] != [{string.Join(',', hudArgs)}]");
                if (f.GetProperty("gears").GetInt32() != 1 || f.GetProperty("drawlist").GetInt32() != 1) problems.Add("Gear controllers / draw list not once");
                // VSync(0): the frame waits for the next blank, so it lasts the elapsed blanks plus one.
                if (waits.Length != 1 || waits[0] != 0 || clock.FrameVblanks != elapsed + 1) problems.Add($"vsync wait [{string.Join(',', waits)}]");
                if (f.GetProperty("catch_up").GetInt32() != clock.CatchUp) problems.Add($"80059494 {f.GetProperty("catch_up").GetInt32()} != {clock.CatchUp}");
                if (problems.Count > 0) { failed++; if (failed <= 10) Console.WriteLine($"FRAME_PACING case {cases} frame {frames}: {string.Join("; ", problems)}"); }
            }
        }
        Console.WriteLine($"BATTLEVM_FRAME_PACING cases={cases} frames={frames} failed={failed}");
        return failed == 0 ? 0 : 1;
    }
}
