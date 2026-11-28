// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>`objectmatrixcases FILE`: retail 80022038 (retail/retail_object_matrix_cases.py) against
/// BattleEffectVm.ObjectRotation: the object's +0c rotation for random angles, scales, +40 bit 0 and motion scales +3a.</summary>
internal static class ObjectMatrixCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, rows = 0, columns = 0, scaled = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var task = new BattleEffectTask { Name = "case" };
            var a = item.GetProperty("angles").EnumerateArray().Select(e => e.GetInt32()).ToArray(); var s = item.GetProperty("scales").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            for (int k = 0; k < 3; k++) { task.SetObject16(k * 2, a[k]); task.SetObject16(6 + k * 2, s[k]); }
            int bit0 = item.GetProperty("bit0").GetInt32(); task.Set32(0x40, 0x1e000 | bit0); if (bit0 != 0) columns++; else rows++;
            int motion = item.TryGetProperty("motion", out var m) ? m.GetInt32() : 0; task.Set16(0x3a, motion); if (motion >> 1 != 0) scaled++;
            BattleEffectVm.ObjectRotation(task);
            var mine = Enumerable.Range(0, 9).Select(k => (int)task.ObjectS16(0xc + k * 2)).ToArray();
            var retail = item.GetProperty("rotation").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            if (item.GetProperty("error").ValueKind == JsonValueKind.String || !mine.SequenceEqual(retail)) { failed++; if (failed <= 5) Console.WriteLine($"case {total} bit0 {bit0}: [{string.Join(",", mine)}] retail [{string.Join(",", retail)}] {item.GetProperty("error")}"); }
        }
        Console.WriteLine($"BATTLEFX_OBJECT_MATRIX cases={total} failed={failed} rows_scaled={rows} columns_scaled={columns} motion_scaled={scaled}");
        return failed == 0 ? 0 : 1;
    }
}
