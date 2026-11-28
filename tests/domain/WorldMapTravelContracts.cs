// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Tests.Domain;

internal static class WorldMapTravelContracts
{
    /// <summary>80073300..80073344: the travel mode follows travel flag 0x4000 and the Yggdrasil form.</summary>
    public static void Run()
    {
        var travel = new WorldMapTravelState();
        int Mode(ushort flags, bool mounted) { travel.Flags = flags; return travel.TravelMode(mounted); }
        if (Mode(0x0001, false) != 1 || Mode(0x0001, true) != 2 || Mode(0x4001, false) != 4 || Mode(0x6001, true) != 4 || Mode(0x4002, false) != 5 || Mode(0x4003, false) != 7 || Mode(0x4004, false) != 7)
            throw new Exception("World-map travel modes lost the retail flag mapping.");
        bool rejected = false; try { Mode(0x4000, false); } catch (InvalidOperationException) { rejected = true; }
        if (!rejected) throw new Exception("An aboard travel word without a Yggdrasil form was accepted.");
        Console.WriteLine("XENO_WORLDMAP_TRAVEL_MODE_PASS foot=1 gear=2 type1=4 type2=5 flying=7 formless_rejected=1");
    }
}
