// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    private int _boardingSlot=-1;
    /// <summary>The party slot whose Gear call (800826cc) is drawing, or -1.</summary>
    public int BoardingSlot=>_boardingSlot;
    /// <summary>800baf48(slot), the presenter's boarding drawing, called once per battle frame while a Gear call runs; true
    /// once it has returned. Null without a drawing (the call then ends at once).</summary>
    public Func<int,bool>? BoardingDrawing { get; set; }

    /// <summary>
    /// The battle command 800826cc(slot), for the command phase's Gear page (menu 0ah, 80080888 -> 80082820 on a confirm,
    /// codes 4/6/7 -> 80082854) and the automatic turn's command 4 (80081098) alike: the rules place the Gear and clear the
    /// pilot (<see cref="CombatOperation.PrepareBoarding"/>: 80088490, 8009aefc); the drawing 800baf48 runs
    /// (<see cref="BoardingDrawing"/>) while the battle loop waits inside the command; then <see cref="FinishBoarding"/>.
    /// </summary>
    private CommandResult CallGear(BattleParticipant actor)
    {
        if (_boardingSlot>=0) return new(false,$"800826cc: slot {actor.Slot} calls its Gear while slot {_boardingSlot}'s call is still drawing.");
        var prepared=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.PrepareBoarding,actor));if (!prepared.Succeeded) return prepared;
        State.Controls.Ready=false;_boardingSlot=actor.Slot;return CommandResult.Success;
    }

    /// <summary>One battle frame of the running Gear call; true once it has ended. After the drawing, 800826cc: entity +15ah
    /// |= 80h, 800883ac(slot) leaves the on-foot row, 800d32a1 + slot*8 = 2 and the battle record's mounted byte
    /// 800c3eb8 = 1 (<see cref="BattleState.Boarded"/>); the party slot whose character is this one gets its field mount
    /// byte (8006f8e5 + party slot, 80082788..80082808); and the command phase closes (+2deh = 1, 8008285c / 800810ac).
    /// The field byte is written unless the body byte 80059179 (<see cref="XenoWorld.GearBodyByte"/>) is set.</summary>
    private bool FinishBoarding()
    {
        int slot=_boardingSlot;
        if (BoardingDrawing is { } drawing && !drawing(slot)) return false;
        _boardingSlot=-1;
        State.Boarded(slot);
        MountInField(World,State[slot].Character);
        State.Cycle.Completed=State.Cycle.Requested;
        return true;
    }

    /// <summary>80082788..80082808: each party slot (8006f368 + n) holding the boarded character gets its field mount byte
    /// (8006f8e5 + n = 1), unless the body byte 80059179 (<see cref="XenoWorld.GearBodyByte"/>, 800827e0) is set.</summary>
    public static void MountInField(XenoWorld world,CharacterState character)
    {
        if (world.GearBodyByte != 0) return;
        for (int party=0;party<3;party++) if (world.PartyRecord(party) is { } member && ReferenceEquals(member,character)) member.Mounted=true;
    }

    /// <summary>The Gear page's confirm (80082820 codes 4, 6, 7 -> 80082854): the Gear call, which closes the command phase.</summary>
    public bool CallGear()
    {
        if (!PlayerCanAct || !State.Controls.Ready || !State.Controls.GearCommand || State.FormationCommitted) return false;
        var actor=State[State.Cycle.Slot];if (actor.Mounted || actor.Character.Gear.Id<0) return false;
        var called=CallGear(actor);if (!called.Succeeded) throw new InvalidOperationException(called.Error);
        return true;
    }
}
