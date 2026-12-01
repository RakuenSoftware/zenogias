// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The party tasks' links to each other and to the campaign: the walk to the Gears (player task phases 0x10..0x12,
/// leader Gear phases 0x10..0x12 and messages 4 / 7, party Gear messages 4 / 5) and the walk out of the Gears (player task
/// messages 2 / 6, party Gear and member messages 2 / 5).</summary>
public sealed partial class WorldMapEncounters
{
    private WorldMapGearParty? _gearParty;
    /// <summary>Task 4's +0x2c while the party is aboard: the ground at 8009c5ac its riding placement 8008c364 left (arrival,
    /// battle resume), or its last walk step into the hull; phase 2 (8008ccd4) copies only the place and heading.</summary>
    private int _aboardGearY;
    /// <summary>The party Gears' animation +0xaf aboard, likewise: 0 from the riding placement, else the walk in's.</summary>
    private readonly int[] _aboardGearPose = new int[2];

    /// <summary>8009be6c, the one cylinder list the party's movers test (the hull and the object tasks register into it).</summary>
    public WorldMapCylinders PartyCylinders => FootCylinders;

    /// <summary>The links each Gear task reads (<see cref="WorldMapGearParty"/>), one record per map.</summary>
    private void BindParty(XenoWorld world)
    {
        _gearParty ??= new WorldMapGearParty(() => world.PartyCount, slot => InGear(world, slot), slot => SetInGear(world, slot, true),
            slot => world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot, slot => GearTask(slot) ?? Revive(world, slot), () => Gear ?? _parkedGear, slot => Members[slot - 1]);
        foreach (var gear in new[] { Gear, _parkedGear }) if (gear != null) gear.Party ??= _gearParty;
        for (int slot = 1; slot < 3; slot++) if (GearTask(slot) is { } task) task.Party ??= _gearParty;
    }

    /// <summary>The player task's links beyond the re-board's: the party count, slot 0's saved Gear place (variable words 22, 23,
    /// +0x1826) and its in-Gear byte.</summary>
    private WorldMapLeader.Party LeaderLinks(XenoWorld world, WorldMapLeader.Party party) => party with
    {
        Count = world.PartyCount,
        SavedGear = () => ((short)world.Variables.Read(GearWords + 2, false) << 12, (short)world.Variables.Read(GearWords + 4, false) << 12, world.WorldMap.Saved[3]),
        LeaveGear = () => SetInGear(world, 0, false),
    };

    /// <summary>After the tasks of an on-foot frame: the player task's gathering (message 6 at the party count) wrote travel mode 1
    /// (8008a7d0); the leader's Gear back in phase 1 with slot 0 in it (the walk to the Gears done, or a party of one) drives from
    /// the next frame with the riding party Gears; its gathering (message 7) wrote travel mode 2 (8008c90c).</summary>
    private void PartyHandover(XenoWorld world)
    {
        if (Leader is { Gathered: true }) TravelMode = 1;
        if (_parkedGear is not { State: 0 or 1 } gear || !InGear(world, 0)) return;
        if (gear.Gathered) TravelMode = 2;
        Gear = gear; _parkedGear = null;
        for (int slot = 1; slot < 3; slot++)
            if (InGear(world, slot) && _parkedFollowers[slot - 1] is { } follower) { Followers[slot - 1] = follower; _parkedFollowers[slot - 1] = null; }
        _partyX = gear.X; _partyZ = gear.Z; _partyY = gear.Y;
    }
}
