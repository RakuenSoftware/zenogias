// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`depthcuecases FILE`: retail/retail_depth_cue_cases.py against GteDepthCue.FogNearFar (from InitGeom's
/// registers), FieldProjection.Rtps's FLAG with the cue (bits 16, 15, 12 and the summary) and the battle's sprite entry
/// (BattleCamera.CuedSpriteEntry: 0 when bit 15 is set, else SZ3 &gt;&gt; 2 &gt;&gt; 2 with bias 0). Cases of kind
/// "battle_start": the scene's registers (InitGeom, or SetFogNearFar from it: the world map's and random fields') against
/// GteDepthCue.FogNearFar, and the registers after the battle module's set-up 8001b844 against GteDepthCue.Battle.</summary>
internal static class DepthCueCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, points = 0, overflows = 0, starts = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("kind", out var kind) && kind.GetString() == "battle_start")
            {
                total++; starts++; string? wrong = null;
                var left = item.GetProperty("fog") is { ValueKind: JsonValueKind.Array } fog
                    ? GteDepthCue.InitGeom.FogNearFar(fog[0].GetInt32(), fog[1].GetInt32(), fog[2].GetInt32()) : GteDepthCue.InitGeom;
                if (!item.GetProperty("reached").GetBoolean() || item.GetProperty("error").ValueKind != JsonValueKind.Null) wrong = $"retail set-up did not reach 8001b89c ({item.GetProperty("error")})";
                else if (left != new GteDepthCue(item.GetProperty("left_dqa").GetInt32(), item.GetProperty("left_dqb").GetInt32())) wrong = $"scene cue {left} retail ({item.GetProperty("left_dqa")}, {item.GetProperty("left_dqb")})";
                else if (GteDepthCue.Battle != new GteDepthCue(item.GetProperty("dqa").GetInt32(), item.GetProperty("dqb").GetInt32())) wrong = $"battle cue {GteDepthCue.Battle} retail ({item.GetProperty("dqa")}, {item.GetProperty("dqb")})";
                if (wrong != null) { failed++; Console.WriteLine($"battle start {item.GetProperty("scene")}: {wrong}"); }
                continue;
            }
            total++; string? problem = null;
            var cue = GteDepthCue.InitGeom.FogNearFar(item.GetProperty("near").GetInt32(), item.GetProperty("far").GetInt32(), item.GetProperty("h").GetInt32());
            if (cue.Dqa != item.GetProperty("dqa").GetInt32() || cue.Dqb != item.GetProperty("dqb").GetInt32()) problem = $"SetFogNearFar({item.GetProperty("near")}, {item.GetProperty("far")}, {item.GetProperty("h")}) = ({cue.Dqa}, {cue.Dqb}) retail ({item.GetProperty("dqa")}, {item.GetProperty("dqb")})";
            var camera = new BattleCamera { DepthCue = cue };
            foreach (var point in item.GetProperty("points").EnumerateArray())
            {
                if (problem != null) break;
                points++;
                var t = point.GetProperty("translation").EnumerateArray().Select(e => e.GetInt32()).ToArray();
                var m = GteMatrix.Identity with { TX = t[0], TY = t[1], TZ = t[2] };
                uint flag = FieldProjection.Rtps(m, (0, 0, 0), BattleCamera.ScreenDistance, 0xa0, 0xa4, cue).Flag, retail = point.GetProperty("flag").GetUInt32();
                if (flag != retail) { problem = $"RTPS z {t[2]:x}: flag {flag:x8} retail {retail:x8}"; break; }
                if ((retail & 0x8000) != 0) overflows++;
                int otz = (int)point.GetProperty("otz").GetUInt32();
                int entry = camera.CuedSpriteEntry(t[2], 0), want = (retail & 0x8000) != 0 ? 0 : otz >> BattleCamera.EntryShift;
                if (entry != want) problem = $"entry z {t[2]:x}: {entry} retail {want}";
            }
            if (problem != null) { failed++; if (failed <= 8) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_DEPTH_CUE cases={total} failed={failed} points={points} bit15={overflows} battle_starts={starts}");
        return failed == 0 ? 0 : 1;
    }
}
