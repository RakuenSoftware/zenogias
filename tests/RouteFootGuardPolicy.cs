// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Bounded caution and one physical opening after actually presented enemy stance/recovery turns.</summary>
public sealed class RouteFootGuardPolicy
{
    private const int QuietTurnBudget = 4;
    private readonly CharacterState?[] _identities = new CharacterState?[BattleState.SlotCount];
    private readonly bool[] _caution = new bool[BattleState.SlotCount], _opening = new bool[BattleState.SlotCount];
    private readonly int[] _remaining = new int[BattleState.SlotCount];
    private BattleEncounter? _encounter;
    private BattlePresentedAction _pending;
    private long _lastQueue, _finishedQueue;

    public bool AvoidPhysical(int target) => EnemySlot(target) && _caution[target] && _remaining[target] > 0;
    public bool RecoveryOpening(int target) => EnemySlot(target) && _opening[target];
    /// <summary>Consume only after a real PlayerAttack commitment for this same target identity, never for an intent.</summary>
    public void PhysicalCommitted(int target, CharacterState identity)
    {
        if (RecoveryOpening(target) && ReferenceEquals(identity, _identities[target]) && _encounter is { } encounter &&
            encounter.State[target].Filled && ReferenceEquals(identity, encounter.State[target].Character)) _opening[target] = false;
    }

    public void Observe(BattleEncounter encounter, in BattlePresentedAction presented)
    {
        Refresh(encounter);
        // Merge the genuine final aggregate before considering its completed-queue fallback.
        if (_pending.QueueId > 0 && presented.QueueId == _pending.QueueId && SameActor(presented, _pending)) _pending = presented;
        FinishPending(encounter);
        if (presented.QueueId > _lastQueue && presented.QueueId > _finishedQueue && _pending.QueueId == 0 && CurrentActor(encounter, presented))
        {
            _lastQueue = presented.QueueId;
            if (CurrentEnemy(encounter, presented)) { _pending = presented; FinishPending(encounter); }
        }
        // Empty quiet turns have no presentation callback. Only an actually completed past own turn can consume
        // the bound; this fallback can never create caution or an opening without a genuinely presented cue.
        var queue = encounter.State.Queue;
        if (queue.Running > _finishedQueue && queue.Running > 0 && queue.Completed == queue.Running && queue.Actor is { Filled: true } actor)
        {
            var quiet = new BattlePresentedAction(queue.Running, queue.Program, actor.Slot, actor.Character, false, false, false, false, 0);
            _finishedQueue = queue.Running;
            if (CurrentEnemy(encounter, quiet)) Complete(quiet);
        }
    }

    private void Refresh(BattleEncounter encounter)
    {
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; Array.Clear(_identities); Array.Clear(_caution); Array.Clear(_opening); Array.Clear(_remaining);
            _pending = default; _lastQueue = _finishedQueue = 0;
        }
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            var identity = encounter.State[slot].Filled ? encounter.State[slot].Character : null;
            if (ReferenceEquals(identity, _identities[slot]) && !encounter.State[slot].Mounted) continue;
            _identities[slot] = identity; _caution[slot] = _opening[slot] = false; _remaining[slot] = 0;
        }
    }
    private static bool EnemySlot(int slot) => slot is >= 3 and < BattleState.SlotCount;
    private static bool SameActor(in BattlePresentedAction a, in BattlePresentedAction b) =>
        a.ActorSlot == b.ActorSlot && a.Program == b.Program && ReferenceEquals(a.Actor, b.Actor);
    private static bool CurrentActor(BattleEncounter encounter, in BattlePresentedAction action) =>
        action.ActorSlot is >= 0 and < BattleState.SlotCount && action.Actor != null && encounter.State[action.ActorSlot].Filled &&
        ReferenceEquals(action.Actor, encounter.State[action.ActorSlot].Character);
    private bool CurrentEnemy(BattleEncounter encounter, in BattlePresentedAction action) =>
        action.Program == BattleProgram.Turn && EnemySlot(action.ActorSlot) && action.Actor != null &&
        ReferenceEquals(action.Actor, _identities[action.ActorSlot]) && !encounter.State[action.ActorSlot].Mounted;

    private void FinishPending(BattleEncounter encounter)
    {
        if (_pending.QueueId <= 0 || encounter.State.Queue.Completed < _pending.QueueId) return;
        var action = _pending; _pending = default;
        if (action.QueueId <= _finishedQueue) return;
        _finishedQueue = action.QueueId;
        if (CurrentEnemy(encounter, action)) Complete(action);
    }
    private void Complete(in BattlePresentedAction action)
    {
        int slot = action.ActorSlot;
        if (action.ActorAttackShown)
        {
            if (_caution[slot]) _opening[slot] = true;
            _caution[slot] = false; _remaining[slot] = 0;
        }
        else if (!action.AttackShown)
        {
            if (_caution[slot]) { if (_remaining[slot] > 0) _remaining[slot]--; }
            else if (action.NameShown && action.PoseShown) { _caution[slot] = true; _remaining[slot] = QuietTurnBudget; }
            if (action.NameShown && action.PoseShown) _opening[slot] = false;
        }
        // Repeated named poses consume, rather than renew, the same finite enemy-turn budget.
    }
}
