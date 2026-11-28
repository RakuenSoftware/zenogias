// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleUi;

/// <summary>Replays the retail scene shake cases (800b3658 starts, 800b3358 steps) through <see cref="BattleCamera.Shake"/> /
/// <see cref="BattleCamera.StepShake"/> and compares the offset 800c354c, the amplitude, the steps left and the task's end
/// after every operation.</summary>
internal static class ShakeCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int cases = 0, match = 0, steps = 0, starts = 0, ends = 0, shown = 0;
        foreach (var c in document.RootElement.EnumerateArray())
        {
            cases++; var camera = new BattleCamera(); bool ok = true; int index = 0;
            var states = c.GetProperty("states");
            foreach (var op in c.GetProperty("ops").EnumerateArray())
            {
                if (op.GetProperty("kind").GetString() == "start")
                {
                    var v = op.GetProperty("vector"); starts++;
                    camera.Shake(v[0].GetInt32(), v[1].GetInt32(), v[2].GetInt32(), op.GetProperty("ticks").GetInt32());
                }
                else { camera.StepShake(); steps++; }
                var want = states[index++];
                BattlePoint P(JsonElement e) => new((short)e[0].GetInt32(), (short)e[1].GetInt32(), (short)e[2].GetInt32());
                var differences = new List<string>();
                void Check(string name, object have, object expected) { if (!Equals(have, expected)) differences.Add($"{name} {have} != {expected}"); }
                bool ended = want.GetProperty("ended").GetBoolean();
                Check("offset", camera.ShakeOffset, P(want.GetProperty("offset"))); Check("ended", !camera.Shaking, ended);
                if (!ended) { Check("amplitude", camera.ShakeAmplitude, P(want.GetProperty("amplitude"))); Check("left", camera.ShakeStepsLeft, want.GetProperty("left").GetInt32()); }
                if (differences.Count > 0) { ok = false; if (shown++ < 8) Console.WriteLine($"case {cases - 1} op {index - 1}: {string.Join("; ", differences)}"); break; }
            }
            if (ok) match++;
            if (!camera.Shaking) ends++;
        }
        Console.WriteLine($"BATTLEUI_SHAKE_RETAIL cases={cases} match={match} differ={cases - match} starts={starts} steps={steps} ended={ends}");
        return cases == match ? 0 : 1;
    }
}
