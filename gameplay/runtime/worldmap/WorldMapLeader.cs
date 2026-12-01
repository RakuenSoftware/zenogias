// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battling;

namespace Xeno;

/// <summary>
/// The player task (task 1: init 8008a2c8, update 8008a72c, phase table 80070518) while party slot 0 walks. Phase 1 (phase 0
/// runs its code) reads the pad (80090a84: the heading from the held direction nibble and the camera heading, the velocity
/// (rsin, -rcos) while a direction is held; circle with a cylinder hit 8009d738 returns 3, circle in a shown exit or a shown
/// contact exit returns 1; otherwise 80090a18 raises the L2+R2 request and it returns 0), runs the terrain mover 80095414 for
/// the travel mode's row at its speed +0x4a = 8 (a refused step retries along the slide vector, then stops), tests the
/// destination against the cylinder list (8008a9f8: radius 0x10, height 0x20) and moves only where 8009b180 allows; a
/// refused mover tests its own place (8008ab04). An accepted step with a velocity advances the party trail and runs the
/// encounter step (8008aa88..8008aae0). Then the exit test 80094238 over group 0, the party's place 8009d55c, and the
/// cylinder list emptied (8008ab60). Circle at the Yggdrasil's cylinder (owner 7) is the on-foot re-board: phases 8 and 9
/// send party slots 1 and 2 in (8008abf0 / 8008ac70), 0xa the leader's own Gear (8008acf0), 0xd..0xf walk the leader into
/// the hull and report (8008ad24..8008ae3c), phase 2 rides aboard (8008abb4). While slot 0 rides (in-Gear byte set) the task
/// is hidden on its Gear (8008ab6c). Circle at any other owner's cylinder (an object task's) names task 4 (8009bd60 = 4) and
/// walks the party to its Gears: phases 0x10 / 0x11 send the members to their Gear tasks (message 1, +6 = 5 / 6), 0x12 fills
/// the trail at slot 0's saved Gear, then 0xd..0xf walk the leader into task 4 (message 4). Message 2 walks the leader out of
/// slot 0's Gear (phases 0x28..0x2d: 0x30 units out, the in-Gear byte cleared, the members called back with message 5), and
/// message 6 counts them in (+0x58) until the party count, then travel mode 1.
/// </summary>
public sealed class WorldMapLeader
{
    private readonly WorldMapPackage _map;
    private readonly WorldMapControlRules _rules;
    private readonly WorldMapPartyTrail _trail;
    public int X { get; private set; }
    public int Z { get; private set; }
    /// <summary>+0x2c (20.12, y down): the ground at the init (8008a3fc..8008a40c); after a step the mover accepts, the mover's
    /// height, the ground at the destination - 0x4000 (80095538..80095544, 8008aa54..8008aa64); the Gear's riding or left
    /// (8008ab84 / 80075d94, task 4 +0x2c), the ship's aboard (8008abcc), the ground after each walk step into the ship (8008bfac).
    /// The camera follows it (8009d560).</summary>
    public int Y { get; private set; }
    /// <summary>+0x48.</summary>
    public int Heading { get; private set; }
    /// <summary>+0x20 (phase 0 runs phase 1's code).</summary>
    public int State { get; private set; } = 1;
    /// <summary>+0x24: not drawn.</summary>
    public bool Hidden { get; private set; }
    /// <summary>The sprite animation +0xaf: 0 standing, 1 walking.</summary>
    public int Pose { get; private set; }
    /// <summary>80090a84's last exit test (8009bd24 shown name, 8009ce68 message, the record).</summary>
    public int ShownName { get; private set; } = -1;
    public int Message { get; private set; } = -1;
    public int Record { get; private set; } = -1;
    /// <summary>This frame's pad read returned 1 (circle in a shown exit, or a shown contact exit): phase 0x40 and the map's
    /// encounters disabled (8008a854..8008a868).</summary>
    public bool Confirmed { get; private set; }
    /// <summary>This frame's step was accepted with a velocity: the trail advanced and the encounter step ran.</summary>
    public bool Stepped { get; private set; }
    /// <summary>Accepted steps with a velocity since the arrival.</summary>
    public int Steps { get; private set; }
    /// <summary>This frame's pad read reached 80090a18 (no circle return).</summary>
    public bool PadRead { get; private set; }
    /// <summary>The trail emitter calls of group 0x2f (moving, place x, y, z, heading): moving runs 8008c1dc, standing stops it.</summary>
    public Action<bool, int, int, int, int>? Emitters { get; set; }
    /// <summary>The emitter group of the walk into the hull: task 1 + 0x2e (8008adec).</summary>
    public const int Group = 0x2f;
    private int _vx, _vz, _targetX, _targetZ, _message;
    private IWorldMapTaskTarget? _target;

    /// <summary>8008a3e0..8008a4dc (travel modes 1..3, slot 0 on foot): the arrival place and the party heading, speed 8; the
    /// trail is filled there by the owner.</summary>
    public WorldMapLeader(WorldMapPackage map, WorldMapControlRules rules, WorldMapPartyTrail trail, int x, int z, int heading, bool hidden = false)
    {
        map.Program.ExpectLeader(); map.Program.ExpectPartyChains();
        _map = map; _rules = rules; _trail = trail; X = x; Z = z; Y = map.GroundHeight(x, z); Heading = heading & 0xffff; Hidden = hidden;
    }

    /// <summary>80097770: a message is taken only while none is pending.</summary>
    public bool Send(int message)
    {
        if (_message != 0) return false;
        _message = message; return true;
    }

    /// <summary>80075d4c: the leader leaves its Gear standing at the Gear task's place (task 1 +0x28 = task 4 +0x28) with the
    /// heading it copied while it rode (8008ab9c); it stays hidden until its next walk frame (8008ab68).</summary>
    public void Leave(int x, int y, int z, int heading) { X = x; Y = y; Z = z; Heading = heading & 0xffff; State = 1; }

    /// <summary>8008ab6c..8008aba8: slot 0 rides (in-Gear byte set): hidden on its Gear task's place and heading (task 4 runs
    /// after it: last frame's), group 0x2f stopped.</summary>
    public void Ride(WorldMapGear gear) { X = gear.X; Y = gear.Y; Z = gear.Z; Heading = gear.Heading; Hidden = true; Emitters?.Invoke(false, X, 0, Z, Heading); }

    /// <summary>The on-foot re-board's tasks: the party member and Gear tasks of slots 1 and 2, the leader's own Gear task and
    /// the cylinder's owner, the Yggdrasil (task 7).</summary>
    public readonly record struct Party(WorldMapPartyMember?[] Members, Func<int, WorldMapGearFollower> GearTask, Func<WorldMapGear> OwnGear, int Present, int Riding, WorldMapShip? Ship)
    {
        /// <summary>8009c170, the party count message 6 counts up to (8008a7b8) and phase 0x2b reads (8008b14c).</summary>
        public int Count { get; init; }
        /// <summary>Variable words 22, 23 (slot 0's Gear, map units, shifted up by 12) and +0x1826, the heading: the place phases
        /// 0x12 (8008aec4) and 0x28 (8008af5c) start from.</summary>
        public Func<(int X, int Z, int Heading)>? SavedGear { get; init; }
        /// <summary>8008b0b8: slot 0's in-Gear byte cleared (phase 0x2a).</summary>
        public Action? LeaveGear { get; init; }
    }

    /// <summary>+0x58: the members message 6 has counted since phase 0x2a set it to 1 (8008b0c0, 8008a7b4..8008a7cc).</summary>
    public int Count { get; private set; }
    /// <summary>The frame message 6 counted the last member in: phase 0, travel mode 1, the cylinder list emptied (8008a7d0..8008a7e0).</summary>
    public bool Gathered { get; private set; }

    /// <summary>One update (8008a72c) while slot 0 walks (its in-Gear byte clear). <paramref name="mover"/> is the travel mode
    /// 8009be10, the mover's row. Returns true when an accepted step with a velocity ran the encounter step.</summary>
    public bool Frame(int held, int pressed, int camera, int mover, WorldMapCylinders cylinders, in Party party)
    {
        Confirmed = false; Stepped = false; PadRead = false; Gathered = false;
        // 8008a764..8008a7e0: message 3 phase 1; message 2 phase 0x28 (the walk out of slot 0's Gear); message 6 (a member back
        // at task 1, 8008bae4) counts +0x58 up and at the party count 8009c170 ends the gathering: phase 0, travel mode 1
        // (8009be10), the cylinder list emptied. Any other message stays pending. In retail only the leader Gear's phase 0x21
        // (8008d158) sends message 2, and that phase starts only where 80090c68 returns 4 (8008c9a4), which it never does.
        switch (_message)
        {
            case 3: State = 1; _message = 0; break;
            case 2: State = 0x28; _message = 0; break;
            case 6:
                _message = 0; Count++;
                if (Count == party.Count) { State = 0; Gathered = true; cylinders.Count = 0; }
                break;
            default: break;
        }
        switch (State)
        {
            case 0 or 1: return Walk(held, pressed, camera, mover, cylinders);
            case 2:
            {
                // 8008abb4: aboard, the ship's place and heading (task 7 runs after it: last frame's).
                var ship = party.Ship ?? throw new InvalidOperationException("The leader rides aboard with no ship.");
                X = ship.X; Y = ship.Y; Z = ship.Z; Heading = ship.Heading; return false;
            }
            case 8 or 9:
            {
                // 8008abf0 / 8008ac70: slot 1, then 2, when present (id not 0xff). A riding slot's Gear (task 5 / 6) gets message 1
                // and the cylinder's owner as its +6; a walking slot's member (task 2 / 3) gets message 1 and the owner as its +6, its
                // Gear task message 8. Nothing is retried; the phase moves on.
                int slot = State - 7; var ship = party.Ship ?? throw new InvalidOperationException("The on-foot re-board's owner is not the Yggdrasil.");
                if ((party.Present & (1 << slot)) != 0)
                {
                    if ((party.Riding & (1 << slot)) != 0)
                    {
                        party.GearTask(slot).Send(1, ship);
                    }
                    else
                    {
                        var member = party.Members[slot - 1] ?? throw new InvalidOperationException($"Party slot {slot} has no member task.");
                        member.Send(1); member.Target = ship;
                        party.GearTask(slot).Send(8, ship);
                    }
                }
                State++; return false;
            }
            case 0xa:
                // 8008acf0: slot 0 present: message 8 to its Gear task (task 4), retried until taken; then phase 0xd.
                if ((party.Present & 1) != 0 && !party.OwnGear().Send(8, party.Ship!)) return false;
                _target = party.Ship; State = 0xd;
                return false;
            case 0xd:
            {
                // 8008ad24: aim at the owner's place (800941c4), walk animation, then phase 0xe in the same frame.
                var ship = _target!;
                (Heading, _vx, _vz) = WorldMapGear.Aim(_rules, X, Z, ship.X, ship.Z);
                _targetX = ship.X >> 12; _targetZ = ship.Z >> 12; Pose = 1; State = 0xe;
                goto case 0xe;
            }
            case 0xe:
            {
                // 8008ad9c: 8008bec8 at +0x4a; reached -> phase 0xf; the party's place follows; the trail emitter at the new place.
                int x = X, z = Z; bool reached = WorldMapGear.Walk(_rules, _rules.LeaderSpeed, ref x, ref z, _vx, _vz, _targetX, _targetZ); X = x; Z = z; Y = _map.GroundHeight(X, Z);
                if (reached) State = 0xf;
                Emitters?.Invoke(true, X, _map.GroundHeight(X, Z), Z, Heading);
                return false;
            }
            case 0xf:
                // 8008ae10: message 4 to the owner; taken -> hidden, phase 2, the group stopped.
                if (_target!.Send(4)) { Hidden = true; State = 2; Emitters?.Invoke(false, X, 0, Z, Heading); }
                return false;
            case 0x10 or 0x11:
            {
                // 8008ae44 / 8008ae84: slot 1, then 2, when present: message 1 to its member (task 2 / 3), retried until taken,
                // whose +6 becomes the slot's Gear task (5 / 6); an empty slot is passed.
                int slot = State - 0xf;
                if ((party.Present & (1 << slot)) != 0)
                {
                    var member = party.Members[slot - 1] ?? throw new InvalidOperationException($"Party slot {slot} has no member task.");
                    if (!member.Send(1)) return false;
                    member.Target = party.GearTask(slot);
                }
                State++; return false;
            }
            case 0x12:
            {
                // 8008aec4..8008af58: the trail filled at slot 0's Gear as its words saved it (variable words 22, 23 on the ground,
                // heading +0x1826), the cursor 0; then phase 0xd walks the leader into its Gear task.
                var (gx, gz, gh) = (party.SavedGear ?? throw new InvalidOperationException("Phase 0x12 needs slot 0's saved Gear place."))();
                _trail.Fill(gx, gz, gh);
                _target = party.OwnGear(); State = 0xd; return false;
            }
            case 0x28:
            {
                // 8008af5c..8008b030: at slot 0's Gear as saved (the ground at it, 80093978) with its saved heading (+0x48, +0x5c),
                // aimed 0x30 units out along it (800941c4), shown, walk animation, phase 0x29 (no step this frame).
                var (gx, gz, gh) = (party.SavedGear ?? throw new InvalidOperationException("Message 2 needs slot 0's saved Gear place."))();
                X = gx; Z = gz; Y = _map.GroundHeight(X, Z); Heading = gh & 0xffff;
                int tx = X + BattlingMath.Sin((short)gh) * _rules.MemberWalkOut, tz = Z - BattlingMath.Cos((short)gh) * _rules.MemberWalkOut;
                (Heading, _vx, _vz) = WorldMapGear.Aim(_rules, X, Z, tx, tz);
                _targetX = tx >> 12; _targetZ = tz >> 12; Hidden = false; Pose = 1; State = 0x29;
                return false;
            }
            case 0x29:
            {
                // 8008b034..8008b0a4: 8008bec8 at +0x4a; reached -> animation 0, velocity cleared, phase 0x2a; the party's place
                // 8009d55c and heading follow.
                int x = X, z = Z; bool reached = WorldMapGear.Walk(_rules, _rules.LeaderSpeed, ref x, ref z, _vx, _vz, _targetX, _targetZ); X = x; Z = z; Y = _map.GroundHeight(X, Z);
                if (reached) { Pose = 0; _vx = _vz = 0; State = 0x2a; }
                return false;
            }
            case 0x2a:
                // 8008b0ac..8008b148: slot 0 leaves its Gear (in-Gear byte 0), +0x58 = 1, the trail filled at the leader, then
                // phase 0x2b in the same frame.
                (party.LeaveGear ?? throw new InvalidOperationException("Phase 0x2a clears an in-Gear byte nobody holds."))();
                Count = 1; _trail.Fill(X, Z, Heading); State = 0x2b;
                goto case 0x2b;
            case 0x2b:
                // 8008b14c..8008b1d4: party count 1 -> phase 1; 2 -> on once slot 1 left its Gear; 3 -> once slots 1 and 2 have.
                switch (party.Count)
                {
                    case 1: State = 1; break;
                    case 2: if ((party.Riding & 2) == 0) State++; break;
                    case 3: if ((party.Riding & 6) == 0) State++; break;
                }
                return false;
            case 0x2c or 0x2d:
            {
                // 8008b1d8 / 8008b214: message 5 to member task 2, then 3 (an empty slot is passed), retried until taken; then 0x40.
                int slot = State - 0x2b;
                if ((party.Present & (1 << slot)) != 0 && !(party.Members[slot - 1] ?? throw new InvalidOperationException($"Party slot {slot} has no member task.")).Send(5)) return false;
                State = State == 0x2c ? 0x2d : 0x40; return false;
            }
            case 0x40: return false;
            default: throw new InvalidOperationException($"Player task phase {State:x} is not converted.");
        }
    }

    /// <summary>The phase-1 walk (8008a810..8008ab68).</summary>
    private bool Walk(int held, int pressed, int camera, int mover, WorldMapCylinders cylinders)
    {
        int heading = Heading; bool steering = _rules.Steer(held, camera, ref heading, out int vx, out int vz); Heading = heading;
        if (steering) { _vx = vx; _vz = vz; }
        int input = Input(pressed, ShownName, Message, ShownName != -1 && Record >= 0 && _map.ExitGroups[0][Record].Kind == WorldMapExitKind.Contact, cylinders.Hit != 0);
        if (input == 1) { State = 0x40; Confirmed = true; cylinders.Count = 0; Hidden = false; return false; }
        if (input == 3)
        {
            // 8008a874..8008a8a4: the Yggdrasil's cylinder starts the re-board (phase 8); any other owner becomes task 4 (8009bd60)
            // and phase 0x10 walks the party to its Gears (8008ae44..8008af58).
            if (cylinders.Owner != 7) { cylinders.Owner = 4; State = 0x10; }
            else State = 8;
            cylinders.Count = 0; Hidden = false; return false;
        }
        PadRead = true;
        // 8008a8a8..8008a930: no velocity stands (animation 0, group 0x2f stopped once); a velocity walks (animation 1) and runs
        // 8008c1dc for group 0x2f at the place before the step.
        bool moving = _vx != 0 || _vz != 0;
        if (!moving) { if (Pose != 0) { Pose = 0; Emitters?.Invoke(false, X, 0, Z, Heading); } }
        else { Pose = 1; Emitters?.Invoke(true, X, _map.GroundHeight(X, Z), Z, Heading); }
        _map.Program.ExpectCylinders();
        if (WorldMapMover.Step(_map, mover, X, Z, ref _vx, ref _vz, _rules.LeaderSpeed << 12, out int nx, out int nz))
        {
            // 8008a9dc..8008aa4c: the destination at its ground height against the cylinders; 8009b180 (+3 for the Yggdrasil's own,
            // owner 7) decides whether the leader moves.
            int ny = unchecked(_map.GroundHeight(nx, nz) - 0x4000);
            cylinders.Test(_map, nx, ny, nz, 0x10, 0x20);
            if (_rules.CylinderMoves[cylinders.Owner == 7 ? cylinders.Hit + 3 : cylinders.Hit])
            {
                X = nx; Y = ny; Z = nz;
                // 8008aa70..8008aae0: a step with a velocity advances the trail before the encounter step.
                if (_vx != 0 || _vz != 0) { Stepped = true; Steps++; _trail.Advance(X, Z, Heading); }
            }
        }
        else cylinders.Test(_map, X, Y, Z, 0x10, 0x20);   // 8008aaec..8008ab08: its own place
        (ShownName, Message, Record) = _map.ExitShown(0, X, Z);
        _vx = _vz = 0;
        // 8008ab5c..8008ab68: the cylinder list emptied, the task drawn.
        cylinders.Count = 0; Hidden = false;
        return Stepped;
    }

    /// <summary>80090a84 (second half): circle with a cylinder hit -> 3, circle in a shown exit -> 1; a shown contact exit
    /// (record +0xe = 1) -> 1; otherwise 0 (triangle's menu request is the map loop's, <see cref="WorldMapEncounters.MenuRequested"/>).</summary>
    public static int Input(int pressed, int shown, int message, bool contact, bool cylinder)
    {
        if ((pressed & 0x20) != 0) { if (cylinder) return 3; if (shown != -1) return 1; }
        else if (shown != -1 && contact) return 1;
        return 0;
    }

    /// <summary>8008a52c, the resume after a battle: the sprite is made again at animation 0; nothing else changes.</summary>
    public void Resume() => Pose = 0;
}
