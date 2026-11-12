using System;

namespace Xeno.Combat;

/// <summary>
/// The record builders of a calculated sequence, in retail order. Traced: an enemy's plan (80079778 for the turn and
/// end-of-turn programs: index 0, 80085350, 80085388, the rows of 800793f0, the end 80079674), the rows a reaction adds
/// inside an on-foot attack (80079ab0 -> 800793f0), the player's approach (800879a8, 800819a4), an on-foot attack input
/// (80087af0), a Gear's basic attack (8008add0) and Deathblow (8008b908) input, and the return (80080b64). Any other
/// sequence (items, techniques, Combos, the automatic turn, mode-4 records, a Gear input with a reaction) runs builders
/// not traced here, so the records become unknown.
/// </summary>
public sealed partial class BattleActionRecords
{
    /// <summary>800c3e8c as the record builders test it: the next name label (80071b94's start sets 1; a name row
    /// builds its record only while it is below 9, 80078670, and raises it; the hide row needs it non-zero, 80078888).</summary>
    private int _labels = 1;

    /// <summary>The records the sequence <paramref name="plan"/> of <paramref name="actor"/> (program
    /// <paramref name="program"/>) builds as it is calculated.</summary>
    public void Build(BattleState battle, BattleParticipant actor, BattleProgram program, TurnKind turn, ReadOnlySpan<BattleAction> plan)
    {
        _battle = battle; int slot = actor.Slot;
        if (slot >= 3)
        {
            if (program is BattleProgram.Turn or BattleProgram.EndTurn) EnemyPlan(actor, plan);
            else Forget($"the {program} sequence of enemy slot {slot}");
            return;
        }
        if (turn == TurnKind.Automatic) { Forget("the automatic turn 80080c94"); return; }
        switch (program)
        {
            case BattleProgram.PlayerApproach:
                // 80081d90 -> 800879a8 (the first target choice of the phase): every kind ffh, actor and +16; then 800819a4
                // builds the approach record unless the party position holds character 4 (800d2d24, 80081a54).
                ResetKinds(0xff, slot);
                if (actor.Character.Id != 4) Record(0xfd, slot);
                foreach (ref readonly var action in plan) if (action.Kind != BattleActionKind.Approach) { Forget($"a {action.Kind} in the approach sequence of slot {slot}"); return; }
                return;
            case BattleProgram.PlayerAttack:
                for (int i = 0; i < plan.Length; i++)
                {
                    ref readonly var action = ref plan[i];
                    if (action.Owner != 0) { Forget($"reaction rows outside an on-foot attack (slot {slot})"); return; }
                    switch (action.Kind)
                    {
                        case BattleActionKind.Approach or BattleActionKind.Relocate: break;   // moves only (80087edc / 800881b8)
                        case BattleActionKind.Attack when !actor.Mounted: i = FootAttack(actor, plan, i); break;
                        case BattleActionKind.Attack when action.DamageRecord < 12:
                            GearAttack(actor, in action, action.DamageRecord < 3 ? action.Animation & 0xff : 0xf5); break;
                        case BattleActionKind.Return: Return(slot); break;
                        default: Forget($"a {action.Kind} (record {action.DamageRecord}) in the attack sequence of slot {slot} (mounted {actor.Mounted})"); return;
                    }
                }
                return;
            case BattleProgram.PlayerReturn:
                foreach (ref readonly var action in plan)
                    if (action.Kind == BattleActionKind.Return) Return(slot);
                    else { Forget($"a {action.Kind} in the return sequence of slot {slot}"); return; }
                return;
            default:
                Forget($"the {program} sequence of slot {slot}");
                return;
        }
    }

    /// <summary>80080b64: the return record (kind feh, the actor) at the index, which does not advance.</summary>
    private void Return(int slot) => Record(0xfe, slot, halfwords: false, advance: false);

    /// <summary>80087af0, an on-foot attack input: 80085388; an f3h record when the actor's target has entity +34 bit 800h
    /// (80087cc0); the attack record (kind 800d2c98, the animation; 80087e34) and the index past it; the reaction's rows
    /// (80079ab0 -> 800793f0, 80087e94); then the commit 80085c88 of the attack record (80087eac). Returns the last plan
    /// entry it used.</summary>
    private int FootAttack(BattleParticipant actor, ReadOnlySpan<BattleAction> plan, int at)
    {
        ref readonly var attack = ref plan[at];
        Clear();
        if (!_indexKnown) return at;
        var target = actor.CurrentTarget;
        if ((uint)target >= BattleState.SlotCount) { Forget($"80087cc0 reads the entity of target {target} of slot {actor.Slot}"); return at; }
        if ((Status34(target) & 0x800) != 0) Record(0xf3, actor.Slot);
        int record = _index;
        Record(attack.Animation & 0xff, actor.Slot);
        int last = at;
        while (last + 1 < plan.Length && plan[last + 1].Owner != 0)
        {
            last++;
            EnemyRow(plan[last].Owner - 1, in plan[last]);
            if (!_indexKnown) return last;
        }
        Commit(record, attack.Impact);
        return last;
    }

    private BattleState? _battle;
    /// <summary>Entity +34 (800ccd1c + slot*170h) of a combatant, which the f3h tests read.</summary>
    private int Status34(int slot) => (_battle ?? throw new InvalidOperationException("No battle is building records."))[slot].Character.Status34;

    /// <summary>8008add0 (basic, kind 800d2c98) / 8008b908 (Deathblow, kind f5h), a Gear's attack input: every kind ffh;
    /// 8008ac88's f3h record for the enemies of the mask (slots 3..10) with entity +34 bit 800h; 80085388; the commit at
    /// the index; the attack record and the index past it; the return record 80080b64.</summary>
    private void GearAttack(BattleParticipant actor, in BattleAction attack, int kind)
    {
        ResetKinds();
        if (!_indexKnown) { Forget($"the Gear attack of slot {actor.Slot} at an unknown record index"); return; }
        int flagged = 0;
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
            if ((attack.TargetMask & 0xfff8 & (1 << slot)) != 0 && (Status34(slot) & 0x800) != 0) flagged |= 1 << slot;
        if (flagged != 0) Record(0xf3, actor.Slot);
        Clear();
        Commit(_index, attack.Impact);
        Record(kind, actor.Slot);
        Return(actor.Slot);
    }

    /// <summary>80079778 (turn and end-of-turn programs): index 0, 80085350, 80085388, the actor into record 0; the rows
    /// (800793f0); 80079674: a mounted actor's 1bh record, then the return record feh.</summary>
    private void EnemyPlan(BattleParticipant actor, ReadOnlySpan<BattleAction> plan)
    {
        SetIndex(0); ResetAccumulators(); Clear();
        Set(_index, Actor, actor.Slot);
        foreach (ref readonly var action in plan)
        {
            if (action.Kind == BattleActionKind.Return) continue;   // the encounter's own return entry (80079674 below)
            if (action.Owner != 0) { Forget($"reaction rows in the plan of enemy slot {actor.Slot}"); return; }
            EnemyRow(actor.Slot, in action);
            if (!_indexKnown) return;
        }
        if (actor.Mounted) Record(0x1b, actor.Slot, halfwords: false);
        Return(actor.Slot);
    }

    /// <summary>One row of 800793f0: 80085388 at the index (8007945c), then the type's builder.</summary>
    private void EnemyRow(int slot, in BattleAction row)
    {
        Clear();
        switch (row.Kind)
        {
            case BattleActionKind.Attack:                                   // 80078998
                Named(slot, in row); Commit(_index, row.Impact); Record(row.Animation & 0xff, slot); break;
            case BattleActionKind.Approach: Record(0xfd, slot); break;      // 80078b34
            case BattleActionKind.DefaultAnimation: Record(0xfc, slot); break;   // 80078c9c
            case BattleActionKind.Animation: Record(row.Animation & 0xff, slot); break;   // 80078cec (row byte 4)
            case BattleActionKind.FollowUp: break;                          // 80078d48: no record
            case BattleActionKind.CopyEnemy: Record(0xfb, slot); break;     // 80078e24
            case BattleActionKind.ShowName: ShowName(slot); break;          // 80078658
            case BattleActionKind.PrepareAbility: Named(slot, in row); Record(0xf4, slot); break;   // 800791fc
            case BattleActionKind.Delay: Record(0xf7, slot); break;         // 800787e0
            case BattleActionKind.Camera: Record(0xf6, slot); break;        // 80079270
            case BattleActionKind.HideName: if (_labels != 0) Record(0xf8, slot); break;   // 8007887c
            default: Forget($"row kind {row.Kind} of slot {slot}"); break;
        }
    }

    private void ShowName(int slot) { if (_labels < 9) { Record(0xfa, slot); _labels++; } }

    /// <summary>8007893c: a row with a name (byte 3) first builds the name (80078658), a delay of 1eh (800787e0) and the
    /// hide row (8007887c).</summary>
    private void Named(int slot, in BattleAction row)
    {
        if (row.Name == 0) return;
        ShowName(slot); Record(0xf7, slot); if (_labels != 0) Record(0xf8, slot);
    }

    /// <summary>80085b58 (80072220), one turn-end result: index 0, 80085388, the actor's type (8 + result) and amount.</summary>
    public void TurnEndResult(int slot, int type, int amount)
    {
        SetIndex(0); Clear();
        Set(0, Types + slot, type & 0xff); Set16(0, Amounts + 2 * slot, amount);
    }

    /// <summary>Battle event OP45 (801e8508..801e852c): index 0, 80085388, the target's damage type in record 0.</summary>
    public void ScriptedDamage(int target, int type) { SetIndex(0); Clear(); SetType(0, target, type); }
}
