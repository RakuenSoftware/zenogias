// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// 8007ff14's fuel-cost cells, written into the slot's glyph mapping at each Gear turn set-up (after the latch 8009a2d4):
/// for the three basic Gear records (800d2c0c, the low byte of each record's +24h fuel cost) cells 10h + 4 * record ..
/// + 2 are emptied (ffh), then the cost's digits are written left-aligned as glyphs 83h + digit (hundreds while 100 or
/// more, tens while 10 or more or after a hundreds digit, the ones always). The attack page's layout reads them.
/// </summary>
public static class GearTurnCells
{
    public static void Write(Span<int> mapping, ReadOnlySpan<int> fuelCosts)
    {
        if (mapping.Length != 28 || fuelCosts.Length < 3) throw new ArgumentException("8007ff14 writes three fuel costs into a 28-cell mapping.");
        for (int record = 0; record < 3; record++)
        {
            int cost = fuelCosts[record] & 0xff, cell = 16 + 4 * record, written = 0;
            mapping[cell] = mapping[cell + 1] = mapping[cell + 2] = 0xff;
            if (cost >= 100) { mapping[cell + written++] = 0x83 + cost / 100; cost %= 100; }
            if (cost >= 10 || written != 0) { mapping[cell + written++] = 0x83 + cost / 10; cost %= 10; }
            mapping[cell + written] = 0x83 + cost;
        }
    }
}
