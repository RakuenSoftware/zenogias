// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Battling;

namespace Xeno.Tests.BattleUi;

/// <summary>Replays the retail camera cases through <see cref="BattleCamera"/> and compares every register after each frame.</summary>
internal static class CameraCases
{
    public static int Run(string path, byte[] executable)
    {
        var arctangent = BattlingArctangent.FromExecutable(executable);
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int cases = 0, match = 0, frames = 0; var modes = new SortedDictionary<int, int>(); var shown = 0;
        foreach (var c in document.RootElement.EnumerateArray())
        {
            cases++;
            BattlePoint P(JsonElement e) => new((short)e[0].GetInt32(), (short)e[1].GetInt32(), (short)e[2].GetInt32());
            var subjects = c.GetProperty("subjects").EnumerateArray().Select(s => new BattleCameraSubject(s.GetProperty("drawn").GetBoolean(), s.GetProperty("hidden").GetBoolean(), s.GetProperty("mounted").GetBoolean(),
                s.GetProperty("x").GetInt32(), s.GetProperty("y").GetInt32(), s.GetProperty("z").GetInt32(), (short)s.GetProperty("height").GetInt32())).ToArray();
            var angles = c.GetProperty("angles");
            var camera = new BattleCamera
            {
                GearHeightsOff = c.GetProperty("gearHeightsOff").GetBoolean(), Pitch = (short)angles[0].GetInt32(), Yaw = (short)angles[1].GetInt32(), Roll = (short)angles[2].GetInt32(),
                Rate = c.GetProperty("rate").GetInt32(), EyeGoal = P(c.GetProperty("eyeGoal")), TargetGoal = P(c.GetProperty("targetGoal")), Eye = P(c.GetProperty("eye")), Target = P(c.GetProperty("target")),
                Distance = c.GetProperty("distance").GetInt32(), Smoothing = 1, Mode = 0,
            };
            int mode = c.GetProperty("mode").GetInt32(); modes[mode] = modes.GetValueOrDefault(mode) + 1;
            var orbit = default(BattleCameraSubject);
            (int, int, int) T(JsonElement e) => (e[0].GetInt32(), e[1].GetInt32(), e[2].GetInt32());
            if (mode == 1) camera.Frame(c.GetProperty("mask").GetInt32(), subjects);
            else
            {
                camera.SetMode(mode);
                if (mode == 2) { camera.EyeController = T(c.GetProperty("eyeController")); camera.TargetController = T(c.GetProperty("targetController")); }
                if (mode == 3)
                {
                    var o = c.GetProperty("orbit"); orbit = new(true, false, false, o[0].GetInt32(), o[1].GetInt32(), o[2].GetInt32(), 0);
                    camera.OrbitDistance = c.GetProperty("orbitDistance").GetInt32(); camera.OrbitAngle = (short)c.GetProperty("orbitAngle").GetInt32();
                }
            }
            bool ok = true; int frame = 0;
            foreach (var expected in c.GetProperty("frames_out").EnumerateArray())
            {
                if (frame > 0) { camera.Update(subjects, orbit, arctangent); frames++; }
                var differences = new List<string>();
                void Check(string name, object have, object want) { if (!Equals(have, want)) differences.Add($"{name} {have} != {want}"); }
                Check("eyeGoal", camera.EyeGoal, P(expected.GetProperty("eyeGoal"))); Check("targetGoal", camera.TargetGoal, P(expected.GetProperty("targetGoal")));
                Check("eye", camera.Eye, P(expected.GetProperty("eye"))); Check("target", camera.Target, P(expected.GetProperty("target")));
                Check("distance", camera.Distance, expected.GetProperty("distance").GetInt32()); Check("mode", camera.Mode, expected.GetProperty("mode").GetInt32());
                Check("smoothing", camera.Smoothing, expected.GetProperty("smoothing").GetInt32());
                if (mode == 1) { Check("mask", camera.Mask, expected.GetProperty("mask").GetInt32()); Check("shared", camera.SharedDistance, (short)expected.GetProperty("shared").GetInt32()); }
                if (frame > 0)
                {
                    Check("viewRange", camera.ViewRange, expected.GetProperty("viewRange").GetInt32());
                    Check("viewPitch", camera.ViewPitch, (short)expected.GetProperty("viewPitch").GetInt32()); Check("viewYaw", camera.ViewYaw, (short)expected.GetProperty("viewYaw").GetInt32());
                }
                if (differences.Count > 0) { ok = false; if (shown++ < 8) Console.WriteLine($"case {cases - 1} mode {mode} frame {frame}: {string.Join("; ", differences)}"); break; }
                frame++;
            }
            if (ok) match++;
        }
        Console.WriteLine($"BATTLEUI_CAMERA_RETAIL cases={cases} match={match} differ={cases - match} frames={frames} modes={string.Join(",", modes.Select(m => $"{m.Key}:{m.Value}"))}");
        return cases == match ? 0 : 1;
    }
}
