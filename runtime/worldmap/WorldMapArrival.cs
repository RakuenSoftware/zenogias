// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>Which branch of the arrival placed the party.</summary>
public enum WorldMapArrivalSource
{
    /// <summary>+0x1836 set, travel mode 1 or 2: the saved place on foot / in Gears (800733d8).</summary>
    SavedPlace,
    /// <summary>+0x1836 set, travel mode 4, 5 or 7; or bit 0x2000 of +0x1834: the saved Yggdrasil place (80073418, 8007346c).</summary>
    SavedYggdrasil,
    /// <summary>+0x1836 set with travel mode 0, 3 or 6: the jump table 8006fb24 leaves the place untouched.</summary>
    Unplaced,
    /// <summary>Arrival bit 0x8000 (a map battle's return): the map's saved block is restored (8007565c, 80075d4c).</summary>
    BattleReturn,
    /// <summary>The entry table's first record with the position id (80073494).</summary>
    Entry,
    /// <summary>No record has the id: the map origin (80073508).</summary>
    Origin,
}

/// <summary>Where the party stands when the playable map starts: x, y, z in 20.12 map units and the leader's heading
/// (4096 to the turn). Y is null where the branch leaves the height alone.</summary>
public readonly record struct WorldMapArrivalPlace(int X, int? Y, int Z, int Heading, WorldMapArrivalSource Source);

/// <summary>
/// The playable map's arrival, as the program runs it once per map entry. The entry routine 80070cfc reads the save
/// record's resume words: the party heading 8009c584 = +0x231c (80070fe0), the position id 8009d3d4 = +0x231e
/// (80070fd8), arrival bit 0x8000 of +0x2320 -> 8009c894 (80070f64..80070f8c); then the travel mode 80073300
/// (80070f5c). The first pass of the map loop (800723d4..80072434) then places the party:
/// <list type="bullet">
/// <item>+0x1836 set: 80073398 clears it and by travel mode (table 8006fb24): 1, 2 -> x = +0x1820 &lt;&lt; 12,
/// z = +0x1822 &lt;&lt; 12 (unsigned halfwords), heading = +0x1824; 4, 5, 7 -> 8008dff4 (x, y, z = signed +0x182c,
/// +0x182e, +0x1830 &lt;&lt; 12) and heading = +0x1832; 3, 6 and 0 place nothing.</item>
/// <item>else arrival bit 0x8000: the saved map block is restored (8007565c, 80075d4c).</item>
/// <item>else 80073448: bit 0x2000 of +0x1834 set -> it is cleared and the saved Yggdrasil place is used as above;
/// otherwise the entry table [0x8009d3f4] (8-byte records {x, id, z, 0}, ended by id -1) is searched for the id
/// (signed halfword compare); a hit gives x = record x &lt;&lt; 12, y = 0, z = record z &lt;&lt; 12, no hit the origin.</item>
/// </list>
/// The one implementation for every configuration and every arrival; the campaign's travel words are changed as retail
/// changes them.
/// </summary>
public static class WorldMapArrivalRoutine
{
    public static WorldMapArrivalPlace Resolve(WorldMapTravelState travel, WorldMapPackage map, int position, int heading, bool battleReturn, int travelMode)
    {
        heading &= 0xffff;
        if (travel.Resume != 0)
        {
            travel.Resume = 0;                                                                      // 800733ac
            return travelMode switch
            {
                1 or 2 => new(travel.Saved[0] << 12, null, travel.Saved[1] << 12, travel.Saved[2], WorldMapArrivalSource.SavedPlace),
                4 or 5 or 7 => SavedYggdrasil(travel),
                _ => new(0, null, 0, heading, WorldMapArrivalSource.Unplaced),
            };
        }
        if (battleReturn) return new(0, null, 0, heading, WorldMapArrivalSource.BattleReturn);
        if (travel.ArrivesAtSavedPosition)
        {
            travel.Flags = (ushort)(travel.Flags & 0xdfff);                                         // 80073468..80073478
            return SavedYggdrasil(travel);
        }
        position &= 0xffff;
        foreach (var entry in map.Entries)                                                          // 800734c8..80073504
            if (entry.Id == position) return new(entry.X << 12, 0, entry.Z << 12, heading, WorldMapArrivalSource.Entry);
        return new(0, 0, 0, heading, WorldMapArrivalSource.Origin);
    }

    /// <summary>8008dff4 and the heading +0x1832 (80073428, 8007347c).</summary>
    private static WorldMapArrivalPlace SavedYggdrasil(WorldMapTravelState travel) =>
        new((short)travel.YggdrasilX << 12, (short)travel.YggdrasilY << 12, (short)travel.YggdrasilZ << 12, travel.YggdrasilHeading, WorldMapArrivalSource.SavedYggdrasil);
}
