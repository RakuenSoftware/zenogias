// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The map's player-controlled movers: the Yggdrasil under player control (task 7, state 3) and, after the
/// disembark, the leader's Gear (task 4). One owner per map scene beside the encounter timers it feeds.</summary>
public sealed partial class WorldMapEncounters
{
    public WorldMapShip? Ship { get; private set; }
    public WorldMapGear? Gear { get; private set; }
    /// <summary>8007193c..80071970 accepted the ship's Triangle request; the scene serves its native exit record.</summary>
    public bool BridgeRequested { get; private set; }
    /// <summary>Party Gears of slots 1 and 2 (tasks 5 and 6), null for an empty slot.</summary>
    public readonly WorldMapGearFollower?[] Followers = new WorldMapGearFollower?[2];
    /// <summary>The ground shadows the movers register (80074794) for the draw task's 800747dc.</summary>
    public readonly WorldMapShadows Shadows = new();
    /// <summary>8008b274 / 8008bafc: a walker (the player task, a party member) not hidden (+0x24) registers kind 0.</summary>
    private void WalkerShadow(bool hidden, int x, int z) { if (!hidden) Shadows.Register(WorldMapShadows.Walker, x, z); }
    /// <summary>8008d34c..8008d388 / 8008dcac..8008dcec: a Gear task not in phase 2 registers kind 1, unless its slot carries
    /// character 7 (8006f364 + task) outside travel mode 2 (8009be10).</summary>
    private void GearShadow(XenoWorld world, int slot, int phase, int x, int z)
    {
        if (phase != 2 && (TravelMode == 2 || world.PartyIdentity(slot) != 7)) Shadows.Register(WorldMapShadows.Gear, x, z);
    }
    /// <summary>80090670..800906a8: the Yggdrasil registers kind 2 in states 2 (flying), 8 (lifting) and 0x10 (landing).</summary>
    private void ShipShadow(WorldMapShip ship) { if (ship.Ran && ship.State is 2 or 8 or 0x10) Shadows.Register(WorldMapShadows.Ship, ship.X, ship.Z); }
    /// <summary>The party members of slots 1 and 2 (tasks 2 and 3, <see cref="WorldMapPartyMember"/>), null for an empty slot.</summary>
    public readonly WorldMapPartyMember?[] Members = new WorldMapPartyMember?[2];
    /// <summary>8009be10 as the map's tasks and 80075d4c last wrote it.</summary>
    public int TravelMode { get; private set; }
    /// <summary>The party went aboard a hull that does not drive (a type without a branch in 8008e834..8008e864, the hull
    /// parked in phase 1): retail leaves no mover under the pad.</summary>
    public bool Stranded { get; private set; }
    /// <summary>The places of the Gear tasks 5 and 6 aboard (phase 2: the ship's of the frame before), which a member riding its
    /// Gear copies.</summary>
    private readonly (int X, int Z, int Heading)?[] _aboardGear = new (int, int, int)?[2];

    /// <summary>+0x22b1 + slot: the roster record's in-Gear byte, or for a slot with no roster record (empty, or the field
    /// guest's) <see cref="WorldMapTravelState.VacantInGear"/>.</summary>
    public static bool InGear(XenoWorld world, int slot) =>
        world.PartyRecord(slot) is { } member ? member.Mounted : world.WorldMap.VacantInGear[slot] != 0;
    private static void SetInGear(XenoWorld world, int slot, bool value)
    {
        if (world.PartyRecord(slot) is { } member) member.Mounted = value;
        else world.WorldMap.VacantInGear[slot] = (ushort)(value ? 1 : 0);
    }
    /// <summary>Bit n set when party slot n's in-Gear byte is set.</summary>
    private static int Riding(XenoWorld world) { int mask = 0; for (int slot = 0; slot < 3; slot++) if (InGear(world, slot)) mask |= 1 << slot; return mask; }

    /// <summary>The Gear task of slot 1 or 2 (5 / 6) whether it rides or stands parked.</summary>
    public WorldMapGearFollower? GearTask(int slot) => Followers[slot - 1] ?? _parkedFollowers[slot - 1];
    private WorldMapGearFollower?[] GearTasks => [GearTask(1), GearTask(2)];

    /// <summary>The emitters of the party tasks go through the one trail routine (8008c1dc, <see cref="WorldMapEffects.TerrainTrail"/>)
    /// at the task's ground height (80093978), and the vanish's start (80089160).</summary>
    private void BindTaskEmitters(XenoWorld world)
    {
        BindParty(world);
        if (Effects == null) return;
        void Trail(int group, bool moving, int x, int y, int z, int heading) => Emit(group, moving, x, Package.GroundHeight(x, z), z, heading);
        void Burst(int group, int x, int y, int z) => Effects!.StartGroup(group, ((short)x, (short)y, (short)z, 0), null);
        foreach (var member in Members) if (member != null) member.Emitters ??= Trail;
        for (int slot = 1; slot < 3; slot++)
            if (GearTask(slot) is { } task) { task.Emitters ??= Trail; task.Burst ??= Burst; task.Ground ??= Package.GroundHeight; }
        foreach (var gear in new[] { Gear, _parkedGear }) if (gear != null) { gear.TrailEmitters ??= GearTrail; gear.Burst ??= Burst; }
        if (Leader is { } leader) leader.Emitters ??= FootTrail;
    }

    /// <summary>Tasks 2 and 3 at the map's arrival (8008b2bc / 8008bb40).</summary>
    private void StartMembers(XenoWorld world, WorldMapControlRules rules, WorldMapPartyTrail trail, int travelMode, WorldMapArrivalPlace place)
    {
        for (int slot = 1; slot < 3; slot++)
        {
            var member = Members[slot - 1] = WorldMapPartyMember.Start(Package, rules, trail, slot, world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot, InGear(world, slot), travelMode, world.WorldMap.Saved, place, out bool seat);
            if (seat) SetInGear(world, slot, true);
            if (member == null) continue;
            int at = slot;
            member.SavedGear = () => ((short)world.Variables.Read(GearWords + 2 + at * 6, false) << 12, (short)world.Variables.Read(GearWords + 4 + at * 6, false) << 12, world.WorldMap.Saved[3 + at]);
            member.LeaveGear = () => SetInGear(world, at, false);
            member.Leader = Leader;
        }
        TravelMode = travelMode;
    }
    /// <summary>The exit group the active mover tests (8008cc48 Gear: 1, 8008f16c ship: 2, 8008ecf4 the flying hull: 2), 0 on
    /// foot, -1 while a scripted part (descent, walk-out) owns the party.</summary>
    public int ExitGroup => Gear is { State: 1 } ? 1 : Gear != null ? -1 : Ship is { State: 2 or 3 or 4 } ? 2 : Ship is null or { State: 1 } ? 0 : -1;
    /// <summary>The record of the exit group the mover stands in (800ad7d8), or -1.</summary>
    public int ShownRecord => Gear is { State: 1 } gear ? gear.Record : Gear == null && Ship is { State: 2 or 3 or 4 } ship ? ship.Record : -1;
    /// <summary>1 on the frame circle asks to enter the shown exit (8008c9b4 / 8008faac hand it to the exit prompt).</summary>
    public int Confirmed { get; private set; }
    /// <summary>1 once the party sits in its Gears on the map (8008f918..8008f980).</summary>
    public int Mounted => Gear != null ? 1 : 0;

    /// <summary>8008e2b0: an aboard arrival in mode 1 starts the ship in state 3 at the arrival place and the party heading
    /// 8009c584 (8008e2e4), both from the one arrival routine (<see cref="WorldMapArrivalRoutine"/>: the entry point with
    /// +0x231c, or with travel flag 0x2000 the saved Yggdrasil place and +0x1832).</summary>
    /// <para>Arrival mode 2 (<paramref name="arrivalMode"/>) starts the hull's surfacing (8008e474 -> state 0x24) in place of the
    /// init's state; every other step of the init is the same.</para>
    public void BeginShip(XenoWorld world, WorldMapArrivalPlace place, int arrivalMode = 1)
    {
        var travel = world.WorldMap; var rules = Package.Controls ?? throw new InvalidOperationException("The installed map predates the converted Yggdrasil control.");
        if (!travel.Aboard) throw new InvalidOperationException("A mode-1 Yggdrasil arrival needs the party aboard (travel flag 0x4000).");
        int x = place.X >> 12, z = place.Z >> 12, heading = place.Heading & 0xffff;
        // 8008e358: travel mode 7 flies (phase 2) from the arrival place at the arrival's height 8009c5b0.
        Ship = travel.TravelMode(false) == 7
            ? WorldMapShip.Flying(Package, rules, travel.YggdrasilType, x << 12, place.Y ?? throw new InvalidOperationException("A travel-mode-7 arrival reads the arrival place's y (8008e388, 8009c5b0), which the arrival left unset."), z << 12, heading, world.PartyCount)
            : new WorldMapShip(Package, rules, travel.TravelMode(false), travel.YggdrasilType, x << 12, z << 12, heading, world.PartyCount);
        Ship.Camera = Camera;
        // 1f8000aa as the module before the map left it: no map routine writes it before the ship's first frame.
        Ship.EnterScratch(world.ScratchPlaceY);
        if (arrivalMode == 2) Ship.Surface();
        else if (arrivalMode != 1) throw new InvalidOperationException($"Arrival mode {arrivalMode} hands the map to a scripted Yggdrasil (BeginDeparture), not to the player's ship.");
        // 8008e300 / 8008e3a0: the init writes its place (with its height) to 8009d55c.
        _partyX = Ship.X; _partyZ = Ship.Z; _partyY = Ship.Y;
        // 8008e458..8008e470: the init stores the place (8008e034) and the heading as the saved ones before the first frame
        // turns from them.
        Ship.Store(travel); EnterSpacing(rules);
        // 8008e5d8: travel modes 4 and 5 hide landmark instances 1..3 (6 and 7 show them, 8008e5f4).
        Ship.PartsHidden = travel.TravelMode(false) is 4 or 5;
        // 8008a490: the player task's init seats slot 0 (8008a46c..8008a490 for modes 4..7); tasks 2 and 3 wait hidden in
        // phase 3 (8008b448) and seat their slots (8008b460).
        if (world.PartyIdentity(0) != XenoWorld.EmptyPartySlot) SetInGear(world, 0, true);
        Trail = new WorldMapPartyTrail(rules, place.X, place.Z, place.Heading);
        StartMembers(world, rules, Trail, travel.TravelMode(false), place);
        // 8008c364 / 8008c690: the Gear tasks start aboard (phase 2, hidden); a riding slot's Gear is on the map (8008c4bc).
        _aboardGearY = Package.GroundHeight(place.X, place.Z);   // 8008c364 riding: task 4's +0x2c the ground at 8009c5ac
        _aboardGearPose[0] = _aboardGearPose[1] = 0;              // 8008c28c: animation 0 riding
        for (int slot = 0; slot < 3; slot++)
        {
            _gearTask[slot] = GearTaskLives(world, slot);
            if (_gearTask[slot] && InGear(world, slot)) world.Variables.Write(GearWords + slot * 6, 0x400);
        }
        StartSeaObjects(world);
    }

    /// <summary>8008c364 (table 800707ac), the Gear task's placement at its init and at its battle-return resume, by the slot's
    /// character (id 0xff: none), its Gear's field word (variable word 21 + 3 * slot, low 14 bits; 0x400 the map) and its
    /// in-Gear byte: no character ends the task (3) hidden at the origin (8008c400 -> 8008c44c); a character whose record's
    /// Gear byte is 0xff and whose Gear is off the map ends it the same way; one whose Gear is off the map is hidden at the
    /// origin with its sprite (8008c408..8008c460); a Gear on the map stands at its saved words on the ground (8008c464); a
    /// riding slot stands at 8009c5ac (<paramref name="x"/>, <paramref name="z"/>) and its word becomes 0x400 (8008c4bc).
    /// The sprite (8008c28c) takes animation 0 riding, 3 otherwise.</summary>
    private readonly record struct GearPlacement(bool Lives, bool Hidden, int X, int Z, bool Rides);
    private GearPlacement PlaceGearTask(XenoWorld world, int slot, int x, int z)
    {
        bool present = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot, rides = InGear(world, slot);
        int field = world.Variables.Read(GearWords + slot * 6, false) & 0x3fff;
        if (!present) return new(false, true, 0, 0, false);
        if (rides) { world.Variables.Write(GearWords + slot * 6, 0x400); return new(true, false, x, z, true); }
        if (field >= 0x400) return new(true, false, (short)world.Variables.Read(GearWords + 2 + slot * 6, false) << 12, (short)world.Variables.Read(GearWords + 4 + slot * 6, false) << 12, false);
        return new(CharacterGearByte(world, world.PartyIdentity(slot)) != 0xff, true, 0, 0, false);
    }

    /// <summary>The character record's Gear byte (8006d940 + id * 0xa4 = campaign +0x30c + id * 0xa4, read by 800715dc and
    /// 8008c408): the campaign's byte there, through its save record (<see cref="XenoWorld.CampaignByte"/>). For the
    /// field guest (id 11) that offset (+0xa18) lies past the eleven character records: byte +0xa0 of Gear record 0, which no
    /// typed field holds and the campaign's carried record keeps. An empty slot's id 0xff
    /// reads a byte of the map program (<see cref="WorldMapProgram.VacantSlotSeated"/>).</summary>
    public int CharacterGearByte(XenoWorld world, int identity) =>
        identity == XenoWorld.EmptyPartySlot ? (Package.Program.VacantSlotSeated ? 0 : 0xff) : world.CampaignByte(XenoWorld.CharacterRecords + 0xa0 + identity * XenoWorld.CharacterRecordSize);

    /// <summary>Whether 8008c364 keeps slot's task at the arrival.</summary>
    private bool GearTaskLives(XenoWorld world, int slot) => PlaceGearTask(world, slot, 0, 0).Lives;

    /// <summary>The party's trail 8009cec4 (tasks 1..6 share it), from the map's arrival on.</summary>
    public WorldMapPartyTrail? Trail { get; private set; }
    /// <summary>The player task (task 1) once party slot 0 walks: from an on-foot arrival, or from the first L2+R2 that leaves
    /// the Gears (80075d4c).</summary>
    public WorldMapLeader? Leader { get; private set; }
    /// <summary>8009be6c, the one cylinder list: the parked hull's (shared with the object tasks), the objects', or one of the
    /// leader's own when the map has neither.</summary>
    private WorldMapCylinders FootCylinders => Ship?.Cylinders ?? SeaObjects?.Cylinders ?? (_footCylinders ??= new WorldMapCylinders());
    private WorldMapCylinders? _footCylinders;

    /// <summary>What the player task's re-board phases reach: the members, the Gear tasks (revived when their init ended them),
    /// present and riding slots, the hull.</summary>
    private WorldMapLeader.Party LeaderParty(XenoWorld world) => LeaderLinks(world, new(Members, slot => GearTask(slot) ?? Revive(world, slot), () => _parkedGear ??= Revive(world), Present(world), Riding(world), Ship));

    /// <summary>80097770 to a Gear task whose init ended it (8008c364 returned 3): status 1 with the message, no sprite, the place
    /// 0 and the saved heading (<see cref="WorldMapGearFollower.Revived"/>); its updates store its words from then on.</summary>
    private WorldMapGearFollower Revive(XenoWorld world, int slot)
    {
        if (_gearTask[slot]) throw new InvalidOperationException($"Gear task {4 + slot} lives; only an ended task is revived.");
        var rules = Package.Controls!; _gearTask[slot] = true;
        var task = _parkedFollowers[slot - 1] = WorldMapGearFollower.Revived(rules, Ship, Trail!, 4 + slot, world.WorldMap.Saved[3 + slot]);
        BindTaskEmitters(world);
        return task;
    }
    private WorldMapGear Revive(XenoWorld world)
    {
        if (_gearTask[0]) throw new InvalidOperationException("Gear task 4 lives; only an ended task is revived.");
        _gearTask[0] = true;
        var task = WorldMapGear.Revived(Package, Package.Controls!, Ship, Trail!, world.WorldMap.Saved[3]);
        _parkedGear = task; BindTaskEmitters(world);
        return task;
    }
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
        if (Ship != null) Ship.Camera = Camera;
        if (Ship != null) Ship.Cylinders ??= new WorldMapCylinders();
    }

    /// <summary>An arrival in travel mode 2 (8008c530 task 4, 8008d3f0 / 8008dd6c tasks 5 and 6, 8008e190 task 7): the
    /// leader's Gear and the Gears of the slots whose in-Gear byte is set start in state 1 at the arrival place; the
    /// Yggdrasil, when the travel flags name a form, parks at its saved place.</summary>
    public void BeginGears(XenoWorld world, WorldMapArrivalPlace place)
    {
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        if (world.WorldMap.EntryTravelMode(true) != 2) throw new InvalidOperationException($"Travel flags {world.WorldMap.Flags:x4} do not put the party in its map Gears.");
        if (world.PartyRecord(0) is not { Mounted: true }) throw new InvalidOperationException("Travel mode 2 with the leader on foot starts with BeginFoot.");
        ParkShip(world, rules); EnterSpacing(rules);
        Ship?.Store(world.WorldMap);   // 8008e458: the init stores its place (on the ground) and heading
        // The set-up registers the object tasks (StartSeaObjects); without any the parked hull keeps a list of its own.
        StartSeaObjects(world);
        if (Ship != null) Ship.Cylinders ??= new WorldMapCylinders();
        // 8008a494: the player task fills the trail at its place; 8008c63c fills it again at the riding leader's.
        Trail = new WorldMapPartyTrail(rules, place.X, place.Z, place.Heading);
        Gear = new WorldMapGear(Package, rules, Ship, Trail, place);
        _partyX = Gear.X; _partyZ = Gear.Z; _partyY = Gear.Y;    // 8008c608..8008c62c: 8009d55c
        for (int slot = 1; slot < 3; slot++)
            Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && InGear(world, slot) ? new WorldMapGearFollower(rules, Ship, Trail, 4 + slot, place) : null;
        // 8008c4bc..8008c50c: a riding slot's Gear is on the map (variable word 21 + 3 * slot = 0x400); each init then stores
        // its place (8008c69c..8008c6d0, 8008d4d0..8008d504, 8008de4c..8008de80).
        world.Variables.Write(GearWords, 0x400); StoreGear(world, 0, Gear.X, Gear.Z, Gear.Heading); _gearTask[0] = true;
        for (int slot = 1; slot < 3; slot++)
            if (Followers[slot - 1] is { } follower) { world.Variables.Write(GearWords + slot * 6, 0x400); StoreGear(world, slot, follower.X, follower.Z, follower.Heading); _gearTask[slot] = true; }
        // A present slot that walks keeps its Gear parked (8008c364) as on foot.
        for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] == null) _parkedFollowers[slot - 1] = ParkedTask(world, rules, slot) as WorldMapGearFollower;
        for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] is { } riding) riding.Direction = world.WorldMap.Saved[3 + slot];   // 8008d458
        StartMembers(world, rules, Trail, 2, place);
    }

    /// <summary>An arrival on foot (travel mode 1, the leader not in its Gear): the player task fills the trail at the arrival
    /// place (8008a494..8008a4dc), the Yggdrasil parks (8008e280), and each slot's Gear task starts parked or hidden or not at
    /// all (8008c364, <see cref="ParkedTask"/>).</summary>
    public void BeginFoot(XenoWorld world, WorldMapArrivalPlace place)
    {
        var rules = Package.Controls ?? throw new InvalidOperationException("The installed map has no map Gear rules.");
        int mode = world.WorldMap.EntryTravelMode(Riding(world) != 0);
        if (mode is not (1 or 2) || InGear(world, 0)) throw new InvalidOperationException($"Travel flags {world.WorldMap.Flags:x4} do not put the leader on foot.");
        ParkShip(world, rules); EnterSpacing(rules);
        // The set-up registers the object tasks whatever the party travels in (8007272c); they run through every mode from
        // here on, a Gear drive and a re-board included (nothing stops them: 800977a8 / 800977c4 / 800977e0 have no caller).
        StartSeaObjects(world);
        Trail = new WorldMapPartyTrail(rules, place.X, place.Z, place.Heading);
        _partyX = place.X; _partyZ = place.Z; _partyY = null;    // 8008a414..8008a43c: 8009d55c
        // 8008a3e0..8008a410: the player task at the arrival place with the party heading 8009c584.
        Leader = new WorldMapLeader(Package, rules, Trail, place.X, place.Z, place.Heading);
        _parkedGear = ParkedTask(world, rules, 0) as WorldMapGear;
        // 8008d45c..8008d4b4: a riding slot's Gear starts at the arrival place (travel mode 2 with the leader on foot); a walking
        // slot's stands parked (8008c364).
        for (int slot = 1; slot < 3; slot++)
        {
            if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && InGear(world, slot))
            {
                _gearTask[slot] = true;
                Followers[slot - 1] = new WorldMapGearFollower(rules, Ship, Trail, 4 + slot, place) { Direction = world.WorldMap.Saved[3 + slot] };
                world.Variables.Write(GearWords + slot * 6, 0x400); StoreGear(world, slot, place.X, place.Z, place.Heading);
            }
            else _parkedFollowers[slot - 1] = ParkedTask(world, rules, slot) as WorldMapGearFollower;
        }
        StartMembers(world, rules, Trail, mode, place);
    }

    /// <summary>8008c364 for a slot not in its Gear (table 800707ac): no character (id 0xff) ends the task; a Gear on the map
    /// (variable word 21 + 3 * slot, low 14 bits at least 0x400) stands at its saved place (8008c464); a Gear left in a field
    /// is hidden at the origin (8008c408..8008c460) when the character has one (record +0xa0 not 0xff), else the task ends.
    /// The heading is the saved one (+0x1826 + 2 * slot, 8008c568 / 8008d428); the init stores the place back
    /// (8008c69c..8008c6d0).</summary>
    private object? ParkedTask(XenoWorld world, WorldMapControlRules rules, int slot)
    {
        var placed = PlaceGearTask(world, slot, 0, 0); _gearTask[slot] = placed.Lives;
        int heading = world.WorldMap.Saved[3 + slot];
        // 8008c69c..8008c6d0 (8008d4d0, 8008de4c): the init stores the place 8008c364 left, the ended task's origin too.
        StoreGear(world, slot, placed.X, placed.Z, heading);
        if (!placed.Lives) return null;
        return slot == 0 ? WorldMapGear.Parked(Package, rules, Ship, Trail!, placed.X, placed.Z, heading, placed.Hidden) : WorldMapGearFollower.Parked(rules, Ship, Trail!, 4 + slot, placed.X, placed.Z, heading, placed.Hidden);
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

    /// <summary>80071594..800715b8 (and 800758fc..80075918 as the map menu opens): the in-Gear bytes +0x22b1..+0x22b3 are
    /// copied to +0x183c..+0x1840 before the toggle (or the menu) changes them (80075d4c compares the two to find who boarded
    /// or left).</summary>
    public static void CopyGearBytes(XenoWorld world)
    {
        for (int slot = 0; slot < 3; slot++) world.WorldMap.GearCopy[slot] = (ushort)(InGear(world, slot) ? 1 : 0);
    }

    /// <summary>80071594..800715d8 with party slot 0 in its Gear: every slot leaves its Gear (+0x22b1.. cleared), then
    /// <see cref="Regroup"/> (80075d4c). The Gear tasks stay where they are, parked (their saved place, variable words 21..29,
    /// keeps them).</summary>
    private void Dismount(XenoWorld world)
    {
        CopyGearBytes(world);
        // 800715cc..800715d8: all three bytes cleared, an empty slot's as well.
        for (int slot = 0; slot < 3; slot++) SetInGear(world, slot, false);
        Regroup(world);
    }

    /// <summary>The on-foot pad read (80090a84, ending in 80090a18) and the loop's toggle (800714c8..80071680): with the body
    /// byte 0, no fade, no shown name or message, no battle due and the party (8009d55c) not on terrain 4, L2+R2 copies the
    /// in-Gear bytes to +0x183c.. and seats every slot whose character has a Gear (character record +0xa0 not 0xff:
    /// 800715dc..80071680), then <see cref="Regroup"/> (80075d4c). Returns whether anyone was seated.</summary>
    public bool FootToggle(XenoWorld world, int held, bool exitShown, int x, int z)
    {
        if (!Toggle(held) || world.GearBodyByte != 0 || FadeFrames > 0 || exitShown || Due != 0) return false;
        if (Package.TerrainType(x, z) == 4) return false;
        CopyGearBytes(world);
        // 800715dc..80071680: a slot is seated when its character's record +0 (8006d940 + id * 0xa4) is not 0xff; an empty slot
        // reads id 0xff's "record" inside the map program.
        bool any = false;
        for (int slot = 0; slot < 3; slot++)
            if (CharacterGearByte(world, world.PartyIdentity(slot)) != 0xff) { SetInGear(world, slot, true); any = true; }
        Regroup(world);
        return any;
    }

    /// <summary>80075d4c, after every change of the in-Gear bytes on the map (the L2+R2 toggle 80071684, the map menu's return
    /// 80075d2c, the battle return 8007242c): each slot whose byte +0x22b1 + slot differs from its copy +0x183c + 2 * slot is
    /// regrouped on its own.
    /// <list type="bullet">
    /// <item>0 -> 1 (boarded): variable word 21 + 3 * slot = 0x400 (the Gear is on the map), the Gear task (4 + slot) shown
    /// (+0x24 = 0) at the member task's (1 + slot) place +0x28..+0x30 with its +0x58; the Gear keeps its heading
    /// (80075db4..80075dd8).</item>
    /// <item>1 -> 0 (left): the member task stands at the Gear task's place with the Gear task's +0x58 (80075d90..80075db0).</item>
    /// </list>
    /// Then travel mode 8009be10 = 2 when a present slot (id not 0xff) rides, else 1, unless the party is aboard (travel flag
    /// 0x4000, 80075df4..80075e70). Every task reads its slot's byte in its own update from then on, so a party can walk and
    /// ride at once (the leader on foot with a member in its Gear, or the leader's Gear with a member walking).</summary>
    public void Regroup(XenoWorld world)
    {
        for (int slot = 0; slot < 3; slot++)
        {
            bool now = InGear(world, slot), was = world.WorldMap.GearCopy[slot] != 0;
            if (now == was) continue;
            if (now) BoardSlot(world, slot); else LeaveSlot(world, slot);
        }
        // 80075df4..80075e70: travel mode 2 when a present slot rides, else 1 (kept while aboard).
        if (!world.WorldMap.Aboard)
        {
            bool rides = false; for (int slot = 0; slot < 3; slot++) rides |= world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot && InGear(world, slot);
            TravelMode = rides ? 2 : 1;
        }
    }

    /// <summary>80075db4..80075dd8 for one slot.</summary>
    private void BoardSlot(XenoWorld world, int slot)
    {
        world.Variables.Write(GearWords + slot * 6, 0x400);
        // An empty slot's tasks ended at their inits (8008b2bc, 8008c364): only the word is written.
        if (world.PartyIdentity(slot) == XenoWorld.EmptyPartySlot) return;
        if (slot == 0)
        {
            var leader = Leader ?? throw new InvalidOperationException("Slot 0 boards its Gear with no player task (task 1) on the map.");
            Gear = _parkedGear ?? throw new InvalidOperationException("Slot 0 boards a Gear whose task ended at the arrival (8008c364).");
            _parkedGear = null; Gear.Board(leader.X, leader.Y, leader.Z);
            _partyX = leader.X; _partyZ = leader.Z; _partyY = null;
            return;
        }
        var follower = _parkedFollowers[slot - 1] ?? throw new InvalidOperationException($"Slot {slot} boards a Gear whose task ended at the arrival (8008c364).");
        var member = Members[slot - 1] ?? throw new InvalidOperationException($"Party slot {slot} has no member task.");
        _parkedFollowers[slot - 1] = null;
        follower.Board(member.X, member.Z, member.Spacing); Followers[slot - 1] = follower;
        if (_gearSpacing != null) _gearSpacing[slot - 1] = member.Spacing;
    }

    /// <summary>80075d90..80075db0 for one slot: task 1 + slot at task 4 + slot's place (task 1 with the heading it copied while
    /// it rode, 8008ab6c), the Gear task parked where it stands.</summary>
    private void LeaveSlot(XenoWorld world, int slot)
    {
        if (slot == 0)
        {
            // Riding while aboard there is no leader's Gear to leave (the menu does not open aboard, 800718d8..800718e4).
            var gear = Gear ?? throw new InvalidOperationException("Slot 0 leaves its Gear with no riding Gear task (task 4).");
            _partyX = gear.X; _partyZ = gear.Z; _partyY = null;
            _parkedGear = gear; Gear = null;
            if (Leader is { } leader) leader.Leave(gear.X, gear.Y, gear.Z, gear.Heading);
            else { Leader = new WorldMapLeader(Package, Package.Controls!, Trail!, gear.X, gear.Z, gear.Heading, hidden: true); Leader.Leave(gear.X, gear.Y, gear.Z, gear.Heading); }
            foreach (var member in Members) if (member != null) member.Leader = Leader;
            BindTaskEmitters(world);
            return;
        }
        // An empty slot (the vacant byte L2+R2 set and clears) has no tasks to move.
        if (Followers[slot - 1] is not { } follower) return;
        _parkedFollowers[slot - 1] = follower; Followers[slot - 1] = null;
        if (_walkerSpacing != null) _walkerSpacing[slot - 1] = follower.Spacing;
        Members[slot - 1]?.Leave(follower.X, follower.Z, follower.Spacing);
    }

    /// <summary>80072910..80072938, the playable set-up: the body byte 80059179 (<see cref="XenoWorld.GearBodyByte"/>) is cleared,
    /// then set to 1 in the configuration whose index is <see cref="WorldMapProgram.GearGateConfiguration"/> (emitter 0xe
    /// starts there); the frame loop serves L2+R2 only while it is 0 (800714c8). The map menu changes it only while the menu
    /// is open (<see cref="MenuBodyByte"/>).</summary>
    public void SetUpBodyByte(XenoWorld world) => world.GearBodyByte = Package.Configuration == Package.Program.GearGateConfiguration ? 1 : 0;

    /// <summary>800758c0's body byte (80075920..80075954): the byte is kept (8009d14c) and becomes 1 when the party's place
    /// 8009d55c lies on terrain 4 (80093f18); the menu's return restores the kept value (80075d28). Returns the kept value.</summary>
    public int MenuBodyByte(XenoWorld world) => MenuBodyByte(Package, world, _partyX, _partyZ);
    /// <summary>The same at a given party place (tests/validate_worldmap_menu.py runs 800758c0..80075958).</summary>
    public static int MenuBodyByte(WorldMapPackage package, XenoWorld world, int x, int z)
    {
        int kept = world.GearBodyByte;
        if (package.TerrainType(x, z) == 4) world.GearBodyByte = 1;
        return kept;
    }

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

    /// <summary>The tasks after the player task while it walks (runner order 80097800): the members (tasks 2, 3), the Gear
    /// tasks (4..6: parked, riding the trail while their slots ride, or vanishing into the hull), and the parked Yggdrasil's
    /// update (task 7, 8008eb30: 0x1000 above the ground, its cylinder registered; message 4 counts the riders of the on-foot
    /// re-board and the last one boards, 8008e7d4..8008eafc).</summary>
    private void FootTasks(XenoWorld world)
    {
        if (Trail == null || Gear != null) return;
        Package.Program.ExpectPartyMembers();
        PartyTasks(world, null);
        bool board = Ship is { } parkedShip && parkedShip.ParkedFrame(world.WorldMap, world.PartyCount);
        if (Ship != null) { ShipMessages(Ship); ShipShadow(Ship); }
        if (board && Ship is { } parked) Board(world, parked);
        else PartyHandover(world);
    }

    /// <summary>8008e7d4..8008eafc, the last rider reported aboard: every present slot sits in its Gear (8008ea9c..8008ead8:
    /// slot 0's byte, and slots 1 and 2 when present), the timers reset (now the aboard period), the party's place is the
    /// ship's and no exit or message is shown.</summary>
    private void Board(XenoWorld world, WorldMapShip parked)
    {
        for (int slot = 0; slot < 3; slot++) if (slot == 0 || world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) SetInGear(world, slot, true);
        Reset(world.WorldMap.Flags);
        _partyX = parked.X; _partyZ = parked.Z; _partyY = parked.Y;   // 8008e7e0: the hull's place
        for (int slot = 1; slot < 3; slot++) _aboardGear[slot - 1] = GearTask(slot) is { } task ? (task.X, task.Z, task.Heading) : null;
        if ((Gear ?? _parkedGear) is { } walkedIn) _aboardGearY = walkedIn.Y;   // aboard (8008ccd4) +0x2c is not copied
        for (int slot = 1; slot < 3; slot++) _aboardGearPose[slot - 1] = GearTask(slot)?.Pose ?? 0;   // nor the animation (8008d8bc)
        Gear = null; Followers[0] = Followers[1] = null; _parkedFollowers[0] = _parkedFollowers[1] = null; _parkedGear = null;
        if (parked.TravelMode != 0) TravelMode = parked.TravelMode;
        // A type without a branch leaves the hull parked with nobody under the pad (8008e864 -> 8008ea9c).
        Stranded = parked.State is 0 or 1;
    }

    private bool _resume;
    /// <summary>The return from a battle (8007565c restores the task list; the set-up's branch 80072784..8007280c registers
    /// each fixed slot's resume routine): the next map frame runs those instead of the updates. Before it the set-up placed the
    /// landmark instances again (8007244c: 80084580 clears +0), so the hull's instances 1..3 are shown until a resume hides them;
    /// slot 8's instances have their placement matrices until its next update (<see cref="WorldMapShipParts.Turned"/>).</summary>
    public void ResumeTasks() { _resume = true; _partsResume = true; if (Ship != null) Ship.PartsHidden = false; ShipParts?.Placed(); }
    private bool _partsResume;

    /// <summary>The resume frame: each fixed party slot runs its resume routine instead of its update: the player task 8008a52c
    /// and the members 8008b498 / 8008bd1c make their sprites again at animation 0; the Gear tasks 8008c6ec / 8008d520 /
    /// 8008de9c run their placement 8008c364 again (<see cref="PlaceGearTask"/>, 8009c5ac being the party's place 8009d55c that
    /// 8007565c restored) and are hidden in travel modes 4..7 (8008c720..8008c740); the ship 8008e4f4 (<see cref="WorldMapShip.Resume"/>).
    /// The routine's result is the task's status: a placement that ends the task ends it.</summary>
    private bool ResumeFrame(XenoWorld world)
    {
        if (!_resume) return false;
        _resume = false;
        Leader?.Resume();
        foreach (var member in Members) member?.Resume();
        for (int slot = 0; slot < 3; slot++)
        {
            if (!_gearTask[slot]) continue;
            var placed = PlaceGearTask(world, slot, _partyX, _partyZ);
            bool hidden = placed.Hidden || TravelMode is >= 4 and < 8;
            int pose = placed.Rides ? 0 : 3;
            if (!placed.Lives)
            {
                _gearTask[slot] = false;
                if (slot == 0) { if (Gear != null) throw new InvalidOperationException("The riding leader's Gear task ended at its resume."); _parkedGear = null; }
                else if (Followers[slot - 1] != null) throw new InvalidOperationException($"The riding Gear task {4 + slot} ended at its resume.");
                else _parkedFollowers[slot - 1] = null;
                continue;
            }
            if (slot == 0 && Gear == null && _parkedGear == null && placed.Rides) _aboardGearY = Package.GroundHeight(placed.X, placed.Z);
            if (slot > 0 && Gear == null && placed.Rides) _aboardGearPose[slot - 1] = 0;
            if (slot == 0) (Gear ?? _parkedGear)?.Resume(placed.X, placed.Z, hidden, pose, placed.Hidden);
            else GearTask(slot)?.Resume(placed.X, placed.Z, hidden, pose);
        }
        Ship?.Resume(TravelMode);
        return true;
    }

    /// <summary>Tasks 2 and 3, then 4 (the leader's Gear, run by <paramref name="leader"/> when it rides) and 5, 6, in the
    /// runner's order; each living Gear task stores its place (8008d390, 8008dcf8).</summary>
    private void PartyTasks(XenoWorld world, Action<int>? leader)
    {
        BindTaskEmitters(world);
        int riding = Riding(world);
        for (int slot = 1; slot < 3; slot++)
            if (Members[slot - 1] is { } member)
            {
                member.Frame(InGear(world, slot), GearTask(slot) is { } task ? (task.X, task.Z, task.Heading) : null, Ship);
                WalkerShadow(member.Hidden, member.X, member.Z);
            }
        if (leader != null) { leader(riding); if (Gear is { } riddenGear) GearShadow(world, 0, riddenGear.State, riddenGear.X, riddenGear.Z); }
        else if (_parkedGear is { } parked) { parked.Frame(0, 0, 0, world.WorldMap, out _, riding: riding); StoreGear(world, 0, parked.X, parked.Z, parked.Heading); GearShadow(world, 0, parked.State, parked.X, parked.Z); }
        for (int slot = 1; slot < 3; slot++)
            if (GearTask(slot) is { } task) { task.Frame(world.WorldMap, InGear(world, slot), world.PartyIdentity(slot)); StoreGear(world, slot, task.X, task.Z, task.Heading); GearShadow(world, slot, task.State, task.X, task.Z); }
    }

    /// <summary>80097770 from the Yggdrasil task to the hull's turning parts (slot 8), the camera tasks (slots 9 and 10) and the
    /// screen centre (slot 11, <see cref="WorldMapScreenOffset"/>), which read them in this frame's later pass.</summary>
    private void ShipMessages(WorldMapShip ship)
    {
        if (Camera is not { } camera) return;
        foreach (var (slot, message) in ship.Messages)
            if (slot == 9) camera.MessageWorld(message); else if (slot == 10) camera.MessageCamera(message); else if (slot == 8) ShipParts?.Send(message);
            else if (slot == 11) ScreenOffset?.Send(message);
    }

    /// <summary>One map frame of the controlled mover, then the map loop's encounter check over its exit group.
    /// Returns what the ship asked for (exit, dock, bridge); a Gear's circle in an exit sets Confirmed.</summary>
    public WorldMapShipEvent AdvanceControl(XenoWorld world, int held, int pressed, int camera, bool busy)
    {
        if (Ship == null && Gear == null) throw new InvalidOperationException("No Yggdrasil or map Gear is under player control.");
        Confirmed = 0;
        if (BridgeRequested || Formation >= 0) return WorldMapShipEvent.None;
        if (!_entered) { Reset(world.WorldMap.Flags); Enter(); _entered = true; }
        if (FadeFrames > 0) FadeFrames--;
        bool stepped = false; var happened = WorldMapShipEvent.None;
        if (ResumeFrame(world)) { Due = 0; return happened; }
        if (Gear is { } gear)
        {
            // Tasks 2, 3, 4, 5, 6 and then the parked ship (7) in the runner's order (80099e8c).
            bool confirm = false;
            // Task 1 first: while slot 0 rides it is hidden on its Gear (8008ab6c).
            // After the walk to the Gears it stays in phase 2 (8008abb4: the Yggdrasil's place), which nothing but a message ends.
            if ((Riding(world) & 1) != 0)
            {
                if (Leader is { State: not (0 or 1) } aboard) { aboard.Frame(0, 0, 0, TravelMode, FootCylinders, LeaderParty(world)); WalkerShadow(aboard.Hidden, aboard.X, aboard.Z); }
                else Leader?.Ride(gear);
            }
            PartyTasks(world, riding =>
            {
                stepped = gear.Frame(held, pressed, camera, world.WorldMap, out confirm, GearTasks, Present(world), riding, Members);
                StoreGear(world, 0, gear.X, gear.Z, gear.Heading);
                if (gear.TravelMode != 0) TravelMode = gear.TravelMode;   // 8008d340: the Gear is the party's mover
            });
            if (confirm) Confirmed = 1;
            // 8009d55c: the party's place follows the leader's Gear while it drives or walks into the ship (8008ceb0).
            if (gear.State is 1 or 0xb or 0x31 or 0x32) { _partyX = gear.X; _partyZ = gear.Z; _partyY = gear.Y; }
            bool board = Ship is { } parkedShip && parkedShip.ParkedFrame(world.WorldMap, world.PartyCount);
            if (Ship != null) { ShipMessages(Ship); ShipShadow(Ship); }
            if (board && Ship is { } parked) { Board(world, parked); happened = WorldMapShipEvent.Boarded; }
        }
        else
        {
            var ship = Ship!;
            // 8008ccd4 / 8008d8bc: aboard, each living Gear task (phase 2) copies the ship's place and heading before the ship
            // moves and stores them as its saved place (8008d390, 8008dcf8).
            for (int slot = 0; slot < 3; slot++) if (_gearTask[slot] && world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) StoreGear(world, slot, ship.X, ship.Z, ship.Heading);
            // Tasks 2 and 3 before the ship: aboard (phase 2) on its place, or waiting (phase 3).
            // A member still riding its Gear (phase 1) copies that Gear task, which itself copies the ship each frame (8008ccd4 /
            // 8008d8bc) before the ship moves.
            for (int slot = 1; slot < 3; slot++)
            {
                if (Members[slot - 1] is { } member) { member.Frame(InGear(world, slot), _aboardGear[slot - 1], ship); WalkerShadow(member.Hidden, member.X, member.Z); }
                if (_gearTask[slot]) _aboardGear[slot - 1] = (ship.X, ship.Z, ship.Heading);
            }
            happened = ship.Frame(held, pressed, camera, Surface, world.WorldMap);
            ShipMessages(ship); ShipShadow(ship);
            _partyX = ship.X; _partyZ = ship.Z; _partyY = ship.Y; stepped = ship.Stepped;
            if (happened == WorldMapShipEvent.Disembarked)
            {
                // 8008f918..8008f980: each present slot sits in its Gear; 80075228 resets the timers (now the foot period).
                for (int slot = 0; slot < 3; slot++) if (world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot) SetInGear(world, slot, true);
                Reset(world.WorldMap.Flags);
                ship.Cylinders ??= new WorldMapCylinders();
                // 8008f938 / 8008f968: the members get message 3 (phase 1: on their Gears, hidden).
                foreach (var member in Members) member?.Send(3);
                Trail ??= new WorldMapPartyTrail(Package.Controls!, ship.X, ship.Z, ship.Heading);
                // 8008f90c: message 3 to task 4 aboard (phase 2), taken at its next update (8008c928: phase 0x30).
                Gear = WorldMapGear.Aboard(Package, Package.Controls!, ship, Trail, _aboardGearY); Gear.SendDescent();
                // 8008f918..8008f980: messages 5:3 and 6:3 go to the Gears of the present slots 1 and 2.
                // The party Gears keep their +0x58 through the ride (message 3 does not set it).
                for (int slot = 1; slot < 3; slot++) Followers[slot - 1] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot ? WorldMapGearFollower.Aboard(Package.Controls!, ship, Trail, 4 + slot, _gearSpacing?[slot - 1], _aboardGearPose[slot - 1]) : null;
                for (int slot = 1; slot < 3; slot++) if (Followers[slot - 1] is { } follower) follower.Direction = world.WorldMap.Saved[3 + slot];
                for (int slot = 0; slot < 3; slot++) _gearTask[slot] = world.PartyIdentity(slot) != XenoWorld.EmptyPartySlot;
                _parkedGear = null; _parkedFollowers[0] = _parkedFollowers[1] = null;
            }
            else if (happened == WorldMapShipEvent.Exit) Confirmed = 1;
            // The dock (8008f2a4) runs in the ship's states 0x20..0x22; their end leaves the map (8008faac: 8009d554 = 0).
            else if (happened == WorldMapShipEvent.Docked) Enabled = false;
        }
        SeaObjects?.Advance(world);   // the object tasks (slots 15..) after the movers (slots 4..7)
        ObjectAngles();
        // A map that is not armed never steps; the loop's toggle is served all the same.
        if (Armed && stepped) Step(world.NextRandom);
        // 800714c8..80071564: the mount toggle the Gear's pad read raised (80090a18: L2 and R2 newly held together) is served
        // after the tasks when nothing else holds the party: no fade, no shown exit or message, no encounter due this frame
        // (8009d80c), and the party not on terrain 4 (80071578..8007158c).
        if (Gear is { PadRead: true } mover && Toggle(held) && world.GearBodyByte == 0 && FadeFrames == 0 && mover.ShownName == -1 && mover.Message == -1 && Due == 0 && Package.TerrainType(mover.X, mover.Z) != 4)
        {
            Dismount(world); happened = WorldMapShipEvent.Dismounted;
        }
        if (Armed && !(Gear == null && happened is WorldMapShipEvent.Dismounted or WorldMapShipEvent.Boarded))
            Check(_partyX, _partyZ, world.Variables.Read(0, false), busy, world.NextRandom, ExitGroup);
        // The map loop checks a due battle first (80071774), then the menu request (80071890). A fade, another
        // handoff or a battle that just cleared 8009d554 refuses it. The next map arrival must use the saved hull place.
        if (happened == WorldMapShipEvent.Bridge && Enabled && FadeFrames == 0 && !busy)
        {
            world.WorldMap.Flags |= 0x2000;
            Enabled = false; BridgeRequested = true;
        }
        Due = 0;
        return happened;
    }
}
