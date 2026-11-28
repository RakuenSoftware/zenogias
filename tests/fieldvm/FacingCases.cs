// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>`facing --cases=FILE`: the facing pass's ease (retail_facing_cases.py: 80073988 -> 80073930 in the sandbox)
/// against <see cref="FieldInterpreter.Ease"/>.</summary>
internal static class FacingCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        int cases = 0, failed = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            cases++;
            int current = item.GetProperty("current").GetInt32(), goal = item.GetProperty("goal").GetInt32(), rate = item.GetProperty("rate").GetInt32(), snap = item.GetProperty("snap").GetInt32();
            int expected = (int)item.GetProperty("result").GetUInt32(), got = FieldInterpreter.Ease(current, goal, rate, snap);
            if (got != expected && failed++ < 5) Console.WriteLine($"FACING current {current:x} goal {goal:x} rate {rate:x} snap {snap}: {got:x} != {expected:x}");
        }
        Console.WriteLine($"retail facing cases: {cases - failed} match, {failed} differ");
        return failed == 0 ? 0 : 1;
    }
}
