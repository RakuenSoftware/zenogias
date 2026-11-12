using System;

namespace Xeno;

/// <summary>The map's player-controlled movers: the Yggdrasil under player control (task 7, state 3) and, after the
/// disembark, the leader's Gear (task 4). One owner per map scene beside the encounter timers it feeds.</summary>
public sealed partial class WorldMapEncounters
{
    public WorldMapShip? Ship { get; private set; }
    public WorldMapGear? Gear { get; private set; }
    /// <summary>Party Gears of slots 1 and 2 (tasks 5 and 6), null for an empty slot.</summary>
    public readonly WorldMapGearFollower?[] Followers = new WorldMapGearFollower?[2];
    /// <summary>The exit group the active mover tests (8008cc48 Gear: 1, 8008f16c ship: 2), 0 on foot, -1 while a
    /// scripted part (descent, walk-out) owns the party.</summary>
    public int ExitGroup => Gear is { State: 1 } ? 1 : Gear != null ? -1 : Ship is { State: 3 or 4 } ? 2 : Ship is null or { State: 1 } ? 0 : -1;
    /// <summary>The record of the exit group the mover stands in (800ad7d8), or -1.</summary>
    public int ShownRecord => Gear is { State: 1 } gear ? gear.Record : Gear == null && Ship is { State: 3 or 4 } ship ? ship.Record : -1;
    /// <summary>1 on the frame circle asks to enter the shown exit (8008c9b4 / 8008faac hand it to the exit prompt).</summary>
    public int Confirmed { get; private set; }
    /// <summary>1 once the party sits in its Gears on the map (8008f918..8008f980).</summary>
    public int Mounted => Gear != null ? 1 : 0;

    /// <summary>8008e2b0: an aboard arrival in mode 1 starts the ship in state 3 at the arrival place and the party heading
    /// 8009c584 (8008e2e4), both from the one arrival routine (<see cref="WorldMapArrivalRoutine"/>: the entry point with
    /// +0x231c, or with travel flag 0x2000 the saved Yggdrasil place and +0x1832).</summary>
    public void BeginShip(XenoWorld world, WorldMapArrivalPlace place)
    {
        var travel = world.WorldMap; var rules = Package.Controls ?? throw new InvalidOperationException("The installed map predates the converted Yggdrasil control.");
        if (!travel.Aboard) throw new InvalidOperationException("A mode-1 Yggdrasil arrival needs the party aboard (travel flag 0x4000).");
        int x = place.X >> 12, z = place.Z >> 12, heading = place.Heading & 0xffff;
        Ship = new WorldMapShip(Package, rules, travel.TravelMode(false), travel.YggdrasilType, x << 12, z << 12, heading);
        // 8008e458..8008e470: the init stores the place (8008e034) and the heading as the saved ones before the first frame
        // turns from them.
        Ship.Store(travel);
        StartSeaObjects(world);
    }

    /// <summary>An arrival in travel mode 2 (8008c530 task 4, 8008d3f0 / 8008dd6c tasks 5 and 6, 8008e190 task 7): the
    /// leader's Gear and the Gears of the slots whose in-Gear byte is set start in state 1 at the arrival place; the
    /// Yggdrasil, when the travel flags name a form, parks at its saved place.</summary>
    public void BeginGears(XenoWorld world, WorldMapArrivalPlace place)
    {
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        if (world.WorldMap.EntryTravelMode(true) != 2) throw new InvalidOperationException($"Travel flags {world.WorldMap.Flags:x4} do not put the party in its map Gears.");
        if (world.PartyRecord(0) is not { Mounted: true }) throw new InvalidOperationException("Travel mode 2 without the leader in its Gear (task 4 stays idle) is not converted.");
        Ship = WorldMapShip.Parked(Package, rules, world.WorldMap);
        Ship?.Store(world.WorldMap);   // 8008e458: the init stores its place (on the ground) and heading
        Gear = new WorldMapGear(Package, rules, Ship, place);
        for (int slot = 1; slot < 3; slot++)
            Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { Mounted: true } ? new WorldMapGearFollower(rules, Gear, 4 + slot, place) : null;
        // 8008c4bc..8008c50c: a riding slot's Gear is on the map (variable word 21 + 3 * slot = 0x400); each init then stores
        // its place (8008c69c..8008c6d0, 8008d4d0..8008d504, 8008de4c..8008de80).
        world.Variables.Write(GearWords, 0x400); StoreGear(world, 0, Gear.X, Gear.Z, Gear.Heading);
        for (int slot = 1; slot < 3; slot++)
            if (Followers[slot - 1] is { } follower) { world.Variables.Write(GearWords + slot * 6, 0x400); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); }
        StartSeaObjects(world);
    }

    /// <summary>8009c7e8: L2 and R2 held together on the last pad read (80090a18).</summary>
    private bool _toggleHeld;

    /// <summary>80090a18: the request 8009bd34 is L2 and R2 (pad bits 1 and 2) newly held together.</summary>
    private bool Toggle(int held)
    {
        bool both = (held & 3) == 3, request = both && !_toggleHeld; _toggleHeld = both; return request;
    }

    /// <summary>The Gear tasks 4..6 while their slots walk: retail keeps them in their update (phase 1, the parked branch
    /// 8008cca4 for an in-Gear byte of 0: idle pose 3, exhaust emitter 0x2c stopped) at their last place, with the leader's
    /// trail 8009cec4 as it was.</summary>
    private WorldMapGear? _parkedGear;
    private readonly WorldMapGearFollower?[] _parkedFollowers = new WorldMapGearFollower?[2];
    /// <summary>The parked Gears (tasks 4..6) while the party walks: slot 0's and the party Gears of slots 1 and 2.</summary>
    public WorldMapGear? ParkedGear => _parkedGear;
    public WorldMapGearFollower? ParkedFollower(int slot) => _parkedFollowers[slot - 1];

    /// <summary>80071594..800715b8: the in-Gear bytes +0x22b1..+0x22b3 are copied to +0x183c..+0x1840 before the toggle
    /// changes them (80075d4c compares the two to find who boarded or left).</summary>
    private static void CopyGearBytes(XenoWorld world)
    {
        for (int slot = 0; slot < 3; slot++) world.WorldMap.GearCopy[slot] = (ushort)(world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { Mounted: true } ? 1 : 0);
    }

    /// <summary>80071594..800715d8 with party slot 0 in its Gear: every slot leaves its Gear (+0x22b1.. cleared); 80075d4c
    /// stands each one who left at its Gear's place (task 1 + slot +0x28 = task 4 + slot +0x28) and sets travel mode 1 (the
    /// party is not aboard). The Gear tasks stay where they are, parked (their saved place, variable words 21..29, keeps them).</summary>
    private void Dismount(XenoWorld world)
    {
        CopyGearBytes(world);
        for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member) member.Mounted = false;
        _partyX = Gear!.X; _partyZ = Gear.Z;
        _parkedGear = Gear; _parkedFollowers[0] = Followers[0]; _parkedFollowers[1] = Followers[1];
        Gear = null; Followers[0] = Followers[1] = null;
    }

    /// <summary>The on-foot pad read (80090a84, ending in 80090a18) and the loop's toggle (800714c8..80071680): with the body
    /// byte 0, no fade, no shown name or message, no battle due and the party (8009d55c) not on terrain 4, L2+R2 copies the
    /// in-Gear bytes to +0x183c.. and seats every slot whose character has a Gear (character record +0 not 0xff:
    /// 800715dc..80071680); 80075d4c then moves each seated slot's Gear task to its member (task 4 + slot +0x28 and +0x58 from
    /// task 1 + slot), sets its variable word 21 + 3 * slot to 0x400 (the Gear is on the map) and travel mode 2. The Gear tasks
    /// were parked by the dismount and keep their trail. Returns whether anyone boarded.</summary>
    public bool FootToggle(XenoWorld world, int held, bool exitShown, int x, int z, int heading)
    {
        if (!Toggle(held) || BodyByte != 0 || FadeFrames > 0 || exitShown || Due != 0) return false;
        if (Package.TerrainType(x, z) == 4) return false;
        bool any = false;
        for (int slot = 0; slot < 3; slot++)
            if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member && (uint)member.Gear.Id < (uint)world.Gears.Length) any = true;
        CopyGearBytes(world);
        if (!any) return false;
        // The Gear task of a slot that never rode on this map has no trail (8009cec4 is filled only by its init in travel mode
        // 1..3 with the slot in its Gear, 8008c5b8..8008c688): not established, so refused precisely.
        if (_parkedGear == null) throw new NotSupportedException("Boarding the Gears on foot (L2+R2, 80075d4c) on a map the party entered on foot: the Gear task's trail 8009cec4 was never filled.");
        for (int slot = 0; slot < 3; slot++)
            if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member && (uint)member.Gear.Id < (uint)world.Gears.Length) member.Mounted = true;
        // 80075d4c: the slots whose byte changed take their member's place; on foot only the leader's place is the party's
        // (tasks 2 and 3 are not drawn on foot and stand on the leader), so the party Gears take it too.
        Gear = _parkedGear; _parkedGear = null; Gear.Board(x, z, heading);
        world.Variables.Write(GearWords, 0x400); StoreGear(world, 0, Gear.X, Gear.Z, Gear.Heading);
        for (int slot = 1; slot < 3; slot++)
        {
            Followers[slot - 1] = world.PartyRecord(slot) is { Mounted: true } ? _parkedFollowers[slot - 1] : null; _parkedFollowers[slot - 1] = null;
            if (Followers[slot - 1] is { } follower) { follower.Board(x, z, heading); world.Variables.Write(GearWords + slot * 6, 0x400); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); }
        }
        _partyX = x; _partyZ = z;
        return true;
    }

    /// <summary>80059179 as the playable set-up leaves it (80072918..80072938): 1 in the configuration whose index is
    /// <see cref="WorldMapProgram.GearGateConfiguration"/>, else 0; the frame loop serves L2+R2 only while it is 0
    /// (800714c8). (The map menu changes it only while the menu is open, 80075920 / 80075d28.)</summary>
    public int BodyByte => Package.Configuration == Package.Program.GearGateConfiguration ? 1 : 0;

    /// <summary>Variable words 21..29 (+0x195a): per party slot {field the Gear stands in (0x400 the map), x, z} in map units.</summary>
    public const int GearWords = 0x2a;

    /// <summary>The Gear tasks' saved place: x, z (map units) into variable words 22 + 3 * slot, 23 + 3 * slot and the heading
    /// into +0x1826 + 2 * slot (task 4: 8008c6ac..8008c6d0 at its init, 8008d390..8008d3c4 at the end of every update; tasks
    /// 5 and 6: 8008d4e0 / 8008de5c at their inits, 8008dcf8..8008dd48 at the end of every update).</summary>
    private static void StoreGear(XenoWorld world, int slot, int x, int z, int heading)
    {
        world.Variables.Write(GearWords + 2 + slot * 6, x >> 12); world.Variables.Write(GearWords + 4 + slot * 6, z >> 12);
        world.WorldMap.Saved[3 + slot] = unchecked((ushort)heading);
    }

    /// <summary>One map frame of the controlled mover, then the map loop's encounter check over its exit group.
    /// Returns what the ship asked for (exit, dock, bridge); a Gear's circle in an exit sets Confirmed.</summary>
    public WorldMapShipEvent AdvanceControl(XenoWorld world, int held, int pressed, int camera, bool busy)
    {
        if (Ship == null && Gear == null) throw new InvalidOperationException("No Yggdrasil or map Gear is under player control.");
        Confirmed = 0;
        if (Formation >= 0) return WorldMapShipEvent.None;
        if (!_entered) { Reset(world.WorldMap.Flags); Enter(); _entered = true; }
        if (FadeFrames > 0) FadeFrames--;
        bool stepped = false; var happened = WorldMapShipEvent.None;
        if (Gear is { } gear)
        {
            // 8008eb30 / 80090620: the parked ship stands 0x1000 above the ground and keeps storing the saved Yggdrasil cells.
            Ship?.ParkedFrame(world.WorldMap);
            stepped = gear.Frame(held, pressed, camera, world.WorldMap, out bool confirm);
            if (confirm) Confirmed = 1;
            // Tasks 5 and 6 run after task 4 in the same frame (80099e8c).
            StoreGear(world, 0, gear.X, gear.Z, gear.Heading);
            for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] is { } follower) { follower.Frame(world.WorldMap); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); }
            _partyX = gear.X; _partyZ = gear.Z;
        }
        else
        {
            var ship = Ship!;
            happened = ship.Frame(held, pressed, camera, Surface, world.WorldMap);
            _partyX = ship.X; _partyZ = ship.Z; stepped = ship.Stepped;
            if (happened == WorldMapShipEvent.Disembarked)
            {
                // 8008f918..8008f980: each present slot sits in its Gear; 80075228 resets the timers (now the foot period).
                for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member) member.Mounted = true;
                Reset(world.WorldMap.Flags);
                Gear = new WorldMapGear(Package, Package.Controls!, ship);
                // 8008f918..8008f980: messages 5:3 and 6:3 go to the Gears of the present slots 1 and 2.
                for (int slot = 1; slot < 3; slot++) Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot ? new WorldMapGearFollower(Package.Controls!, ship, Gear, 4 + slot) : null;
            }
            else if (happened == WorldMapShipEvent.Exit) Confirmed = 1;
            else if (happened == WorldMapShipEvent.Dock) throw new InvalidOperationException("The Yggdrasil docking sequence (exit kind 2, 8008f2a4, states 0x20..0x22) is not converted.");
            else if (happened == WorldMapShipEvent.Bridge) throw new InvalidOperationException("The return to the Yggdrasil bridge (triangle, 8007193c -> 290:3) is not converted.");
        }
        SeaObjects?.Advance(world);   // the object tasks (slots 15..) after the movers (slots 4..7)
        if (!Armed) return happened;
        if (stepped) Step(world.NextRandom);
        // 800714c8..80071564: the mount toggle the Gear's pad read raised (80090a18: L2 and R2 newly held together) is served
        // after the tasks when nothing else holds the party: no fade, no shown exit or message, no encounter due this frame
        // (8009d80c), and the party not on terrain 4 (80071578..8007158c).
        if (Gear is { PadRead: true } mover && Toggle(held) && BodyByte == 0 && FadeFrames == 0 && mover.ShownName == -1 && mover.Message == -1 && Due == 0 && Package.TerrainType(mover.X, mover.Z) != 4)
        {
            Dismount(world); happened = WorldMapShipEvent.Dismounted;
        }
        if (Gear == null && happened == WorldMapShipEvent.Dismounted) { Due = 0; return happened; }
        Check(_partyX, _partyZ, world.Variables.Read(0, false), busy, world.NextRandom, ExitGroup);
        Due = 0;
        return happened;
    }
}
