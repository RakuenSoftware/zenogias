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
        Ship.Store(travel); EnterSpacing(rules);
        // 8008c364 / 8008c690: the Gear tasks start aboard (phase 2, hidden); a riding slot's Gear is on the map (8008c4bc).
        for (int slot = 0; slot < 3; slot++)
        {
            _gearTask[slot] = GearTaskLives(world, slot);
            if (_gearTask[slot] && world.PartyRecord(slot) is { Mounted: true }) world.Variables.Write(GearWords + slot * 6, 0x400);
        }
        StartSeaObjects(world);
    }

    /// <summary>8008c364's outcome (table 800707ac): the task of an occupied slot lives when the slot rides, its Gear stands on
    /// the map (variable word 21 + 3 * slot at least 0x400) or its character has a Gear (record +0xa0 not 0xff); otherwise it
    /// returns 3 and ends.</summary>
    private static bool GearTaskLives(XenoWorld world, int slot)
    {
        if (world.PartyIdentity(slot) == XenoWorld.EmptyPartySlot) return false;
        if (world.PartyRecord(slot) is { Mounted: true }) return true;
        if ((world.Variables.Read(GearWords + slot * 6, false) & 0x3fff) >= 0x400) return true;
        return world.PartyRecord(slot) is { } member && HasGear(world, member);
    }

    /// <summary>The party's trail 8009cec4 (tasks 1..6 share it), from the map's arrival on.</summary>
    public WorldMapPartyTrail? Trail { get; private set; }
    /// <summary>The party is aboard the Yggdrasil the Gears just re-boarded or the arrival put it in (the ship is the mover).</summary>
    public bool Aboard => Gear == null && Ship is { State: not 1 };

    /// <summary>Slots whose Gear task lives (8008c364: a riding slot, a Gear parked on the map, or one left in a field by a
    /// character with a Gear; the others return 3 and their task ends). Their words follow the ship while aboard.</summary>
    private readonly bool[] _gearTask = new bool[3];

    /// <summary>+0x58 of tasks 2, 3 (the members on foot) and 5, 6 (their Gears): the trail records behind the cursor each
    /// stands on. Every map entry sets 0xf / 0x1e and 0xf / 0x1f (8008b3b4, 8008bc38, 8008d438, 8008ddb4); 80075d4c copies a
    /// slot's value from the task it leaves to the task it takes (on foot to Gear and back).</summary>
    private int[]? _walkerSpacing, _gearSpacing;
    private void EnterSpacing(WorldMapControlRules rules) { _walkerSpacing = (int[])rules.WalkerSpacing.Clone(); _gearSpacing = (int[])rules.FollowerSpacing.Clone(); }

    private static bool HasGear(XenoWorld world, CharacterState member) => (uint)member.Gear.Id < (uint)world.Gears.Length;

    /// <summary>Bit n set for an occupied party slot n (8008cd04 / 8008cd8c test the slot's character id against 0xff).</summary>
    private static int Present(XenoWorld world)
    {
        int present = 0;
        for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) present |= 1 << slot;
        return present;
    }

    /// <summary>The parked ship and the cylinder list the Gears test (8009be6c; the ship registers into it while parked).</summary>
    private void ParkShip(XenoWorld world, WorldMapControlRules rules)
    {
        Ship = WorldMapShip.Parked(Package, rules, world.WorldMap);
        if (Ship != null) Ship.Cylinders ??= new WorldMapCylinders();
    }

    /// <summary>An arrival in travel mode 2 (8008c530 task 4, 8008d3f0 / 8008dd6c tasks 5 and 6, 8008e190 task 7): the
    /// leader's Gear and the Gears of the slots whose in-Gear byte is set start in state 1 at the arrival place; the
    /// Yggdrasil, when the travel flags name a form, parks at its saved place.</summary>
    public void BeginGears(XenoWorld world, WorldMapArrivalPlace place)
    {
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        if (world.WorldMap.EntryTravelMode(true) != 2) throw new InvalidOperationException($"Travel flags {world.WorldMap.Flags:x4} do not put the party in its map Gears.");
        if (world.PartyRecord(0) is not { Mounted: true }) throw new InvalidOperationException("Travel mode 2 without the leader in its Gear (task 4 stays idle) is not converted.");
        ParkShip(world, rules); EnterSpacing(rules);
        Ship?.Store(world.WorldMap);   // 8008e458: the init stores its place (on the ground) and heading
        // The set-up registers the object tasks (StartSeaObjects); without any the parked hull keeps a list of its own.
        StartSeaObjects(world);
        if (Ship != null) Ship.Cylinders ??= new WorldMapCylinders();
        // 8008a494: the player task fills the trail at its place; 8008c63c fills it again at the riding leader's.
        Trail = new WorldMapPartyTrail(rules, place.X, place.Z, place.Heading);
        Gear = new WorldMapGear(Package, rules, Ship, Trail, place);
        _partyX = Gear.X; _partyZ = Gear.Z;    // 8008c608..8008c62c: 8009d55c
        for (int slot = 1; slot < 3; slot++)
            Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { Mounted: true } ? new WorldMapGearFollower(rules, Ship, Trail, 4 + slot, place) : null;
        // 8008c4bc..8008c50c: a riding slot's Gear is on the map (variable word 21 + 3 * slot = 0x400); each init then stores
        // its place (8008c69c..8008c6d0, 8008d4d0..8008d504, 8008de4c..8008de80).
        world.Variables.Write(GearWords, 0x400); StoreGear(world, 0, Gear.X, Gear.Z, Gear.Heading); _gearTask[0] = true;
        for (int slot = 1; slot < 3; slot++)
            if (Followers[slot - 1] is { } follower) { world.Variables.Write(GearWords + slot * 6, 0x400); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); _gearTask[slot] = true; }
        // A present slot that walks keeps its Gear parked (8008c364) as on foot.
        for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] == null) _parkedFollowers[slot - 1] = ParkedTask(world, rules, slot) as WorldMapGearFollower;
    }

    /// <summary>An arrival on foot (travel mode 1, the leader not in its Gear): the player task fills the trail at the arrival
    /// place (8008a494..8008a4dc), the Yggdrasil parks (8008e280), and each slot's Gear task starts parked or hidden or not at
    /// all (8008c364, <see cref="ParkedTask"/>).</summary>
    public void BeginFoot(XenoWorld world, WorldMapArrivalPlace place)
    {
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        if (world.WorldMap.EntryTravelMode(false) != 1 || world.PartyRecord(0) is { Mounted: true }) throw new InvalidOperationException($"Travel flags {world.WorldMap.Flags:x4} do not put the party on foot.");
        ParkShip(world, rules); EnterSpacing(rules);
        // The set-up registers the object tasks whatever the party travels in (8007272c); they run through every mode from
        // here on, a Gear drive and a re-board included (nothing stops them: 800977a8 / 800977c4 / 800977e0 have no caller).
        StartSeaObjects(world);
        Trail = new WorldMapPartyTrail(rules, place.X, place.Z, place.Heading);
        _partyX = place.X; _partyZ = place.Z;    // 8008a414..8008a43c: 8009d55c
        _parkedGear = ParkedTask(world, rules, 0) as WorldMapGear;
        for (int slot = 1; slot < 3; slot++) _parkedFollowers[slot - 1] = ParkedTask(world, rules, slot) as WorldMapGearFollower;
    }

    /// <summary>8008c364 for a slot not in its Gear (table 800707ac): no character (id 0xff) ends the task; a Gear on the map
    /// (variable word 21 + 3 * slot, low 14 bits at least 0x400) stands at its saved place (8008c464); a Gear left in a field
    /// is hidden at the origin (8008c408..8008c460) when the character has one (record +0xa0 not 0xff), else the task ends.
    /// The heading is the saved one (+0x1826 + 2 * slot, 8008c568 / 8008d428); the init stores the place back
    /// (8008c69c..8008c6d0).</summary>
    private object? ParkedTask(XenoWorld world, WorldMapControlRules rules, int slot)
    {
        _gearTask[slot] = GearTaskLives(world, slot);
        if (!_gearTask[slot]) return null;
        int field = world.Variables.Read(GearWords + slot * 6, false) & 0x3fff, heading = world.WorldMap.Saved[3 + slot];
        int x = 0, z = 0; bool hidden = field < 0x400;
        if (!hidden) { x = (short)world.Variables.Read(GearWords + 2 + slot * 6, false) << 12; z = (short)world.Variables.Read(GearWords + 4 + slot * 6, false) << 12; }
        StoreGear(world, slot, x, z, heading);
        return slot == 0 ? WorldMapGear.Parked(Package, rules, Ship, Trail!, x, z, heading, hidden) : WorldMapGearFollower.Parked(rules, Ship, Trail!, 4 + slot, x, z, heading, hidden);
    }

    /// <summary>8009c7e8: L2 and R2 held together on the last pad read (80090a18).</summary>
    private bool _toggleHeld;

    /// <summary>80090a18: the request 8009bd34 is L2 and R2 (pad bits 1 and 2) newly held together.</summary>
    private bool Toggle(int held)
    {
        bool both = (held & 3) == 3, request = both && !_toggleHeld; _toggleHeld = both; return request;
    }

    /// <summary>The Gear tasks 4..6 while their slots walk: retail keeps them in their update (phase 1, the parked branch
    /// 8008cca4 / 8008d88c for an in-Gear byte of 0: pose 3, exhaust emitter 0x2c stopped) at their place.</summary>
    private WorldMapGear? _parkedGear;
    private readonly WorldMapGearFollower?[] _parkedFollowers = new WorldMapGearFollower?[2];
    /// <summary>The parked Gears (tasks 4..6) while their slots walk: slot 0's and the party Gears of slots 1 and 2.</summary>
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
        _parkedGear = Gear;
        for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] is { } follower) { _parkedFollowers[slot - 1] = follower; if (_walkerSpacing != null) _walkerSpacing[slot - 1] = follower.Spacing; }
        Gear = null; Followers[0] = Followers[1] = null;
    }

    /// <summary>The on-foot pad read (80090a84, ending in 80090a18) and the loop's toggle (800714c8..80071680): with the body
    /// byte 0, no fade, no shown name or message, no battle due and the party (8009d55c) not on terrain 4, L2+R2 copies the
    /// in-Gear bytes to +0x183c.. and seats every slot whose character has a Gear (character record +0xa0 not 0xff:
    /// 800715dc..80071680). 80075d4c then, for each slot that boarded, sets its variable word 21 + 3 * slot to 0x400 (the
    /// Gear is on the map), shows its Gear task (+0x24 = 0) and moves it to its party member's place (task 4 + slot +0x28 from
    /// task 1 + slot: the leader, and the members on foot who stand on the trail 0xf and 0x1e records behind its cursor,
    /// 8008b644); the Gear keeps its heading. Travel mode 2. Returns whether anyone boarded.</summary>
    public bool FootToggle(XenoWorld world, int held, bool exitShown, int x, int z)
    {
        if (!Toggle(held) || BodyByte != 0 || FadeFrames > 0 || exitShown || Due != 0) return false;
        if (Package.TerrainType(x, z) == 4) return false;
        CopyGearBytes(world);
        var seated = new bool[3]; bool any = false;
        for (int slot = 0; slot < 3; slot++)
            if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member && HasGear(world, member)) seated[slot] = any = true;
        if (!any) return false;
        if (!seated[0]) throw new NotSupportedException("L2+R2 seats a party member while the leader (slot 0) has no Gear: task 4 stays parked in travel mode 2, which is not converted.");
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        var trail = Trail ?? throw new InvalidOperationException("The map boards its Gears before its arrival filled the trail.");
        if (_parkedGear == null) throw new InvalidOperationException("Slot 0 has a Gear but its task ended at the arrival (8008c364).");
        Gear = _parkedGear; _parkedGear = null; Gear.Board(x, z);
        world.PartyRecord(0)!.Mounted = true; world.Variables.Write(GearWords, 0x400);
        for (int slot = 1; slot < 3; slot++)
        {
            Followers[slot - 1] = null;
            if (!seated[slot]) continue;
            var follower = _parkedFollowers[slot - 1] ?? throw new InvalidOperationException($"Slot {slot} has a Gear but its task ended at the arrival (8008c364).");
            _parkedFollowers[slot - 1] = null;
            int spacing = (_walkerSpacing ?? rules.WalkerSpacing)[slot - 1];
            var (fx, fz, _) = trail.Behind(spacing);
            follower.Board(fx, fz, spacing); Followers[slot - 1] = follower; if (_gearSpacing != null) _gearSpacing[slot - 1] = spacing;
            world.PartyRecord(slot)!.Mounted = true; world.Variables.Write(GearWords + slot * 6, 0x400);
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
            // Tasks 4, 5, 6 and then the parked ship (7) in the runner's order (80099e8c).
            if (Effects != null) gear.TrailEmitters ??= GearTrail;
            stepped = gear.Frame(held, pressed, camera, world.WorldMap, out bool confirm, Followers, Present(world));
            if (confirm) Confirmed = 1;
            StoreGear(world, 0, gear.X, gear.Z, gear.Heading);
            for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] is { } follower) { follower.Frame(world.WorldMap); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); }
            // 8009d55c: the party's place follows the leader's Gear while it drives or walks into the ship (8008ceb0).
            if (gear.State is 1 or 0xb) { _partyX = gear.X; _partyZ = gear.Z; }
            if (Ship is { } parked && parked.ParkedFrame(world.WorldMap, world.PartyCount))
            {
                // 8008e7d4..8008eafc: aboard; every present slot sits in its Gear, the timers reset (now the aboard period), the
                // party's place is the ship's and no exit or message is shown.
                for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member) member.Mounted = true;
                Reset(world.WorldMap.Flags);
                _partyX = parked.X; _partyZ = parked.Z;
                Gear = null; Followers[0] = Followers[1] = null;
                happened = WorldMapShipEvent.Boarded;
            }
        }
        else
        {
            var ship = Ship!;
            // 8008ccd4 / 8008d8bc: aboard, each living Gear task (phase 2) copies the ship's place and heading before the ship
            // moves and stores them as its saved place (8008d390, 8008dcf8).
            for (int slot = 0; slot < 3; slot++) if (_gearTask[slot] && world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) StoreGear(world, slot, ship.X, ship.Z, ship.Heading);
            happened = ship.Frame(held, pressed, camera, Surface, world.WorldMap);
            _partyX = ship.X; _partyZ = ship.Z; stepped = ship.Stepped;
            if (happened == WorldMapShipEvent.Disembarked)
            {
                // 8008f918..8008f980: each present slot sits in its Gear; 80075228 resets the timers (now the foot period).
                for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && world.PartyRecord(slot) is { } member) member.Mounted = true;
                Reset(world.WorldMap.Flags);
                ship.Cylinders ??= new WorldMapCylinders();
                Trail ??= new WorldMapPartyTrail(Package.Controls!, ship.X, ship.Z, ship.Heading);
                Gear = new WorldMapGear(Package, Package.Controls!, ship, Trail);
                // 8008f918..8008f980: messages 5:3 and 6:3 go to the Gears of the present slots 1 and 2.
                // The party Gears keep their +0x58 through the ride (message 3 does not set it).
                for (int slot = 1; slot < 3; slot++) Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot ? new WorldMapGearFollower(Package.Controls!, ship, Trail, 4 + slot, _gearSpacing?[slot - 1]) : null;
                for (int slot = 0; slot < 3; slot++) _gearTask[slot] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot;
                _parkedGear = null; _parkedFollowers[0] = _parkedFollowers[1] = null;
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
        if (Gear == null && happened is WorldMapShipEvent.Dismounted or WorldMapShipEvent.Boarded) { Due = 0; return happened; }
        Check(_partyX, _partyZ, world.Variables.Read(0, false), busy, world.NextRandom, ExitGroup);
        Due = 0;
        return happened;
    }
}
