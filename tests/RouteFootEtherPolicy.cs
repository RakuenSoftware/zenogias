// SPDX-License-Identifier: AGPL-3.0-only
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
    // Whole-turn visible totals (every damage popup on the opponents during the member's own turn): the last physical turn
    // and the last offensive cast, -1 before the first. A player compares the numbers each kind of turn put on the screen.
    private readonly long[] _physicalTotal = [-1, -1, -1], _etherTotal = [-1, -1, -1];
    private int _turnSlot = -1; private long _turnId, _turnSum; private bool _turnPhysical, _turnCast;
    // Each offensive Ether's best whole-cast total this battle (every damage number it drew on the opponents), -1 unseen;
    // an Ether one opponent absorbed is barred instead (Allowed). What a player remembers of each spell against this foe.
    private readonly long[,] _castBest = new long[3, 16];
    private long _castSum;
    // Each Ether's damage per opponent slot in its best cast, and the cast now drawing numbers.
    private readonly long[,,] _castFoe = new long[3, 16, BattleState.SlotCount];
    private readonly long[] _castFoeNow = new long[BattleState.SlotCount];
    /// <summary>What a seen Ether is worth against the aimed opponent: a single-target Ether its number, a group Ether its number
    /// on the aim plus half of what it drew on the other standing opponents (-1: not seen).</summary>
    public long CastValue(int slot, int ability, BattleState state, int aim, bool group)
    {
        long best = CastBest(slot, ability); if (best < 0) return -1;
        if (aim is < 3 or >= BattleState.SlotCount) return best;
        if (!group) { long single = 0; for (int foe = 3; foe < BattleState.SlotCount; foe++) single = Math.Max(single, _castFoe[slot, ability, foe]); return single; }
        long value = 2 * _castFoe[slot, ability, aim];
        for (int foe = 3; foe < BattleState.SlotCount; foe++) if (foe != aim && state[foe] is { Filled: true, Hidden: false } f && f.Hp > 0) value += _castFoe[slot, ability, foe];
        return value / 2;
    }
    /// <summary>The best whole-cast damage total this member's Ether has drawn on the opponents this battle (-1: not seen).</summary>
    public long CastBest(int slot, int ability) => slot is >= 0 and < 3 && ability is >= 0 and < 16 ? _castBest[slot, ability] : -1;
    /// <summary>The whole-turn total of this member's last physical turn this battle (-1: none yet).</summary>
    public long PhysicalTotal(int slot) => _physicalTotal[slot];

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
    /// <summary>
    /// The offensive kind the visible results favour: once both kinds have a whole-turn total, the larger (ties to Ether);
    /// with only a physical total the Ether is tried by the alternation (null); with only a positive Ether total the member
    /// keeps casting. Before any result a member whose Status screen shows more Ether than Attack casts first.
    /// </summary>
    public bool? PreferEther(int slot, CharacterState member)
    {
        long physical = _physicalTotal[slot], ether = _etherTotal[slot];
        if (physical >= 0 && ether >= 0) return ether >= physical;
        if (ether > 0) return true;
        if (ether == 0) return null;
        if (physical >= 0) return null;
        var shown = CharacterEquipmentCatalog.Display(member);
        return shown.Ether > shown.Attack ? true : null;
    }
    /// <summary>
    /// The party's striker: a living foot member whose best visible offensive turn total (this run) is positive and at
    /// least twice that of every other living member, while another living member can still act (and so heal or revive).
    /// </summary>
    /// <summary>The best whole-turn offensive total each character (by identity) has shown in this run, as a player
    /// remembers who hits hardest (a failed cast's third does not demote the caster).</summary>
    private static readonly long[] BestSeen = [-1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];
    /// <summary>The best whole-turn offensive total this member has shown (this battle's turns, or this run's best), -1 before any.</summary>
    public long BestTurn(int member, BattleState state) => Math.Max(Math.Max(_physicalTotal[member], _etherTotal[member]), state[member].Character.Id is >= 0 and < 11 and var id ? BestSeen[id] : -1);
    public bool Striker(int slot, BattleState state)
    {
        long Best(int member) => BestTurn(member, state);
        long mine = Best(slot); if (mine <= 0) return false;
        bool partner = false;
        for (int other = 0; other < 3; other++)
        {
            if (other == slot) continue;
            var member = state[other]; if (!member.Filled || member.Hidden || member.Hp <= 0) continue;
            partner = true; if (2 * Best(other) > mine) return false;
        }
        return partner;
    }
    public string Totals(int slot) => $"physical={_physicalTotal[slot]} ether={_etherTotal[slot]}";
    public bool Allowed(int slot, int ability) => _ineffective[slot,ability] < 2;
    public void Completed(int slot, int ability, bool positive) => _ineffective[slot,ability] = positive ? 0 : _ineffective[slot,ability] + 1;
    public static bool Affordable(long ep, int cost, int healingReserve) => cost >= 0 && ep >= cost + healingReserve;
    public static bool OpponentMask(int mask) => mask != 0 && (mask & ~(((1 << BattleState.SlotCount) - 1) & ~7)) == 0;
    public static bool ValidTarget(int target, int mask) => target is >=3 and <BattleState.SlotCount && OpponentMask(mask) && (mask & (1 << target)) != 0;
    /// <summary>Native enemy-first selectors: enemy-only, or both-side SINGLE targeting; self/revival and mixed groups cannot be offensive.</summary>
    public static bool OpponentSelectable(int descriptor) => (descriptor & 0xf000) == 0x1000 || (descriptor & 0xf007) == 0x3000;

    public void Disarm() => _armedSlot = -1;
    public void Arm(int slot, int ability, int record) { _armedSlot = slot; _armedAbility = ability; _armedRecord = record; }
    private bool _healedFoe;
    private int _healedMask;
    // The opponents each member's Ether has healed (absorbed element) this battle, by opponent slot bit.
    private readonly int[,] _absorbers = new int[3, 16];
    /// <summary>--boss-policy: an absorbed Ether is barred only against the opponents that absorbed it; a group Ether while
    /// any of them stands, a single one when aimed at one (the other opponents still take its damage).</summary>
    public static bool PerFoeAbsorb => RouteBattlePlayer.BossPolicy && RouteBattlePlayer.BossEconomy;
    /// <summary>Allowed (<see cref="Allowed"/>) and not absorbed by the aimed opponent (or, for a group Ether, by any standing one).</summary>
    public bool AllowedAgainst(int slot, int ability, BattleState state, int aim, bool group)
    {
        if (!Allowed(slot, ability)) return false;
        if (ability is < 0 or >= 16) return true;
        int mask = _absorbers[slot, ability];
        if (mask == 0) return true;
        if (!group) return aim is < 3 or >= BattleState.SlotCount || (mask & (1 << aim)) == 0;
        for (int foe = 3; foe < BattleState.SlotCount; foe++) if ((mask & (1 << foe)) != 0 && state[foe] is { Filled: true, Hidden: false } f && f.Hp > 0) return false;
        return true;
    }
    public void Observe(BattleEncounter encounter)
    {
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; Array.Clear(_offensiveTurns); Array.Clear(_ineffective); Array.Clear(_serial);
            _armedSlot = _castSlot = _physicalSlot = -1; _comparison = new();
            Array.Fill(_physicalTotal, -1); Array.Fill(_etherTotal, -1); _turnSlot = -1;
            for (int slot = 0; slot < 3; slot++) for (int ability = 0; ability < 16; ability++) { _castBest[slot, ability] = -1; _absorbers[slot, ability] = 0; }
        }
        var cycle = encounter.State.Cycle;
        if (_turnSlot >= 0 && (cycle.Requested != _turnId || cycle.Slot != _turnSlot))
        {
            if (_turnCast) _etherTotal[_turnSlot] = _turnSum; else if (_turnPhysical) _physicalTotal[_turnSlot] = _turnSum;
            if ((_turnCast || _turnPhysical) && encounter.State[_turnSlot].Character.Id is >= 0 and < 11 and var id) BestSeen[id] = Math.Max(BestSeen[id], _turnSum);
            _turnSlot = -1;
        }
        if (_turnSlot < 0 && cycle.Slot is >= 0 and < 3 && !encounter.State[cycle.Slot].Mounted)
        { _turnSlot = cycle.Slot; _turnId = cycle.Requested; _turnSum = 0; _turnPhysical = _turnCast = false; }
        if (_turnSlot >= 0 && encounter.State.Queue.Actor?.Slot == _turnSlot && encounter.State.Queue.Program is BattleProgram.PlayerAttack or BattleProgram.PlayerCombo) _turnPhysical = true;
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
            if (_armedSlot == _turnSlot) _turnCast = true;
            _castSlot = _armedSlot; _castAbility = _armedAbility; _castMask = queue.Playback.Current.TargetMask; _cast = queue.Running; _positive = false; _healedFoe = false; _healedMask = 0; _armedSlot = -1; _castSum = 0; Array.Clear(_castFoeNow);
            _castTarget = SingleTarget(_castMask); _castPeak = -1; _castVersion = _comparison.Version(_castSlot, queue.Actor!.Character);
            if (_castTarget >= 3 && _castVersion > 0 && SingleOwnedResult(encounter)) _comparison.Trial(_castSlot, _castTarget, _castAbility, _offensiveTurns[_castSlot]);
            else _castTarget = -1;
        }
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
        {
            ref readonly var popup = ref encounter.State.Displays[slot];
            if (popup.Serial <= _serial[slot]) continue;
            _serial[slot] = popup.Serial;
            if (_turnSlot >= 0 && queue.Actor?.Slot == _turnSlot && popup.Kind is 0 or 5 && popup.Amount > 0)
            {
                if (queue.Program is BattleProgram.PlayerAttack or BattleProgram.PlayerCombo) { _turnPhysical = true; _turnSum += popup.Amount; }
                else if (queue.Program == BattleProgram.PlayerTechnique && _turnCast) _turnSum += popup.Amount;
            }
            if (_physicalSlot >= 0 && queue.Running == _physicalQueue && queue.Program == BattleProgram.PlayerAttack &&
                queue.Actor?.Slot == _physicalSlot && slot == _physicalTarget && popup.Kind is 0 or 5 && popup.Amount >= 0)
                _physicalPeak = Math.Max(_physicalPeak, popup.Amount);
            if (_castSlot >= 0 && queue.Running == _cast && queue.Actor?.Slot == _castSlot &&
                queue.Program == BattleProgram.PlayerTechnique && (_castMask & (1 << slot)) != 0 && (popup.Kind is 0 or 5) && popup.Amount >= 0)
            { _positive |= popup.Amount > 0; _castSum += Math.Max(0, popup.Amount); _castFoeNow[slot] += Math.Max(0, popup.Amount); if (slot == _castTarget) _castPeak = Math.Max(_castPeak, popup.Amount); }
            // A recovery number (kind 2, the HP heal) over an opponent the cast struck: that foe absorbs the Ether's element,
            // as the player sees from the coloured number; the Ether is not cast at the opponents again this battle.
            if (_castSlot >= 0 && queue.Running == _cast && queue.Actor?.Slot == _castSlot &&
                queue.Program == BattleProgram.PlayerTechnique && (_castMask & (1 << slot)) != 0 && popup.Kind == 2 && popup.Amount > 0)
            { _healedFoe = true; _healedMask |= 1 << slot; }
        }
        if (_physicalSlot >= 0 && queue.Completed >= _physicalQueue)
        {
            _comparison.Physical(_physicalSlot, _physicalTarget, _physicalVersion, _physicalPeak, _physicalRecord); _physicalSlot = -1;
        }
        if (_castSlot >= 0 && queue.Completed >= _cast)
        {
            if (PerFoeAbsorb && _castAbility is >= 0 and < 16)
            {
                _absorbers[_castSlot, _castAbility] |= _healedMask;
                Completed(_castSlot, _castAbility, _positive);
                if (_positive && _castSum >= _castBest[_castSlot, _castAbility])
                { _castBest[_castSlot, _castAbility] = _castSum; for (int foe = 0; foe < BattleState.SlotCount; foe++) _castFoe[_castSlot, _castAbility, foe] = _castFoeNow[foe]; }
            }
            else Completed(_castSlot, _castAbility, _positive && !_healedFoe);
            if (!PerFoeAbsorb && _healedFoe) _ineffective[_castSlot, _castAbility] = 2;
            else if (_castAbility is >= 0 and < 16) _castBest[_castSlot, _castAbility] = Math.Max(_castBest[_castSlot, _castAbility], _castSum);
            _healedFoe = false;
            if (_castTarget >= 3) _comparison.Cast(_castSlot, _castTarget, _castAbility, _castVersion, _castPeak);
            _castSlot = -1;
        }
    }
}
