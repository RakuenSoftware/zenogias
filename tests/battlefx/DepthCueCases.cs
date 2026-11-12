using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`depthcuecases FILE`: retail/retail_depth_cue_cases.py against GteDepthCue.FogNearFar (from InitGeom's
/// registers), FieldProjection.Rtps's FLAG with the cue (bits 16, 15, 12 and the summary) and the battle's sprite entry
/// (BattleCamera.CuedSpriteEntry: 0 when bit 15 is set, else SZ3 &gt;&gt; 2 &gt;&gt; 2 with bias 0).</summary>
internal static class DepthCueCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, points = 0, overflows = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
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
        Console.WriteLine($"BATTLEFX_DEPTH_CUE cases={total} failed={failed} points={points} bit15={overflows}");
        return failed == 0 ? 0 : 1;
    }
}
