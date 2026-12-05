// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>What the Gear tasks 4..6 read and write of the party beside their own record: the party count 8009c170, the
/// in-Gear bytes +0x22b1.. (read by 8008cf7c / 8008cf98, set by messages 4: 8008c8dc, 8008d71c), the slot's character
/// (8006f368 + slot, 0xff an empty slot: 8008cfc0 / 8008cfec), the party Gear tasks 5 and 6 and the leader's Gear task 4
/// (80097770 targets; 8008d9a8: task 4's +0x28 / +0x30) and the member tasks 2 and 3 (8008db7c).</summary>
public sealed record WorldMapGearParty(Func<int> Count, Func<int, bool> InGear, Action<int> Enter, Func<int, bool> Present,
    Func<int, WorldMapGearFollower?> Follower, Func<WorldMapGear?> LeaderGear, Func<int, WorldMapPartyMember?> Member);

/// <summary>The leader's Gear task's messages (8008c87c..8008c92c) and the walk to the Gears (phases 0x10..0x12,
/// 8008cf34..8008d018): message 3 starts the walk out of the hull (phase 0x30); message 4 (the leader at its Gear, player task
/// phase 0xf, 8008ae18) puts slot 0 in its Gear (in-Gear byte 1, +0x58 = 1) and starts phase 0x10, which waits for the present
/// slots to sit in their Gears and then sends the party Gears message 5 (5, then 6); message 7 (a party Gear back at it,
/// 8008da64) counts +0x58 up and at the party count ends the walk: phase 1, travel mode 2, the cylinder list emptied
/// (8008c904..8008c91c). Message 8 starts the vanish (phase 0x18). Any other message stays pending.</summary>
public sealed partial class WorldMapGear : IWorldMapTaskTarget
{
    /// <summary>The party links the walk to the Gears reads, bound by the map's owner.</summary>
    public WorldMapGearParty? Party { get; set; }
    /// <summary>+0x58: the riders message 7 has counted since message 4 set it to 1.</summary>
    public int Count { get; private set; }
    /// <summary>The frame message 7 counted the last party Gear in (8008c904..8008c91c: travel mode 2).</summary>
    public bool Gathered { get; private set; }

    /// <summary>80097770 from a task of the party (player task phase 0xf: message 4; party Gear phase 0x12: message 7).</summary>
    bool IWorldMapTaskTarget.Send(int message)
    {
        if (_message != 0) return false;
        _message = message; return true;
    }

    /// <summary>The descent's message 3 (8008f904..8008f974): the Gear task aboard (phase 2, hidden on the hull) takes it at its
    /// next update.</summary>
    public static WorldMapGear Aboard(WorldMapPackage map, WorldMapControlRules rules, WorldMapShip ship, WorldMapPartyTrail trail, int y = 0)
    {
        if (ship.State != 1 || ship.DisembarkHeading < 0) throw new InvalidOperationException("A map Gear leaves only a parked Yggdrasil.");
        return new(ship, trail, map, rules) { State = 2, Hidden = true, X = ship.X, Y = y, Z = ship.Z, Heading = ship.Heading };
    }

    /// <summary>The ship's message 3 (8008f90c): the walk-out (phase 0x30, the saved ship cells and the ship's +0x78) starts at
    /// the Gear's next update.</summary>
    public bool SendDescent() => ((IWorldMapTaskTarget)this).Send(3);

    private WorldMapGearParty Links => Party ?? throw new InvalidOperationException("The leader's Gear task has no party links.");

    private void TakeMessage()
    {
        Gathered = false;
        switch (_message)
        {
            case 3: State = 0x30; _message = 0; break;
            case 4: State = 0x10; _message = 0; Count = 1; Links.Enter(0); break;
            case 7:
                _message = 0; Count++;
                if (Count == Links.Count()) { State = 1; Gathered = true; Cylinders.Count = 0; }
                break;
            case 8: State = 0x18; _message = 0; break;
            default: break;
        }
    }

    /// <summary>Phases 0x10..0x12 and 0x40; true when the frame was one of them.</summary>
    private bool PartyPhase()
    {
        switch (State)
        {
            case 0x10:
                // 8008cf34..8008cfbc: party count 1 -> phase 1; 2 -> on once slot 1 sits in its Gear; 3 -> once slots 1 and 2 do.
                switch (Links.Count())
                {
                    case 1: State = 1; break;
                    case 2: if (Links.InGear(1)) State = 0x11; break;
                    case 3: if (Links.InGear(1) && Links.InGear(2)) State = 0x11; break;
                }
                return true;
            case 0x11 or 0x12:
            {
                // 8008cfc0 / 8008cfec: message 5 to party Gear task 5, then 6 (an empty slot is passed), retried until taken.
                int slot = State - 0x10;
                if (Links.Present(slot) && !((IWorldMapTaskTarget)(Links.Follower(slot) ?? throw new InvalidOperationException($"Party slot {slot} has no Gear task to call in."))).Send(5)) return true;
                State = State == 0x11 ? 0x12 : 0x40; return true;
            }
            case 0x40: return true;
            default: return false;
        }
    }
}

/// <summary>A party Gear's messages beyond the re-board's (8008d6a4..8008d74c): message 2 starts the step out (phases
/// 0x20..0x22, 8008db58..8008dbb4: animation 0, velocity cleared; message 2 to its member, task slot - 3, whose +6 becomes this
/// task; then phase 0), 3 the walk out of the hull (0x30), 4 puts the slot in its Gear (in-Gear byte 1, phase 0x40, 8008d704),
/// 5 the walk to the leader's Gear (phases 0x10..0x12, 8008d99c..8008da78: aim at task 4's +0x28 / +0x30, walk 8008bec8,
/// then message 7 to task 4 and phase 1). Messages 6 and 7 stay pending.</summary>
public sealed partial class WorldMapGearFollower : IWorldMapTaskTarget
{
    public WorldMapGearParty? Party { get; set; }
    private WorldMapGearParty Links => Party ?? throw new InvalidOperationException($"Party Gear task {Task} has no party links.");
    private int Slot => Task - 4;

    /// <summary>80097770 from a task of the party (the member's phase 0xa: message 4; the leader's Gear's phase 0x11 / 0x12:
    /// message 5).</summary>
    bool IWorldMapTaskTarget.Send(int message)
    {
        if (_message != 0) return false;
        _message = message; return true;
    }

    /// <summary>The descent's message 3 (8008f938 / 8008f968): the party Gear aboard (phase 2) takes it at its next update.</summary>
    public static WorldMapGearFollower Aboard(WorldMapControlRules rules, WorldMapShip ship, WorldMapPartyTrail trail, int task, int? spacing, int pose = 0)
    {
        var follower = new WorldMapGearFollower(rules, ship, trail, task, spacing) { State = 2, Hidden = true, Pose = pose };
        follower.StandAboard(ship); follower._message = 3;
        return follower;
    }

    private void TakeMessage()
    {
        switch (_message)
        {
            case 1: State = 8; break;
            case 2: State = 0x20; break;
            case 3: State = 0x30; break;
            case 4: State = 0x40; Links.Enter(Slot); break;
            case 5: State = 0x10; break;
            case 8: State = 0x18; break;
            default: return;   // none, or 6 / 7: 8008d74c keeps the message pending
        }
        _message = 0;
    }

    private bool PartyPhase()
    {
        switch (State)
        {
            case 0x10:
            {
                // 8008d99c..8008da3c: aim at task 4 (ratan2 + 0x400), the target task 4's place in map units, animation 1; then the
                // first walk step in the same frame.
                var gear = Links.LeaderGear() ?? throw new InvalidOperationException("Message 5 walks to a leader's Gear task that does not live.");
                (Heading, _vx, _vz) = WorldMapGear.Aim(_rules, X, Z, gear.X, gear.Z);
                _targetX = gear.X >> 12; _targetZ = gear.Z >> 12; Pose = 1; State = 0x11;
                goto case 0x11;
            }
            case 0x11:
            {
                // 8008da40: 8008bec8 at +0x4a; reached -> phase 0x12.
                int x = X, z = Z; bool reached = WorldMapGear.Walk(_rules, _rules.GearSpeed, ref x, ref z, _vx, _vz, _targetX, _targetZ); X = x; Z = z;
                if (reached) State = 0x12;
                return true;
            }
            case 0x12:
                // 8008da60: message 7 to task 4; taken -> phase 1.
                if (((IWorldMapTaskTarget)(Links.LeaderGear() ?? throw new InvalidOperationException("A party Gear reports to a leader's Gear task that does not live."))).Send(7)) State = 1;
                return true;
            case 0x20:
                // 8008db58: animation 0, the velocity cleared.
                Pose = 0; _vx = _vz = 0; State = 0x21; return true;
            case 0x21:
            {
                // 8008db7c: message 2 to the member (task slot - 3); taken -> its +6 is this task, phase 0x22.
                var member = Links.Member(Slot) ?? throw new InvalidOperationException($"Party slot {Slot} has no member task to step out.");
                if (member.Send(2)) { member.Target = this; State = 0x22; }
                return true;
            }
            case 0x22: State = 0; return true;
            case 0x40: return true;
            default: return false;
        }
    }
}
