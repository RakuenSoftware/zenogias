using System;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Bounded caution after an enemy visibly names a default pose without attacking in its own turn.</summary>
public sealed class RouteFootGuardPolicy
{
    private const int GuardBudget = 4;
    private readonly CharacterState?[] _identities = new CharacterState?[BattleState.SlotCount];
    private readonly bool[] _caution = new bool[BattleState.SlotCount];
    private readonly int[] _remaining = new int[BattleState.SlotCount];
    private BattleEncounter? _encounter;
    private BattlePresentedAction _pending;
    private long _lastQueue;

    public bool AvoidPhysical(int target) => target is >= 3 and < BattleState.SlotCount && _caution[target] && _remaining[target] > 0;
    /// <summary>Called once after the ordinary Defend command actually completes, never for an intent or button retry.</summary>
    public void GuardAttempted(int target) { if (AvoidPhysical(target)) _remaining[target]--; }

    public void Observe(BattleEncounter encounter, in BattlePresentedAction presented)
    {
        Refresh(encounter);
        // The last aggregate can acquire its final flags in the same frame its queue completes.
        if (_pending.QueueId > 0 && presented.QueueId == _pending.QueueId && SameActor(presented, _pending))
            _pending = presented;
        Finish(encounter);
        if (presented.QueueId <= _lastQueue || presented.QueueId <= 0 || _pending.QueueId > 0 || !CurrentActor(encounter, presented)) return;
        _lastQueue = presented.QueueId;
        if (!CurrentEnemy(encounter, presented)) return;
        _pending = presented;
        Finish(encounter);
    }

    private void Refresh(BattleEncounter encounter)
    {
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; Array.Clear(_identities); Array.Clear(_caution); Array.Clear(_remaining);
            _pending = default; _lastQueue = 0;
        }
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            var identity = encounter.State[slot].Filled ? encounter.State[slot].Character : null;
            if (ReferenceEquals(identity, _identities[slot])) continue;
            _identities[slot] = identity; _caution[slot] = false; _remaining[slot] = 0;
        }
    }

    private static bool SameActor(in BattlePresentedAction a, in BattlePresentedAction b) =>
        a.ActorSlot == b.ActorSlot && a.Program == b.Program && ReferenceEquals(a.Actor, b.Actor);
    private static bool CurrentActor(BattleEncounter encounter, in BattlePresentedAction action) =>
        action.ActorSlot is >= 0 and < BattleState.SlotCount && action.Actor != null && encounter.State[action.ActorSlot].Filled &&
        ReferenceEquals(action.Actor, encounter.State[action.ActorSlot].Character);
    private bool CurrentEnemy(BattleEncounter encounter, in BattlePresentedAction action) =>
        action.Program == BattleProgram.Turn && action.ActorSlot is >= 3 and < BattleState.SlotCount &&
        action.Actor != null && ReferenceEquals(action.Actor, _identities[action.ActorSlot]) && !encounter.State[action.ActorSlot].Mounted;

    private void Finish(BattleEncounter encounter)
    {
        if (_pending.QueueId <= 0 || encounter.State.Queue.Completed < _pending.QueueId) return;
        var action = _pending; _pending = default;
        if (!CurrentEnemy(encounter, action)) return;
        int slot = action.ActorSlot;
        if (action.ActorAttackShown) { _caution[slot] = false; _remaining[slot] = 0; }
        else if (action.NameShown && action.PoseShown && !action.AttackShown && !_caution[slot])
        { _caution[slot] = true; _remaining[slot] = GuardBudget; }
        // Quiet turns and repeated named poses retain the same finite budget, including after it is exhausted.
    }
}
