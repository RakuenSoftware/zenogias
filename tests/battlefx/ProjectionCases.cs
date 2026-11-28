// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Field;

namespace Xeno.Tests.BattleFx;

/// <summary>`projectioncases FILE`: RotTransPers 8004a64c and RotTransPers4 8004a7bc in the MIPS sandbox on the modelled
/// coprocessor (retail/retail_projection_cases.py) against FieldProjection.RotTransPers (each corner, H 200h, offset (a0h,
/// a4h)), the otz BattleCamera.SpriteEntry takes (SZ3 &gt;&gt; 2 of the view z) and BattleCamera.QuadOtz (AVSZ4 of the four).</summary>
internal static class ProjectionCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, saturated = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var r = item.GetProperty("rotation").EnumerateArray().Select(e => e.GetInt32()).ToArray(); var t = item.GetProperty("translation").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var m = new GteMatrix((short)r[0], (short)r[1], (short)r[2], (short)r[3], (short)r[4], (short)r[5], (short)r[6], (short)r[7], (short)r[8], t[0], t[1], t[2]);
            var v = item.GetProperty("vectors").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
            (int, int) P(int k) => FieldProjection.RotTransPers(m, (v[k][0], v[k][1], v[k][2]), BattleCamera.ScreenDistance, 0xa0, 0xa4);
            int Z(int k) => PsxGte.RotTrans(m, v[k][0], v[k][1], v[k][2]).Z;
            var single = item.GetProperty("single"); var quad = item.GetProperty("quad");
            string? problem = null;
            var s = single.GetProperty("sxy").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            if (P(0) != (s[0], s[1])) problem = $"RotTransPers {P(0)} retail ({s[0]}, {s[1]})";
            else if (BattleCamera.ScreenZ(Z(0)) >> 2 != single.GetProperty("otz").GetInt32()) problem = $"otz {BattleCamera.ScreenZ(Z(0)) >> 2} retail {single.GetProperty("otz").GetInt32()}";
            else
            {
                var q = quad.GetProperty("sxy").EnumerateArray().Select(e => e.EnumerateArray().Select(x => x.GetInt32()).ToArray()).ToArray();
                for (int k = 0; k < 4 && problem == null; k++) if (P(k) != (q[k][0], q[k][1])) problem = $"RotTransPers4 corner {k} {P(k)} retail ({q[k][0]}, {q[k][1]})";
                int otz = BattleCamera.QuadOtz(Z(0), Z(1), Z(2), Z(3));
                if (problem == null && otz != quad.GetProperty("otz").GetInt32()) problem = $"AVSZ4 otz {otz} retail {quad.GetProperty("otz").GetInt32()}";
            }
            if ((single.GetProperty("flag").GetUInt32() & 0x6000) != 0) saturated++;
            if (problem != null) { failed++; if (failed <= 8) Console.WriteLine($"case {total}: {problem}"); }
        }
        Console.WriteLine($"BATTLEFX_PROJECTION cases={total} failed={failed} screen_saturated={saturated}");
        return failed == 0 ? 0 : 1;
    }
}
