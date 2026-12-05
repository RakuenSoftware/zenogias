// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;

namespace Xeno.Battle;

/// <summary>
/// The end of an action list: its ff record (800b9564 table 80070a48 -> 800b95c8) and the action driver's end (800b8ebc).
/// <list type="number">
/// <item>ff: the actor's cycle callback clears (80021bf8(actor, 0)) and the defeated fall (800c0314) runs. When somebody fell
/// the record reader takes the return's path (800b9658): an actor at home is done (800b9b30), else it walks home with
/// animation 4 and the callback 800b9b30; then ff is read again. When nobody fell, an actor whose program has ended (+a8 end
/// state bits 28..29 clear) and that is not hidden (record +7) plays its stance +b0 (800b95f0..800b9644).</item>
/// <item>A return (fe) sets driver state 5 (800b9694); its callback 800b9b30 copies the state to +49, and the driver's frame
/// (800ba1dc) plays the actor's stance unless hidden, resets its facing (800baeb8) and sets state 0ah, which
/// ends the driver (800ba2d4 -> 800b8ebc): 800c0314 again, then the battle frames run until the sprites settle (800c0564).
/// Without a return the driver stays in state 4 reading the ff record.</item>
/// </list>
/// 800c0314: the slots of 800c48e8 (the last evaluation's defeated mask) not yet in 800d2e54 (800beeb4 lists their sprites
/// and aims them at the actor 800c3e1c); a slot in 800c3608 (an action record drew its fall) is dropped; the others' wait
/// +9e clears, an on-foot sprite not lying dead starts 15h (a Gear falls through its controller, 800bee2c(slot, slot, 15h) and
/// +38 = 1), its bit joins 800d2e54; the frames run while a listed sprite's wait +9e is set.
/// </summary>
public sealed partial class BattlePlayback
{
    private int _closeStep;
    // Successful ff/fe close is performed once while the driver continues waiting for counted effects.
    private bool _sequenceClosed;
    private bool _sequenceEndsDriver;
    private bool _closeReturned;
    private readonly List<BattleEffectTask> _falling = new();
    /// <summary>s3 of 800c0314: a defeated Gear fell in this pass (its wait is 800b136c).</summary>
    private bool _gearFell;

    /// <summary>800c0314's start: the newly defeated sprites fall; returns how many.</summary>
    private int Falls()
    {
        var state = _encounter.State; _falling.Clear();
        int mask = state.DefeatedMask & ~Mask800d2e54, count = 0;
        for (int slot = BattleState.SlotCount - 1; slot >= 0; slot--)
        {
            if ((mask >> slot & 1) == 0 || Bodies[slot] is not { } sprite) continue;
            if (Vm.Actor != null) sprite.Target = Vm.Actor;   // 800beeb4: +74 = 800c3e1c
            if ((DefeatedPoses >> slot & 1) != 0) continue;
            sprite.Wait = 0;
            if (state[slot].Mounted)
            {
                // 800c03fc..800c0444: a defeated Gear falls through its controller: 800d3368[slot] +38 = 1, then
                // 800bee2c(slot, slot, 15h) -> 800aa320 (the slot is passed as the mask too); 800c052c then waits in
                // 800b136c until no controller holds +38 (Falling below).
                var gears = Gears ?? throw new BattleEffectException($"800c0314: the defeated Gear of slot {slot} falls with no Gear controllers (800d3368).");
                (gears.Gear(slot) ?? throw new BattleEffectException($"800c0314: the defeated Gear of slot {slot} has no controller (800d3368).")).Set8(0x38, 1);
                gears.Animate(slot, slot, 0x15);
                _gearFell = true; count++;
                Mask800d2e54 |= 1 << slot;
                continue;
            }
            if ((sbyte)sprite.U8(0xaf) != 0x15) Vm.StartAnimation(sprite, 0x15);
            _falling.Add(sprite); count++;
            Mask800d2e54 |= 1 << slot;
        }
        return count;
    }

    /// <summary>800c0314's wait: a falling sprite's wait +9e is still set.</summary>
    private bool Falling()
    {
        foreach (var sprite in _falling) if (sprite.Primary != null && sprite.Wait != 0) return true;
        // 800c0524..800c052c: after a Gear fell, 800b136c runs the frames while any controller (800d3368, 0..0ah) holds +38.
        if (_gearFell && Gears != null)
        {
            for (int slot = 0; slot < 0xb; slot++) if (Gears.Controllers[slot] is { } c && c.U8(0x38) != 0) return true;
            _gearFell = false;
        }
        _falling.Clear();
        return false;
    }

    /// <summary>Steps the end of the current action one battle frame; true once the playback may acknowledge it.</summary>
    private bool CloseSequence(BattleActionKind kind)
    {
        var state = _encounter.State;
        var actor = state.Queue.Actor ?? throw new InvalidOperationException("The action list ends with no acting combatant.");
        var task = actor.Mounted ? null : Sprites[actor.Slot];
        while (true)
        {
            switch (_closeStep)
            {
                case 0:
                    if (kind == BattleActionKind.Return) { _closeStep = 6; continue; }   // fe ended: driver state 5
                    if (task != null) task.Cycle = null;   // ff 800b95c8
                    _closeStep = Falls() > 0 ? 1 : 3;
                    continue;
                case 1:   // 800c0314's wait, then the return's path 800b9658 (driver state 5, 800b9694)
                    if (Falling()) return false;
                    if (task == null)
                    {
                        // Mounted, the return path is the Gear action player's fe (jump table 80070a80 -> 800b9d8c):
                        // 800bee2c(slot, record +14e, 4) starts the Gear's return and driver state 0ah ends the driver.
                        var current = state.Queue.Playback.Current;
                        (Gears ?? throw new BattleEffectException($"800b9d8c: mounted slot {actor.Slot} returns with no Gear controllers (800d3368).")).StartAction(actor.Slot, 4, current.TargetMask != 0 ? current.TargetMask : 1 << current.Target);
                        // As Begin's record fe: the driver does not wait for the return program (800b8ebc ends on pending tasks).
                        _gearAction = false;
                        _closeStep = 6; continue;
                    }
                    var (hx, hz) = Home(actor.Slot);
                    if (task.S16(2) == (short)hx && task.S16(0xa) == (short)hz) { _closeStep = 6; continue; }   // 800b96e4 -> 800b9b30
                    BattleEffectVm.SetDestination(task, hx, 0, hz);
                    _closeReturned = false;
                    task.Cycle = ended => { if (ReferenceEquals(ended, task)) _closeReturned = true; };   // 800b9b30
                    Vm.StartAnimation(task, 4); Drawings++;
                    _closeStep = 2;
                    return false;
                case 2:
                    if (!_closeReturned) return false;
                    _closeStep = 6;
                    continue;
                case 3:   // 800b95f0..800b9644: the stance of an actor whose program ended; the driver stays (state 4)
                    if (task != null && (task.VmWord >> 28 & 3) == 0 && !actor.Hidden) Vm.StartAnimation(task, task.S8(0xb0));
                    _closeStep = 0;
                    return true;
                case 6:   // 800ba1dc (driver state 5): the stance unless hidden, the facing 800baeb8; state 0ah -> 800b8ebc
                    _sequenceEndsDriver = true;
                    if (task != null)
                    {
                        task.Cycle = null;
                        if (!actor.Hidden) Vm.StartAnimation(task, task.S8(0xb0));
                        Face(actor.Slot);
                    }
                    EnterFullDriverEnd(); // B8EBC header clears before 800b8f1c falls and all end waits.
                    Falls();   // 800b8f1c
                    _closeStep = 4;
                    continue;
                case 4:
                    if (Falling()) return false;
                    _closeStep = 5;
                    continue;
                case 5:
                    // Full caller waits pending tasks first, then performs 800b8f4c pose settlement.
                    _closeStep = 0;
                    return true;
                default: throw new InvalidOperationException($"Action list close step {_closeStep}.");
            }
        }
    }
}
