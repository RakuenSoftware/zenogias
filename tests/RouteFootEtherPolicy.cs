using System;
using Xeno.Combat;
using Wol.Engine.Combat;

namespace Xeno.Tests;

/// <summary>Alternate a foot member's offensive turns, remembering only committed casts and visible hit numbers.</summary>
public sealed class RouteFootEtherPolicy
{
    private readonly int[] _offensiveTurns = new int[3];
    private readonly int[,] _ineffective = new int[3,16];
    private readonly long[] _serial = new long[BattleState.SlotCount];
    private BattleEncounter? _encounter;
    private int _armedSlot = -1, _armedAbility, _armedRecord, _castSlot = -1, _castAbility, _castMask;
    private long _cast;
    private bool _positive;
    private int _castPeak = -1, _castTarget = -1, _castVersion;
    private RouteFootDamageComparison _comparison = new();
    private int _physicalSlot = -1, _physicalTarget, _physicalVersion, _physicalPeak, _physicalRecord;
    private long _physicalQueue;

    public void PreparePhysicalPlan(int slot, CharacterState actor, int learned, int ap, ReadOnlySpan<int> inputs) => _comparison.Prepare(slot, actor, learned, ap, inputs);
    public bool TryOffense(int slot, int target, int ability) => _comparison.Allow(slot, target, ability, _offensiveTurns[slot]);
    private static int SingleTarget(int mask)
    {
        if ((mask & 7) != 0 || mask == 0 || (mask & (mask - 1)) != 0) return -1;
        for (int target = 3; target < BattleState.SlotCount; target++) if (mask == 1 << target) return target;
        return -1;
    }
    private static bool SingleOwnedResult(BattleEncounter encounter)
    {
        var playback = encounter.State.Queue.Playback;
        int results = 0;
        for (int i = 0; i < playback.Count; i++)
        {
            ref readonly var action = ref playback.Planned(i);
            // A native reaction may add a pure wait after the owned hit (e.g. original Ramsus nonstance).
            // It contributes no result or state change. Foreign hits/draws and other control effects remain excluded.
            if (action.Owner != 0 && action.Kind != BattleActionKind.Delay) return false;
            if (action.Kind is not (BattleActionKind.Attack or BattleActionKind.Approach or BattleActionKind.Relocate or BattleActionKind.Return or BattleActionKind.Delay)) return false;
            if (action.Kind == BattleActionKind.Attack) results++;
        }
        return results == 1;
    }

    public bool EtherTurn(int slot) => ++_offensiveTurns[slot] % 2 == 0;
    public bool Allowed(int slot, int ability) => _ineffective[slot,ability] < 2;
    public void Completed(int slot, int ability, bool positive) => _ineffective[slot,ability] = positive ? 0 : _ineffective[slot,ability] + 1;
    public static bool Affordable(long ep, int cost, int healingReserve) => cost >= 0 && ep >= cost + healingReserve;
    public static bool OpponentMask(int mask) => mask != 0 && (mask & ~(((1 << BattleState.SlotCount) - 1) & ~7)) == 0;
    public static bool ValidTarget(int target, int mask) => target is >=3 and <BattleState.SlotCount && OpponentMask(mask) && (mask & (1 << target)) != 0;
    /// <summary>Native enemy-first selectors: enemy-only, or both-side SINGLE targeting; self/revival and mixed groups cannot be offensive.</summary>
    public static bool OpponentSelectable(int descriptor) => (descriptor & 0xf000) == 0x1000 || (descriptor & 0xf007) == 0x3000;

    public void Disarm() => _armedSlot = -1;
    public void Arm(int slot, int ability, int record) { _armedSlot = slot; _armedAbility = ability; _armedRecord = record; }
    public void Observe(BattleEncounter encounter)
    {
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; Array.Clear(_offensiveTurns); Array.Clear(_ineffective); Array.Clear(_serial);
            _armedSlot = _castSlot = _physicalSlot = -1; _comparison = new();
        }
        var queue = encounter.State.Queue;
        var playback = queue.Playback;
        if (_physicalSlot < 0 && queue.Actor is { Slot: >=0 and <3, Mounted: false } physical &&
            queue.Program == BattleProgram.PlayerAttack && queue.Completed < queue.Running && playback.Phase == SequencePhase.Playing &&
            playback.Current.Kind == BattleActionKind.Attack && playback.Current.Owner == 0 && playback.Planned(playback.Count - 1).Kind == BattleActionKind.Return &&
            SingleTarget(playback.Current.TargetMask) is >=3 and var target && SingleOwnedResult(encounter))
        {
            _physicalSlot = physical.Slot; _physicalTarget = target; _physicalQueue = queue.Running;
            _physicalVersion = _comparison.Version(physical.Slot, physical.Character); _physicalPeak = -1; _physicalRecord = playback.Current.DamageRecord;
        }
        if (_castSlot < 0 && queue.Actor?.Slot == _armedSlot && queue.Program == BattleProgram.PlayerTechnique &&
            queue.Playback.Phase == SequencePhase.Playing && queue.Playback.Current.Kind == BattleActionKind.Attack &&
            queue.Playback.Current.DamageRecord == _armedRecord)
        {
            if (!OpponentMask(queue.Playback.Current.TargetMask)) throw new InvalidOperationException("Offensive Ether committed a non-opponent target mask.");
            _castSlot = _armedSlot; _castAbility = _armedAbility; _castMask = queue.Playback.Current.TargetMask; _cast = queue.Running; _positive = false; _armedSlot = -1;
            _castTarget = SingleTarget(_castMask); _castPeak = -1; _castVersion = _comparison.Version(_castSlot, queue.Actor!.Character);
            if (_castTarget >= 3 && _castVersion > 0 && SingleOwnedResult(encounter)) _comparison.Trial(_castSlot, _castTarget, _castAbility, _offensiveTurns[_castSlot]);
            else _castTarget = -1;
        }
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            ref readonly var popup = ref encounter.State.Displays[slot];
            if (popup.Serial <= _serial[slot]) continue;
            _serial[slot] = popup.Serial;
            if (_physicalSlot >= 0 && queue.Running == _physicalQueue && queue.Program == BattleProgram.PlayerAttack &&
                queue.Actor?.Slot == _physicalSlot && slot == _physicalTarget && popup.Kind is 0 or 5 && popup.Amount >= 0)
                _physicalPeak = Math.Max(_physicalPeak, popup.Amount);
            if (_castSlot >= 0 && queue.Running == _cast && queue.Actor?.Slot == _castSlot &&
                queue.Program == BattleProgram.PlayerTechnique && (_castMask & (1 << slot)) != 0 && (popup.Kind is 0 or 5) && popup.Amount >= 0)
            { _positive |= popup.Amount > 0; if (slot == _castTarget) _castPeak = Math.Max(_castPeak, popup.Amount); }
        }
        if (_physicalSlot >= 0 && queue.Completed >= _physicalQueue)
        {
            _comparison.Physical(_physicalSlot, _physicalTarget, _physicalVersion, _physicalPeak, _physicalRecord); _physicalSlot = -1;
        }
        if (_castSlot >= 0 && queue.Completed >= _cast)
        {
            Completed(_castSlot, _castAbility, _positive);
            if (_castTarget >= 3) _comparison.Cast(_castSlot, _castTarget, _castAbility, _castVersion, _castPeak);
            _castSlot = -1;
        }
    }
}
