// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>`screen --cases=FILE`: the actor draw pass's screen test 80075e84..80075ecc (retail_screen_test_cases.py) against
/// <see cref="FieldProjection.OffScreen"/>: script entity +4 bit 0x200 set when off screen, cleared otherwise.</summary>
internal static class ScreenTestCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        int cases = 0, failed = 0, off = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            cases++;
            int x = item.GetProperty("x").GetInt32(), y = item.GetProperty("y").GetInt32();
            uint flags = item.GetProperty("flags").GetUInt32(), expected = item.GetProperty("result").GetUInt32();
            bool offScreen = FieldProjection.OffScreen(x, y); if (offScreen) off++;
            uint got = offScreen ? flags | 0x200 : flags & ~0x200u;
            if (got != expected && failed++ < 5) Console.WriteLine($"SCREEN x {x} y {y} flags {flags:x}: {got:x} != retail {expected:x}");
        }
        Console.WriteLine($"retail screen test cases: {cases - failed} match, {failed} differ ({off} off screen)");
        return failed == 0 && cases > 0 ? 0 : 1;
    }
}
