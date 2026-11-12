using System;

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
/// is hidden on its Gear (8008ab6c).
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
    private object? _target;

    /// <summary>8008a3e0..8008a4dc (travel modes 1..3, slot 0 on foot): the arrival place and the party heading, speed 8; the
    /// trail is filled there by the owner.</summary>
    public WorldMapLeader(WorldMapPackage map, WorldMapControlRules rules, WorldMapPartyTrail trail, int x, int z, int heading, bool hidden = false)
    {
        map.Program.ExpectLeader();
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
    public readonly record struct Party(WorldMapPartyMember?[] Members, Func<int, WorldMapGearFollower> GearTask, Func<WorldMapGear> OwnGear, int Present, int Riding, WorldMapShip? Ship);

    /// <summary>One update (8008a72c) while slot 0 walks (its in-Gear byte clear). <paramref name="mover"/> is the travel mode
    /// 8009be10, the mover's row. Returns true when an accepted step with a velocity ran the encounter step.</summary>
    public bool Frame(int held, int pressed, int camera, int mover, WorldMapCylinders cylinders, in Party party)
    {
        Confirmed = false; Stepped = false; PadRead = false;
        // 8008a764..8008a7e0: message 3 phase 1. Message 2 starts phase 0x28 and message 6 counts the members back in +0x58,
        // which only phase 0x2a sets (8008b0c0): that chain begins at the leader Gear's phase 0x20 (8008d158), which no pad read
        // reaches (80090c68 returns 0, 1 or 3).
        switch (_message)
        {
            case 0: break;
            case 3: State = 1; _message = 0; break;
            default: throw new NotSupportedException($"Player task message {_message} (8008a764..8008a7e0: 2 starts phase 0x28, 6 counts in +0x58, which only phase 0x2a sets at 8008b0c0; that chain starts at the leader Gear's phase 0x20, 8008d158, which no pad read reaches) is not converted.");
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
                var ship = (WorldMapShip)_target!;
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
                if (((WorldMapShip)_target!).Send(4)) { Hidden = true; State = 2; Emitters?.Invoke(false, X, 0, Z, Heading); }
                return false;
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
            // 8008a874..8008a8a4: the Yggdrasil's cylinder starts the re-board (phase 8); any other owner becomes task 4 and
            // phase 0x10 walks the party to its Gears (8008ae44..8008af58).
            if (cylinders.Owner != 7) throw new NotSupportedException($"Circle on foot at the cylinder of task {cylinders.Owner}: 8008a894 names task 4 and phase 0x10 (8008ae44..8008af58) walks the party into its parked Gears, which is not converted.");
            State = 8; cylinders.Count = 0; Hidden = false; return false;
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
