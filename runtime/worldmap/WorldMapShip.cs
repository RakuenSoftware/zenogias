using System;
using Xeno.Battling;

namespace Xeno;

/// <summary>Rules of the Yggdrasil and map Gear tasks under player control, every value read from the world-map program
/// (FAT file 37) by <see cref="WorldMapProgram"/> with the instruction words it checked.</summary>
public sealed class WorldMapControlRules
{
    /// <summary>Heading offsets of the pad's direction nibble (held &gt;&gt; 12) 1..12 against the camera heading (jump tables
    /// 80070bb4 of the Yggdrasil and 80070b84 of the Gear, identical); null keeps the heading.</summary>
    public required int?[] Directions { get; init; }
    /// <summary>8008ef80..8008f000: the drawn heading turns at most this far a frame toward the pad's.</summary>
    public required int ShipTurn { get; init; }
    /// <summary>8008e0f0: headings 0, step, ... below 0x1000 are tried at this 20.12 distance with this mover row.</summary>
    public required int DisembarkDistance { get; init; }
    public required int DisembarkStep { get; init; }
    public required int DisembarkMover { get; init; }
    /// <summary>8008f8d0: the hull sinks this much a frame until it reaches the ground.</summary>
    public required int Descent { get; init; }
    /// <summary>8008f0bc: the hull's height above the ground after every step (y grows downward); 8008e2dc: on arrival.</summary>
    public required int DrivingLift { get; init; }
    public required int ArrivalLift { get; init; }
    /// <summary>Terrain type the ship keeps state 3 on (8008f23c); anything else enters state 4 (8008f260), which returns to
    /// state 3 on it (8008f668).</summary>
    public required int ShipTerrain { get; init; }
    /// <summary>8008f268: the spray countdown +0x22 state 4 starts with.</summary>
    public required int SeaSpray { get; init; }
    /// <summary>8008c580 / 8008c828: the Gear's speed +4a.</summary>
    public required int GearSpeed { get; init; }
    /// <summary>8008d1c4..8008d20c: the Gear walks out of the parked ship this far (map units) along the disembark heading.</summary>
    public required int GearWalkOut { get; init; }
    /// <summary>8008bec8: a scripted walk steps each axis by speed / 2 until it is within this many map units.</summary>
    public required int Arrive { get; init; }
    public required BattlingArctangent Arctangent { get; init; }
    /// <summary>Records behind the leader's trail cursor each party Gear stands on (tasks 5, 6: +0x58).</summary>
    public required int[] FollowerSpacing { get; init; }
    public required int Trail { get; init; }

    /// <summary>80090e14 / 80090c68 (first half): the pad heading from the held direction nibble and the camera heading.
    /// Returns whether any direction bit is held (the velocity is then (rsin, -rcos) of the heading).</summary>
    public bool Steer(int held, int camera, ref int heading, out int vx, out int vz)
    {
        int nibble = (held & 0xffff) >> 12;
        if (nibble is >= 1 and <= 12 && Directions[nibble - 1] is int offset) heading = offset == 0 ? camera & 0xffff : (camera + offset) & 0xfff;
        vx = vz = 0;
        if ((held & 0xf000) == 0) return false;
        vx = BattlingMath.Sin((short)heading); vz = -BattlingMath.Cos((short)heading); return true;
    }
}

/// <summary>What one ship frame asks of the scene.</summary>
public enum WorldMapShipEvent { None, Exit, Dock, Bridge, Disembarked, Dismounted }

/// <summary>
/// The Yggdrasil task (7: init 8008e190, update 8008e76c) under player control: type 1 driving (state 3, 8008ee78),
/// the disembark (8008e0f0 and state 0x14, 8008f8d0) and the parked ship it leaves (state 1). Positions are 20.12 map
/// units; Lift is the hull's height relative to the ground under it (y grows downward). One Frame is one 30 Hz frame;
/// the campaign's saved Yggdrasil cells follow it (80090620 -> 8008e034: +0x182c..+0x1830 the place shifted down by 12,
/// then +0x1832 the heading). Its height +0x2c (<see cref="Y"/>) is the ground's (80093978) or the sea surface's (80093a5c,
/// read with the map's draw clock, <see cref="WorldMapSurfaceClock"/>) plus the state's lift, so the saved height +0x182e is
/// the retail one.
/// </summary>
public sealed class WorldMapShip
{
    private readonly WorldMapPackage _map;
    private readonly WorldMapControlRules _rules;
    private readonly int _speed, _mover;
    public int X { get; private set; }
    public int Z { get; private set; }
    /// <summary>+0x48: the pad heading the input writes, turned toward from the saved heading; the drawn heading.</summary>
    public int Heading { get; private set; }
    public int Lift { get; private set; }
    /// <summary>+0x2c, 20.12, y down: 8008e2d4..8008e2f4 the arrival 0x40000 above the ground, 8008e2a0 a parked ship on it,
    /// 8008eb30..8008eb58 a parked ship's update 0x1000 above it, 8008f0b4..8008f118 the ground 0x18000 below each accepted
    /// step in state 3, 8008f418..8008f4ec the sea surface 0x18000 below the ship in state 4, 8008f8d0..8008f8f4 the disembark
    /// rising 0x800 a frame to the ground under the ship (+0x68, 8008eef0..8008eefc).</summary>
    public int Y { get; private set; }
    private int _ground;
    public int State { get; private set; } = 3;
    /// <summary>+0x78: the heading the disembark search found.</summary>
    public int DisembarkHeading { get; private set; } = -1;
    /// <summary>8009bd24 / 800a2e68 / 800ad7d8 after this frame's exit test (80094238, group 2): the shown exit's name,
    /// the message region's text and the exit record (index into group 2), each -1 when none.</summary>
    public int ShownName { get; private set; } = -1;
    public int Message { get; private set; } = -1;
    public int Record { get; private set; } = -1;
    public int Frames { get; private set; }
    /// <summary>+0x22 in state 4: the frames the entry spray (effect 3) has left.</summary>
    public int Spray { get; private set; }
    /// <summary>This frame's accepted moving step in state 4, which calls the encounter step 8007528c (8008f488..8008f4a0).</summary>
    public bool Stepped { get; private set; }
    private int _vx, _vz;
    /// <summary>The map's cylinders (8009be6c) the hull tests each accepted step against (8008c040: radius 0x40, height
    /// 0x20, the hull's place 0x18000 above the ground or the sea); null where no object task registers one.</summary>
    public WorldMapCylinders? Cylinders { get; set; }
    /// <summary>8008e078 after the exit test: a cylinder hit (8009d738) whose owner is task slot 15 or 16 shows that object's
    /// exit record (8009b6c4 / 8009b6d4, its name at +0xc) instead of the group's; null otherwise.</summary>
    public WorldMapExit? ObjectExit { get; private set; }

    /// <summary>8008e2b0..8008e2fc (travel modes 4 and 5): state 3 at the arrival position with the arrival heading and the
    /// hull 0x40000 above the ground; the type's speed (800709f8).</summary>
    public WorldMapShip(WorldMapPackage map, WorldMapControlRules rules, int travelMode, int type, int x, int z, int heading)
    {
        _map = map; _rules = rules;
        if (travelMode is not (4 or 5)) throw new InvalidOperationException($"Travel mode {travelMode} (Yggdrasil type {type}) has no converted player control; travel modes 4 and 5 (8008e2b0) are converted.");
        var ygg = map.Yggdrasil ?? throw new InvalidOperationException("The installed map has no Yggdrasil rules.");
        if ((uint)type >= (uint)ygg.Speeds.Length || ygg.Speeds[type] is not int speed) throw new InvalidOperationException($"Yggdrasil type {type} has no speed.");
        _speed = speed; _mover = travelMode; X = x; Z = z; Heading = heading & 0xffff; Lift = rules.ArrivalLift;
        ExpectHeights(map.Program);
        Y = unchecked(map.GroundHeight(x, z) + rules.ArrivalLift);
    }

    private static void ExpectHeights(WorldMapProgram program)
    {
        foreach (var (address, code) in HeightWords)
            if (program.Code(address) != code) throw new System.IO.InvalidDataException($"Unverified Yggdrasil height: {address:x8} holds {program.Code(address):x8}, expected {code:x8}.");
    }
    private static readonly (long, uint)[] HeightWords =
    [
        (0x8008e2dc, 0x3c03fffc), (0x8008e2f0, 0x00431021), (0x8008eb38, 0x0c024e5e), (0x8008eb50, 0x2442f000), (0x8008eb58, 0xae42002c), (0x8008eef0, 0x0c024e5e),
        (0x8008eefc, 0xae420068), (0x8008f8d8, 0x2442f800), (0x8008f8e0, 0x0062102a), (0x8008f8f4, 0xae43002c), (0x8008f420, 0x0c024e97), (0x8008f4c0, 0x00501021),
        (0x8008f4d8, 0x0c024e97), (0x8008f4e8, 0x00431021), (0x8008f4ec, 0xae42002c), (0x8008f4c4, 0xae42002c), (0x8008f118, 0xae43002c), (0x8008e2a0, 0x0c024e5e),
        (0x8008e2ac, 0xae22002c), (0x8008e058, 0xa422ee62), (0x8009065c, 0x0c02380d), (0x8008e458, 0x0c02380d),
    ];

    private WorldMapShip(WorldMapPackage map, WorldMapControlRules rules) { _map = map; _rules = rules; }

    /// <summary>8008e190 for travel modes 2 and 3 (table 80070a10 -> 8008e290): the ship parks (state 1) at the saved
    /// Yggdrasil place (8008dff4) with the saved heading +0x1832 on the ground; type 0 (800709f8 -> 8008e234) starts no ship.</summary>
    public static WorldMapShip? Parked(WorldMapPackage map, WorldMapControlRules rules, WorldMapTravelState travel)
    {
        if (travel.YggdrasilType is < 1 or > 4) return null;
        ExpectHeights(map.Program);
        int x = (short)travel.YggdrasilX << 12, z = (short)travel.YggdrasilZ << 12;
        return new WorldMapShip(map, rules) { X = x, Z = z, Heading = travel.YggdrasilHeading, State = 1, Lift = 0, Y = map.GroundHeight(x, z) };
    }

    /// <summary>8008e034 (80090620, and the init's 8008e458): x, y and z shifted down by 12 into +0x182c..+0x1830; then the
    /// heading into +0x1832 (80090664 / 8008e460).</summary>
    public void Store(WorldMapTravelState travel)
    {
        travel.YggdrasilX = unchecked((ushort)(X >> 12)); travel.YggdrasilY = unchecked((ushort)(Y >> 12)); travel.YggdrasilZ = unchecked((ushort)(Z >> 12)); travel.YggdrasilHeading = unchecked((ushort)Heading);
    }

    /// <summary>A parked ship's update (state 1, 8008eb30): 0x1000 above the ground under it, then the saved cells (80090620).
    /// Its cylinder (8008eb54: slot 7, radius 0x40, height 0x400) is registered only for the Gears' re-boarding test, which is
    /// not converted.</summary>
    public void ParkedFrame(WorldMapTravelState travel)
    {
        if (State != 1) throw new InvalidOperationException($"The Yggdrasil in state {State:x} is not parked.");
        Y = unchecked(_map.GroundHeight(X, Z) - 0x1000); Store(travel);
    }

    /// <summary>8008e0f0: the first heading 0, 0x100, ... whose 0x68-unit Gear step (mover row 2) the terrain accepts, or -1.</summary>
    public static int DisembarkSearch(WorldMapPackage map, WorldMapControlRules rules, int x, int z)
    {
        for (int heading = 0; heading < 0x1000; heading += rules.DisembarkStep)
            if (WorldMapMover.Move(map, rules.DisembarkMover, x, z, BattlingMath.Sin((short)heading), -BattlingMath.Cos((short)heading), rules.DisembarkDistance, out _, out _) == 1) return heading;
        return -1;
    }

    private void ExitTest() => (ShownName, Message, Record) = _map.ExitShown(2, X, Z);

    private WorldMapExitKind ShownKind() => ObjectExit is { } exit ? exit.Kind : _map.ExitGroups[2][Record].Kind;

    /// <summary>8008c040 over the step's place at the hull's height there (the ground's or the sea surface's plus the lift).
    /// True when the step stays inside a cylinder (hit 2).</summary>
    private bool Blocked(int x, int z, int y)
    {
        if (Cylinders is not { } cylinders) return false;
        _map.Program.ExpectCylinders();
        cylinders.Test(_map, x, y, z, 0x40, 0x20);
        return cylinders.Hit == 2;
    }

    /// <summary>80093a5c under the place, at the map's draw clock and wave phase.</summary>
    private int Sea(WorldMapSurfaceClock surface, int x, int z) => _map.SurfaceHeight(x, z, surface.Clock, surface.Phase);

    /// <summary>8008e078: after the group's exit test a cylinder hit by task slot 15 or 16 shows that object's exit.</summary>
    private void ObjectExits()
    {
        ObjectExit = null;
        if (Cylinders is not { Hit: not 0 } cylinders) return;
        var program = _map.Program; program.ExpectCylinders();
        long record = cylinders.Owner switch { 0xf => 0x8009b6c4, 0x10 => 0x8009b6d4, _ => 0 };
        if (record == 0) return;
        short H(int offset) => program.Half(record + offset);
        int field = H(8), kind = H(14);
        if ((uint)kind > 4) throw new System.IO.InvalidDataException($"The object exit record {record:x8} has kind {kind}.");
        ObjectExit = new(H(0), H(2), H(4), H(6), field & 0x3fff, field & 0xc000, H(10), H(12), (WorldMapExitKind)kind);
        ShownName = H(12); Record = -1;
    }

    /// <summary>80090e14 (second half): circle in a shown exit -> 1, cross -> 4, triangle outside every exit and message
    /// region -> the bridge request (8009d804); else 0.</summary>
    public static int Input(int pressed, int shown, int message, out bool bridge)
    {
        bridge = false;
        if ((pressed & 0x20) != 0 && shown != -1) return 1;
        if ((pressed & 0x40) != 0) return 4;
        if ((pressed & 0x10) != 0 && message == -1 && shown == -1) bridge = true;
        return 0;
    }

    /// <summary>8008ef80..8008f034: the drawn heading turns from the saved one (+0x1832) toward the pad's by at most the step.</summary>
    public static int Turn(int heading, int saved, int step)
    {
        int difference = (short)heading - (saved & 0xffff);
        if (Math.Abs(difference) > 0x800) difference += difference < 0 ? 0x1000 : -0x1000;
        if (Math.Abs(difference) > step) heading = (saved & 0xffff) + (difference < 0 ? -step : step);
        return heading & 0xfff;
    }

    /// <summary>One map frame. <paramref name="held"/> and <paramref name="pressed"/> are the retail pad words (8009cd4c,
    /// 8009bd10); <paramref name="camera"/> the camera heading 8009bd3a; <paramref name="surface"/> the map's draw clock the sea
    /// surface reads; <paramref name="travel"/> the campaign cells.</summary>
    public WorldMapShipEvent Frame(int held, int pressed, int camera, WorldMapSurfaceClock surface, WorldMapTravelState travel)
    {
        var result = WorldMapShipEvent.None; Frames++; Stepped = false;
        if (State == 3)
        {
            // 80090e14.
            int heading = Heading; bool steering = _rules.Steer(held, camera, ref heading, out int vx, out int vz); Heading = heading;
            if (steering) { _vx = vx; _vz = vz; }
            int input = Input(pressed, ShownName, Message, out bool bridge);
            if (bridge) result = WorldMapShipEvent.Bridge;
            if (input == 1)
            {
                // 8008eea0: a dock record (kind 2) starts the docking sequence (8008f2a4); any other exit hands over to the
                // exit prompt (8008faac).
                result = ShownKind() == WorldMapExitKind.Dock ? WorldMapShipEvent.Dock : WorldMapShipEvent.Exit;
            }
            else if (input == 4)
            {
                // 8008eec4: a frame whose search fails does nothing else.
                int found = DisembarkSearch(_map, _rules, X, Z);
                if (found >= 0) { State = 0x14; DisembarkHeading = found; Record = ShownName = Message = -1; _ground = _map.GroundHeight(X, Z); }
            }
            else
            {
                // 8008ef80..8008f034: turn the drawn heading toward the pad's from the saved one.
                Heading = Turn(Heading, travel.YggdrasilHeading, _rules.ShipTurn);
                if (WorldMapMover.Step(_map, _mover, X, Z, ref _vx, ref _vz, _speed << 12, out int nx, out int nz))
                {
                    // 8008f0b4..8008f124: the hull 0x18000 above the ground at the step (80093978) is tested against the
                    // registered cylinders; inside one (hit 2) it stays.
                    int y = unchecked(_map.GroundHeight(nx, nz) + _rules.DrivingLift);
                    if (!Blocked(nx, nz, y)) { X = nx; Z = nz; Y = y; Lift = _rules.DrivingLift; }
                }
                ExitTest(); ObjectExits(); _vx = _vz = 0;
                // 8008f22c..8008f270: off the ship terrain the ship enters state 4 with the entry spray (effect 3).
                if (_map.TerrainType(X, Z) != _rules.ShipTerrain) { State = 4; Spray = _rules.SeaSpray; }
            }
        }
        else if (State == 4)
        {
            // 8008f274: the same pad read; circle in a shown exit docks or hands over as in state 3; cross does not disembark.
            int heading = Heading; bool steering = _rules.Steer(held, camera, ref heading, out int vx, out int vz); Heading = heading;
            if (steering) { _vx = vx; _vz = vz; }
            int input = Input(pressed, ShownName, Message, out bool bridge);
            if (bridge) result = WorldMapShipEvent.Bridge;
            if (input == 1) result = ShownKind() == WorldMapExitKind.Dock ? WorldMapShipEvent.Dock : WorldMapShipEvent.Exit;
            else
            {
                // 8008f2ec..8008f36c the turn, 8008f374..8008f40c the step with its retry.
                Heading = Turn(Heading, travel.YggdrasilHeading, _rules.ShipTurn);
                bool accepted = WorldMapMover.Step(_map, _mover, X, Z, ref _vx, ref _vz, _speed << 12, out int nx, out int nz);
                // 8008f418..8008f4ec: the hull rides 0x18000 above the sea surface (80093a5c) whether or not it moved; an
                // accepted step that no registered cylinder stops (8008c040, the hull 0x18000 above the surface) moves it,
                // and a step with a velocity calls the encounter step.
                Lift = _rules.DrivingLift;
                if (accepted && !Blocked(nx, nz, unchecked(Sea(surface, nx, nz) + _rules.DrivingLift))) { X = nx; Z = nz; Stepped = _vx != 0 || _vz != 0; }
                Y = unchecked(Sea(surface, X, Z) + _rules.DrivingLift);
                // 8008f4f0..8008f534: the saved place, the exit test (group 2) and the moving objects' exits (8008e078).
                ExitTest(); ObjectExits();
                // 8008f588..8008f648: the spray counts down; a frame without a velocity ends the wake and the spray.
                if (--Spray <= 0) Spray = 0;
                if (_vx == 0 && _vz == 0) Spray = 0;
                _vx = _vz = 0;
                // 8008f63c..8008f68c: the terrain test reads the mover's output (scratch 1f800090): the destination, or after a
                // second refusal the second slide vector. On the ship terrain the ship returns to state 3.
                if (_map.TerrainType(nx, nz) == _rules.ShipTerrain) State = 3;
                // 8008f66c / 8008f688 -> 8008ec44: the frame's end empties the cylinder list (8009bd04 = 0); the objects that
                // run after the ship register again before its next test.
                if (Cylinders != null) Cylinders.Count = 0;
            }
        }
        else if (State == 0x14)
        {
            // 8008f8d0: sink to the ground, then hand the party to its Gears (messages 1:3, 4:3, 2:3/5:3, 3:3/6:3), clear the
            // aboard and resume bits (8008f9ac) and reset the encounter timers (80075228); the ship parks in state 1.
            Y = unchecked(Y - _rules.Descent); Lift = Y - _ground;
            if (_ground >= Y) { Y = _ground; Lift = 0; State = 1; travel.Flags = (ushort)(travel.Flags & 0x3fff); result = WorldMapShipEvent.Disembarked; }
        }
        // 80090620: the campaign's saved cells follow the ship in every state.
        Store(travel);
        return result;
    }
}

/// <summary>
/// The player's Gear task (4: init 8008c530, update 8008c844) after the party leaves the Yggdrasil: state 0x30 places the
/// Gear at the saved ship position facing the disembark heading, 0x31 walks it 0x60 units out (8008bec8), 0x32 makes it
/// the party's mover (travel mode 2, 8008d340), and state 1 drives it with the pad (80090c68, mover 80095414 row 2,
/// encounter step 8007528c on every accepted step with a velocity, exit group 1).
/// </summary>
public sealed class WorldMapGear
{
    private readonly WorldMapPackage _map;
    private readonly WorldMapControlRules _rules;
    public int X { get; private set; }
    public int Z { get; private set; }
    public int Heading { get; private set; }
    public int State { get; private set; } = 0x30;
    public int ShownName { get; private set; } = -1;
    public int Message { get; private set; } = -1;
    public int Record { get; private set; } = -1;
    /// <summary>This frame ran the Gear's pad read 80090c68 (state 1), which ends with the L2+R2 request 80090a18.</summary>
    public bool PadRead { get; private set; }
    /// <summary>Accepted steps with a velocity: each is one call of the encounter step.</summary>
    public int Steps { get; private set; }
    private int _vx, _vz, _targetX, _targetZ;
    private readonly WorldMapShip? _ship;
    private (int X, int Z, int Heading)[] _trail = [];
    private int _cursor;
    /// <summary>8009cec4 / 8009d154: the record a party Gear <paramref name="behind"/> records back stands on.</summary>
    public (int X, int Z, int Heading) Trail(int behind) => _trail[(_cursor - behind) & (_trail.Length - 1)];

    /// <summary>Message 3 of the parked ship (8008f90c): the Gear starts from the ship's saved cells and its +0x78.</summary>
    public WorldMapGear(WorldMapPackage map, WorldMapControlRules rules, WorldMapShip ship)
    {
        _map = map; _rules = rules; _ship = ship;
        if (ship.State != 1 || ship.DisembarkHeading < 0) throw new InvalidOperationException("A map Gear leaves only a parked Yggdrasil.");
    }

    /// <summary>8008c5b8..8008c688: an arrival in travel mode 1..3 with party slot 0 in its Gear (+0x22b1 == 1) starts the
    /// Gear in state 1 at the arrival place with the party heading 8009c584 and fills the 32-record trail there.</summary>
    public WorldMapGear(WorldMapPackage map, WorldMapControlRules rules, WorldMapShip? parked, WorldMapArrivalPlace place)
    {
        _map = map; _rules = rules; _ship = parked;
        if (_rules.Trail is <= 0 or > 64 || (_rules.Trail & (_rules.Trail - 1)) != 0) throw new InvalidOperationException("The installed map has no party Gear trail.");
        X = place.X; Z = place.Z; Heading = place.Heading & 0xffff; State = 1;
        _trail = new (int, int, int)[_rules.Trail]; _cursor = 0; Array.Fill(_trail, (X, Z, Heading));
    }

    /// <summary>80075d4c: a parked Gear task is moved to its member when the slot boards (place +0x28.. and heading +0x58);
    /// its phase and the leader's trail stay as they were.</summary>
    public void Board(int x, int z, int heading)
    {
        if (State != 1) throw new InvalidOperationException($"A map Gear in state {State:x} cannot be boarded.");
        X = x; Z = z; Heading = heading & 0xffff;
    }

    /// <summary>Travel mode once the Gear has the party (8008d340); 0 before.</summary>
    public int TravelMode => State == 1 ? 2 : 0;

    private void ExitTest() => (ShownName, Message, Record) = _map.ExitShown(1, X, Z);

    /// <summary>80090c68 (second half): circle within the parked ship's cylinder -> 3 (re-board), circle in a shown exit
    /// -> 1; triangle outside every exit and message region requests the main menu (8009d804); else 0.</summary>
    public static int Input(int pressed, int shown, int message, bool cylinder, out bool menu)
    {
        menu = false;
        if ((pressed & 0x20) != 0) { if (cylinder) return 3; if (shown != -1) return 1; }
        if ((pressed & 0x10) != 0 && message == -1 && shown == -1) menu = true;
        return 0;
    }

    /// <summary>One map frame. Returns true when the frame's step calls the encounter step (8008cc14). <paramref name="confirm"/>
    /// is set when circle asks to enter the shown exit (80090d6c..80090da8 -> 8008c9b4).</summary>
    public bool Frame(int held, int pressed, int camera, WorldMapTravelState travel, out bool confirm)
    {
        confirm = false; PadRead = false;
        switch (State)
        {
            case 0x30:
            {
                if (_ship == null) throw new InvalidOperationException("A map Gear walks out only of a parked Yggdrasil.");
                // 8008d194: the saved ship position (8008dff4) and the ship's +0x78; aim 0x60 units out (800941c4).
                X = (short)travel.YggdrasilX << 12; Z = (short)travel.YggdrasilZ << 12;
                int heading = _ship.DisembarkHeading;
                int tx = X + BattlingMath.Sin((short)heading) * _rules.GearWalkOut, tz = Z - BattlingMath.Cos((short)heading) * _rules.GearWalkOut;
                Heading = (_rules.Arctangent.Atan2(tz - Z, tx - X) + 0x400) & 0xfff; _vx = BattlingMath.Sin(Heading); _vz = -BattlingMath.Cos(Heading);
                _targetX = tx >> 12; _targetZ = tz >> 12; State = 0x31;
                goto case 0x31;
            }
            case 0x31:
            {
                // 8008bec8: each axis steps by speed / 2 until it is within reach; both -> 0x32.
                int half = _rules.GearSpeed / 2, reached = 0;
                if (Math.Abs(_targetX - (X >> 12)) < _rules.Arrive) reached |= 1; else X = unchecked(X + _vx * half);
                if (Math.Abs(_targetZ - (Z >> 12)) < _rules.Arrive) reached |= 2; else Z = unchecked(Z + _vz * half);
                X &= (1 << 27) - 1; Z &= (1 << 27) - 1;
                if (reached == 3) { _vx = _vz = 0; State = 0x32; }
                return false;
            }
            case 0x32:
                // 8008d2c4: the follower trail starts here, every record at the Gear, and the Gear becomes the party's mover.
                if (_rules.Trail is <= 0 or > 64 || (_rules.Trail & (_rules.Trail - 1)) != 0) throw new InvalidOperationException("The installed map has no party Gear trail.");
                _trail = new (int, int, int)[_rules.Trail]; _cursor = 0; Array.Fill(_trail, (X, Z, Heading));
                State = 1; return false;
            case 1:
            {
                int heading = Heading; bool steering = _rules.Steer(held, camera, ref heading, out int vx, out int vz); Heading = heading;
                if (steering) { _vx = vx; _vz = vz; }
                // 80090d6c: circle within the parked ship's cylinder (8008c040: radius 0x40 registered at 8008eb54, the Gear's
                // 0x18, near band 0x10) asks to re-board (8008c9cc, state 8). Re-boarding is not converted; the test ignores the
                // cylinder's height, so it refuses at least every retail re-board.
                const int reach = 0x40 + 0x18 + 0x10; bool cylinder = false;
                if (_ship is { State: 1 } parked) { long dx = (X - parked.X) >> 12, dz = (Z - parked.Z) >> 12; cylinder = dx * dx + dz * dz < reach * reach; }
                int input = Input(pressed, ShownName, Message, cylinder, out _);
                // 80090a18 (end of this pad read): L2 and R2 held together raise the mount toggle the map loop serves.
                PadRead = true;
                if (input == 3) throw new InvalidOperationException("Re-boarding the parked Yggdrasil from a map Gear (8008c9cc, state 8) is not converted.");
                if (input == 1) { confirm = true; return false; }
                bool stepped = false;
                if (WorldMapMover.Step(_map, 2, X, Z, ref _vx, ref _vz, _rules.GearSpeed << 12, out int nx, out int nz))
                {
                    // 8008cb44..8008cb80: the only cylinder (the parked ship, type 7) never refuses a Gear (8009b180 + 3).
                    X = nx; Z = nz;
                    // 8008cbc0..8008cc18: a step with a velocity advances the trail before the encounter step.
                    if (_vx != 0 || _vz != 0) { stepped = true; Steps++; _cursor = (_cursor + 1) & (_trail.Length - 1); _trail[_cursor] = (X, Z, Heading); }
                }
                ExitTest(); _vx = _vz = 0;
                return stepped;
            }
            default: throw new InvalidOperationException($"Map Gear state {State:x} is not converted.");
        }
    }
}

/// <summary>
/// A party Gear (tasks 5 and 6, update 8008d678) after the disembark: message 3 starts it in state 0x30 like the leader
/// (8008dbb8: the saved ship cells, the ship's +0x78, aim 0x60 out) but its first walk step comes on the next frame
/// (8008dc64); 0x31 walks (8008bec8), 0x32 enters state 1, where it stands on the leader's trail record +0x58 behind the
/// cursor (8008d794..8008d888).
/// </summary>
public sealed class WorldMapGearFollower
{
    private readonly WorldMapControlRules _rules;
    private readonly WorldMapShip? _ship;
    private readonly WorldMapGear _leader;
    private readonly int _spacing;
    public int X { get; private set; }
    public int Z { get; private set; }
    public int Heading { get; private set; }
    public int State { get; private set; } = 0x30;
    private int _vx, _vz, _targetX, _targetZ;

    public WorldMapGearFollower(WorldMapControlRules rules, WorldMapShip? ship, WorldMapGear leader, int task)
    {
        if (task is not (5 or 6) || rules.FollowerSpacing.Length != 2) throw new InvalidOperationException($"Task {task} is not a converted party Gear.");
        _rules = rules; _ship = ship; _leader = leader; _spacing = rules.FollowerSpacing[task - 5];
    }

    /// <summary>8008d45c..8008d4b4 (task 5; 8008dd6c task 6): an arrival in travel mode 1..3 with the slot in its Gear starts
    /// the party Gear in state 1 at the arrival place with the party heading; its update then stands it on the trail.</summary>
    public WorldMapGearFollower(WorldMapControlRules rules, WorldMapGear leader, int task, WorldMapArrivalPlace place) : this(rules, null, leader, task)
    {
        X = place.X; Z = place.Z; Heading = place.Heading & 0xffff; State = 1;
    }

    /// <summary>80075d4c: as <see cref="WorldMapGear.Board"/> for a party Gear (task 5 or 6).</summary>
    public void Board(int x, int z, int heading)
    {
        if (State != 1) throw new InvalidOperationException($"A party Gear in state {State:x} cannot be boarded.");
        X = x; Z = z; Heading = heading & 0xffff;
    }

    public void Frame(WorldMapTravelState travel)
    {
        switch (State)
        {
            case 0x30:
            {
                if (_ship == null) throw new InvalidOperationException("A party Gear walks out only of a parked Yggdrasil.");
                X = (short)travel.YggdrasilX << 12; Z = (short)travel.YggdrasilZ << 12; int heading = _ship.DisembarkHeading;
                int tx = X + BattlingMath.Sin((short)heading) * _rules.GearWalkOut, tz = Z - BattlingMath.Cos((short)heading) * _rules.GearWalkOut;
                Heading = (_rules.Arctangent.Atan2(tz - Z, tx - X) + 0x400) & 0xfff; _vx = BattlingMath.Sin(Heading); _vz = -BattlingMath.Cos(Heading);
                _targetX = tx >> 12; _targetZ = tz >> 12; State = 0x31; return;
            }
            case 0x31:
            {
                int half = _rules.GearSpeed / 2, reached = 0;
                if (Math.Abs(_targetX - (X >> 12)) < _rules.Arrive) reached |= 1; else X = unchecked(X + _vx * half);
                if (Math.Abs(_targetZ - (Z >> 12)) < _rules.Arrive) reached |= 2; else Z = unchecked(Z + _vz * half);
                X &= (1 << 27) - 1; Z &= (1 << 27) - 1;
                if (reached == 3) { _vx = _vz = 0; State = 0x32; }
                return;
            }
            case 0x32: State = 1; return;
            case 1:
                // The leader fills its trail when it enters state 1; until then (it is never later than a follower) nothing moves.
                if (_leader.State != 1) return;
                (X, Z, Heading) = _leader.Trail(_spacing); return;
            default: throw new InvalidOperationException($"Party Gear state {State:x} is not converted.");
        }
    }
}
