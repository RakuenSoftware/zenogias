// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// What a player remembers of the opponents in one battle, from the damage numbers drawn on the party (the hit popups,
/// <see cref="BattleState.Displays"/>) while an opponent's action plays: the damage each opponent has done, the members it
/// has felled, and its biggest single hit. A felling hit equal to the member's whole remaining or maximum HP (an instant kill such as
/// a Death effect) is counted as damage and a kill but not as a "hit" the party can heal against.
/// The focus target is the standing opponent that removes the most incoming damage per HP the party must deal:
/// (damage done + the felled members' max HP + one biggest-hit prior) / remaining HP; before anything has hit, the prior
/// alone makes it the opponent with the least HP left. The focus moves only when another opponent's score is half again
/// as large (or the focus falls), so one early hit does not swing the party between bosses.
/// </summary>
public sealed class RouteFootThreat
{
    private const int Slots = BattleState.SlotCount;
    private readonly long[] _damage = new long[Slots], _felled = new long[Slots];
    private readonly int[] _biggest = new int[Slots], _kills = new int[Slots], _group = new int[Slots];
    // The action now drawing numbers on the party: which members it hit and its biggest number so far.
    private long _action = -1; private int _actionMask, _actionBiggest;
    private readonly long[] _serial = new long[Slots];
    private readonly long[] _hpAtTurn = new long[3], _hpNow = [-1, -1, -1];
    private int _focus = -1;
    // Healing Ether amounts seen: (character id, ability) -> the biggest HP recovery its cast drew on the party.
    private readonly int[,] _cure = new int[11, 32];
    private int _cureCharacter = -1, _cureAbility = -1; private long _cureQueue = -1;

    public int Kills(int slot) => _kills[slot];

    public void Observe(BattleEncounter encounter)
    {
        var state = encounter.State; var cycle = state.Cycle;
        var queue = state.Queue; int attacker = queue.Actor?.Slot ?? -1;
        // The HP each member had before its last change (the rules apply an action's damage when it is planned, before its
        // numbers are drawn): what a number drawn now took the member down from.
        for (int slot = 0; slot < 3; slot++)
        {
            long hp = state[slot].Filled ? state[slot].Hp : 0;
            if (hp != _hpNow[slot]) { _hpAtTurn[slot] = _hpNow[slot]; _hpNow[slot] = hp; }
        }
        for (int slot = 0; slot < 3; slot++)
        {
            ref readonly var popup = ref state.Displays[slot];
            if (popup.Serial <= _serial[slot]) continue;
            _serial[slot] = popup.Serial;
            if (popup.Kind == 2 && popup.Amount > 0 && _cureCharacter >= 0 && queue.Program == BattleProgram.PlayerTechnique && queue.Running == _cureQueue)
                _cure[_cureCharacter, _cureAbility] = Math.Max(_cure[_cureCharacter, _cureAbility], popup.Amount);
            if (attacker is < 3 or >= Slots || popup.Kind is not (0 or 5) || popup.Amount <= 0) continue;
            var member = state[slot]; long before = _hpAtTurn[slot];
            _damage[attacker] += popup.Amount;
            bool felled = member.Hp <= 0;
            if (felled) { _kills[attacker]++; _felled[attacker] += member.MaxHp; }
            // An instant kill (a Death effect) shows the member's whole HP (max HP; or the HP it had): not a
            // hit healing can outlast.
            if (!(felled && (popup.Amount == before || popup.Amount == member.MaxHp))) _biggest[attacker] = Math.Max(_biggest[attacker], popup.Amount);
            // One action that draws numbers on two or more members is a group hit: what a member coming back must outlast.
            if (queue.Running != _action) { _action = queue.Running; _actionMask = 0; _actionBiggest = 0; }
            _actionMask |= 1 << slot; _actionBiggest = Math.Max(_actionBiggest, popup.Amount);
            if ((_actionMask & (_actionMask - 1)) != 0) _group[attacker] = Math.Max(_group[attacker], _actionBiggest);
        }
        // A healing cast this player armed: the queue entry it runs in.
        if (_cureCharacter >= 0 && _cureQueue < 0 && queue.Program == BattleProgram.PlayerTechnique && queue.Actor is { Slot: < 3 } caster && caster.Character.Id == _cureCharacter)
            _cureQueue = queue.Running;
    }

    /// <summary>A healing Ether cast was chosen: its recovery is remembered from the numbers it draws.</summary>
    public void ArmCure(int character, int ability) { if (character is >= 0 and < 11 && ability is >= 0 and < 32) { _cureCharacter = character; _cureAbility = ability; _cureQueue = -1; } }
    /// <summary>The biggest recovery a character's healing Ether has drawn this battle (0: not seen).</summary>
    public int Cure(int character, int ability) => character is >= 0 and < 11 && ability is >= 0 and < 32 ? _cure[character, ability] : 0;

    private static bool Standing(BattleState state, int slot) { var foe = state[slot]; return foe.Filled && !foe.Hidden && foe.Hp > 0 && foe.MaxHp > 0; }

    /// <summary>The biggest single (non-instant-kill) hit any still-standing opponent has drawn on the party; 0 before any.</summary>
    public int BiggestHit(BattleState state)
    {
        int biggest = 0;
        for (int slot = 3; slot < Slots; slot++) if (Standing(state, slot)) biggest = Math.Max(biggest, _biggest[slot]);
        return biggest;
    }

    /// <summary>The biggest number a standing opponent's group action (two or more members hit at once) has drawn; 0 before any.</summary>
    public int BiggestGroupHit(BattleState state)
    {
        int biggest = 0;
        for (int slot = 3; slot < Slots; slot++) if (Standing(state, slot)) biggest = Math.Max(biggest, _group[slot]);
        return biggest;
    }

    /// <summary>The worst damage one member can take before its next turn if every standing opponent acts once: one opponent's
    /// biggest single hit plus every other standing opponent's biggest group hit (the largest such sum); 0 before any hit.</summary>
    public int Danger(BattleState state)
    {
        int groups = 0, worst = 0;
        for (int slot = 3; slot < Slots; slot++) if (Standing(state, slot)) groups += _group[slot];
        for (int slot = 3; slot < Slots; slot++) if (Standing(state, slot)) worst = Math.Max(worst, groups - _group[slot] + Math.Max(_biggest[slot], _group[slot]));
        return worst;
    }

    /// <summary>The sum of the standing opponents' biggest group hits (what every member takes if each group attacker acts once).</summary>
    public int GroupSum(BattleState state)
    {
        int sum = 0;
        for (int slot = 3; slot < Slots; slot++) if (Standing(state, slot)) sum += _group[slot];
        return sum;
    }

    private double Score(BattleState state, int slot, int prior) => (_damage[slot] + _felled[slot] + prior) / (double)Math.Max(1, state[slot].Hp);

    /// <summary>The opponent to strike (-1: none standing).</summary>
    public int Focus(BattleState state)
    {
        int prior = 1;
        for (int slot = 3; slot < Slots; slot++) prior = Math.Max(prior, _biggest[slot]);
        int best = -1; double bestScore = 0;
        for (int slot = 3; slot < Slots; slot++)
        {
            if (!Standing(state, slot)) continue;
            double score = Score(state, slot, prior);
            if (best < 0 || score > bestScore) { best = slot; bestScore = score; }
        }
        if (best < 0) { _focus = -1; return -1; }
        if (_focus >= 3 && _focus != best && Standing(state, _focus) && bestScore < 1.5 * Score(state, _focus, prior)) return _focus;
        _focus = best; return best;
    }

    public string Shown(BattleState state)
    {
        var parts = new System.Collections.Generic.List<string>();
        for (int slot = 3; slot < Slots; slot++) if (state[slot].Filled && state[slot].MaxHp > 0) parts.Add($"{slot}:dmg{_damage[slot]}/kills{_kills[slot]}/big{_biggest[slot]}/group{_group[slot]}");
        return string.Join(" ", parts);
    }
}
