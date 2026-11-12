using System;

namespace Xeno;

/// <summary>
/// A party member of slot 1 or 2 on the map (task 2: init 8008b2bc; task 3: init 8008bb40; both update 8008b644). On foot it
/// stands on the party trail <see cref="Spacing"/> records behind the cursor (8008b730..8008b82c): a record equal to its place
/// stands it (sprite animation 0, emitter group task + 0x2e stopped), another walks it (animation 1, 8008c1dc for that group
/// at its place before it moves on). While its slot rides (in-Gear byte set) it is hidden on its Gear task (8008b830). Phase 2
/// rides the Yggdrasil (8008b880), phase 3 waits (travel modes 4..6), phases 8..10 walk into the ship a re-board names
/// (message 1 from 8008cd5c: 8008b8bc..8008b964).
/// </summary>
public sealed class WorldMapPartyMember
{
    private readonly WorldMapControlRules _rules;
    private readonly WorldMapPartyTrail _trail;
    /// <summary>Party slot 1 or 2; the task is 1 + slot.</summary>
    public int Slot { get; }
    /// <summary>8008b7c0 / 8008b7ec / 8008b85c: the emitter group task + 0x2e.</summary>
    public int Group => 1 + Slot + 0x2e;
    public int X { get; private set; }
    public int Z { get; private set; }
    /// <summary>+0x48, the drawn heading.</summary>
    public int Heading { get; private set; }
    /// <summary>+0x5c: the heading the init read (+0x1824); the trail emitter's direction (8008c250).</summary>
    public int Direction { get; private set; }
    /// <summary>+0x20 (phase 0 runs phase 1's code, table 80070670).</summary>
    public int State { get; private set; } = 1;
    /// <summary>+0x24: not drawn.</summary>
    public bool Hidden { get; private set; }
    /// <summary>The sprite animation +0xaf: 0 standing, 1 walking.</summary>
    public int Pose { get; private set; }
    /// <summary>+0x58: the records behind the cursor (8008b3b4 0xf, 8008bc38 0x1e; 80075d4c copies its Gear's when the slot
    /// leaves the Gear).</summary>
    public int Spacing { get; set; }
    private int _message, _vx, _vz, _targetX, _targetZ;
    private WorldMapShip? _target;
    /// <summary>The emitter calls (group, moving, place x, y, z, direction): moving runs 8008c1dc, standing stops the group.</summary>
    public Action<int, bool, int, int, int, int>? Emitters { get; set; }
    private readonly Func<int, int, int> _ground;

    private WorldMapPartyMember(WorldMapControlRules rules, WorldMapPartyTrail trail, int slot, Func<int, int, int> ground)
    {
        _rules = rules; _trail = trail; Slot = slot; _ground = ground; Spacing = rules.WalkerSpacing[slot - 1];
    }

    /// <summary>8008b2bc / 8008bb40: an empty slot (id 0xff) ends the task (returns 3). Otherwise the member stands at the saved
    /// place (+0x1820, +0x1822) with the saved heading (+0x1824, also +0x5c), then by travel mode (tables 80070638 / 80070778):
    /// 1..3 on foot at the arrival place (8009c5ac) with the party heading (8009c584), or hidden in phase 1 when its slot rides;
    /// 4..6 hidden in phase 3; 7 hidden in phase 2. Modes 4..7 set the slot's in-Gear byte (8008b460..8008b478), which
    /// <paramref name="seat"/> receives.</summary>
    public static WorldMapPartyMember? Start(WorldMapPackage map, WorldMapControlRules rules, WorldMapPartyTrail trail, int slot, bool present, bool inGear, int travelMode, ReadOnlySpan<ushort> saved, WorldMapArrivalPlace arrival, out bool seat)
    {
        if (slot is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(slot), slot, "Tasks 2 and 3 are party slots 1 and 2.");
        map.Program.ExpectPartyMembers();
        seat = false;
        if (!present) return null;
        var member = new WorldMapPartyMember(rules, trail, slot, map.GroundHeight)
        {
            X = (short)saved[0] << 12, Z = (short)saved[1] << 12, Heading = (short)saved[2], Direction = (short)saved[2],
        };
        switch (travelMode)
        {
            case 1 or 2 or 3:
                if (inGear) { member.Hidden = true; member.State = 1; }
                else { member.X = arrival.X; member.Z = arrival.Z; member.Heading = (short)arrival.Heading; }
                break;
            case 4 or 5 or 6: member.State = 3; member.Hidden = true; seat = true; break;
            case 7: member.State = 2; member.Hidden = true; seat = true; break;
            default: break;
        }
        return member;
    }

    /// <summary>80097770: a message is taken only while none is pending.</summary>
    public bool Send(int message)
    {
        if (_message != 0) return false;
        _message = message; return true;
    }

    /// <summary>+6: the task message 1 walks it into (8008cd80 / 8008ce08 write it whether or not the message was taken).</summary>
    public WorldMapShip? Target { set => _target = value; }

    /// <summary>One update (8008b644). <paramref name="inGear"/> is the slot's in-Gear byte, <paramref name="gear"/> the place
    /// and heading of the slot's Gear task (task 4 + slot), <paramref name="ship"/> the Yggdrasil (task 7).</summary>
    public void Frame(bool inGear, (int X, int Z, int Heading)? gear, WorldMapShip? ship)
    {
        // 8008b678..8008b6e8: messages 1 (walk into +6), 3 (phase 1); 2 and 5 start the walks of phases 0x28 and 0x30.
        switch (_message)
        {
            case 0: break;
            case 1: State = 8; _message = 0; break;
            case 3: State = 1; _message = 0; break;
            case 2 or 5: throw new NotSupportedException($"Party member task {1 + Slot} message {_message} (8008b6d8 / 8008b6b4: phases 0x28..0x2a leave the Gear at its saved place, 0x30..0x32 walk to task 1 and send it message 6) is not converted.");
            default: break;   // 8008b6ec: any other message stays pending
        }
        switch (State)
        {
            case 0 or 1:
                if (inGear)
                {
                    // 8008b830..8008b874: hidden on its Gear task, the trail group stopped.
                    var (gx, gz, gh) = gear ?? throw new InvalidOperationException($"Party slot {Slot} rides a Gear task that does not live.");
                    X = gx; Z = gz; Heading = gh; Hidden = true; Emitters?.Invoke(Group, false, X, 0, Z, Direction);
                }
                else
                {
                    var (rx, rz, rh) = _trail.Behind(Spacing);
                    if (rx == X && rz == Z) { if (Pose != 0) { Pose = 0; Emitters?.Invoke(Group, false, X, 0, Z, Direction); } }
                    else { Pose = 1; Emitters?.Invoke(Group, true, X, _ground(X, Z), Z, Direction); }
                    X = rx; Z = rz; Heading = rh; Hidden = false;
                }
                return;
            case 2:
            {
                // 8008b880: aboard, the ship's place and heading (task 7 runs after it).
                var aboard = ship ?? throw new InvalidOperationException("A party member aboard has no ship.");
                X = aboard.X; Z = aboard.Z; Heading = aboard.Heading; return;
            }
            case 3: return;
            case 8:
            {
                // 8008b8bc: aim at the named task (800941c4), walk animation, then phase 9 in the same frame.
                var target = _target ?? throw new InvalidOperationException($"Party member task {1 + Slot} was sent in with no target.");
                (Heading, _vx, _vz) = WorldMapGear.Aim(_rules, X, Z, target.X, target.Z);
                _targetX = target.X >> 12; _targetZ = target.Z >> 12; Pose = 1; State = 9;
                goto case 9;
            }
            case 9:
            {
                // 8008b904: 8008bec8 at +0x4a; reached -> phase 10; the trail emitter at the new place.
                int x = X, z = Z; bool reached = WorldMapGear.Walk(_rules, _rules.WalkerSpeed, ref x, ref z, _vx, _vz, _targetX, _targetZ); X = x; Z = z;
                if (reached) State = 0xa;
                Emitters?.Invoke(Group, true, X, _ground(X, Z), Z, Direction);
                return;
            }
            case 0xa:
                // 8008b93c: message 4 to the named task; taken -> hidden, phase 2, group stopped.
                if (_target!.Send(4)) { Hidden = true; State = 2; Emitters?.Invoke(Group, false, X, 0, Z, Direction); }
                return;
            default: throw new InvalidOperationException($"Party member state {State:x} is not converted.");
        }
    }

    /// <summary>8008b498 / 8008bd1c, the resume routines after a battle (registered by 800727a4 / 800727b4): the sprite is made
    /// again at animation 0; nothing else changes and the update does not run that frame.</summary>
    public void Resume() => Pose = 0;

    /// <summary>80075d4c for a slot that left its Gear: the member stands at its Gear task's place with its +0x58.</summary>
    public void Leave(int x, int z, int spacing) { X = x; Z = z; Spacing = spacing; }
}
