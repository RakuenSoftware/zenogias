// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests;

/// <summary>Normal pad selection from the map's live camera and verified native direction table.</summary>
internal static class RouteWorldMapHeading
{
    internal static readonly (string Action, int Pad)[] Directions =
    [ ("ui_up",0x1000), ("ui_right",0x2000), ("ui_down",0x4000), ("ui_left",0x8000),
      ("ui_up+ui_right",0x3000), ("ui_right+ui_down",0x6000), ("ui_down+ui_left",0xc000), ("ui_left+ui_up",0x9000) ];

    internal static string Button(WorldMapControlRules rules, int camera, int heading)
    {
        // Scheduled headings retain the field convention (east0/north400); the native map uses north0/east400.
        int wanted = (0x400 - heading) & 0xfff, best = int.MaxValue; string? result = null;
        foreach (var (action, pad) in Directions)
        {
            int actual = 0;
            if (!rules.Steer(pad, camera & 0xfff, ref actual, out _, out _)) continue;
            int distance = Math.Abs(((actual - wanted + 0x800) & 0xfff) - 0x800);
            if (distance < best) { best = distance; result = action; }
        }
        return result ?? throw new InvalidOperationException("The map direction table has no normal steering input.");
    }
}
