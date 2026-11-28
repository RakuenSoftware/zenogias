// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// The record builders of a calculated sequence, in retail order. Traced: an enemy's plan (80079778 for the turn and
/// end-of-turn programs: index 0, 80085350, 80085388, the rows of 800793f0, the end 80079674); the target choice 800879a8
/// (80087a38 / 80081d90 / 80080dc0); the command phase's approach record 800819a4 (once per phase, +2e9) and the automatic
/// turn's copy (80080e60); the attack input 80087af0 of both bodies with the reaction's rows (80079ab0 -> 800793f0); the
/// ability input 8008add0 (Ether, Special Options, the automatic Ether); the item input 8008b908; the Combo 8008c4a8;
/// the return 80080b64. Builders that are not traced make the records unknown
/// (<see cref="Forget"/>). The follow-up pass 80072324 (8007237c) builds nothing reachable: its clear at its caller's s2 ends
/// retail first (XenogearsCombatRules).
/// </summary>
public sealed partial class BattleActionRecords
{
    // Scalar correspondence to the emitted retail rows; rebuilt with each managed sequence, never a second result bank.
    private int[] _playbackRows = [];
    public bool TryPlaybackRecord(int step, out int record)
    {
        record = (uint)step < (uint)_playbackRows.Length ? _playbackRows[step] : -1;
        return record >= 0;
    }
    public DamagePackets ResultPackets(int record, string reader)
    {
        DamagePackets packets = default;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            int type = Type(record, slot, reader);
            packets[slot] = new DamagePacket { Type = type == 0xff ? -1 : type,
                Amount = Read16((uint)(Base + record * Size + Amounts + 2 * slot), reader),
                Total = Read16((uint)(Base + record * Size + Accumulated + 2 * slot), reader),
                TotalKind = Read8((uint)(Base + record * Size + AccumulatedTypes + slot), reader) };
        }
        return packets;
    }


    /// <summary>The records the sequence <paramref name="plan"/> of <paramref name="actor"/> (program
    /// <paramref name="program"/>) builds as it is calculated, at the builders' retail call sites.</summary>
    public void Build(BattleState battle, BattleParticipant actor, BattleProgram program, TurnKind turn, ReadOnlySpan<BattleAction> plan)
    {
        _battle = battle; int slot = actor.Slot;
        _playbackRows = new int[plan.Length]; Array.Fill(_playbackRows, -1);
        if (slot >= 3)
        {
            if (program is BattleProgram.Turn or BattleProgram.EndTurn) EnemyPlan(actor, plan);
            else Forget($"the {program} sequence of enemy slot {slot}");
            return;
        }
        // The automatic turn's target is its choice (800c3e2c, 80080d94); a command phase's the actor's +3c.
        int target = turn == TurnKind.Automatic ? battle.Controls.Automatic.Target : actor.CurrentTarget;
        // 80080c94, the turn the game plays: 800879a8(slot, target) first whatever the command (80080dc0).
        if (turn == TurnKind.Automatic) ResetKinds(0xff, slot, Bit(target));
        switch (program)
        {
            case BattleProgram.PlayerApproach:
                // 80081194 -> 80087a38 (the Attack choice) and 80081d90 (a new target): 800879a8, every kind ffh with the
                // actor and the target's bit. The approach record is the first input's (800819a4).
                foreach (ref readonly var action in plan)
                    if (action.Kind != BattleActionKind.Approach) { Forget($"a {action.Kind} in the approach sequence of slot {slot}"); return; }
                    else { ResetKinds(0xff, slot, action.TargetMask != 0 ? action.TargetMask & 0xffff : Bit(target)); _targetChosen = true; }
                return;
            case BattleProgram.PlayerAttack:
                int approachAt = _index;
                if (turn == TurnKind.Automatic) ApproachRecord(slot, actor.Character.Id, target);        // 80080e60..80080f4c
                else if (!_approachBuilt)
                {
                    // Every attack input of a command phase comes after the Attack choice (80081194 -> 80087a38: 800879a8);
                    // a caller that inputs without the approach command still passed it in retail.
                    if (!_targetChosen) { ResetKinds(0xff, slot, Bit(target)); _targetChosen = true; }
                    _approachBuilt = true; ApproachRecord(slot, actor.Character.Id, target);   // 800819a4 (+2e9)
                }
                if (!_indexKnown || _index == approachAt) approachAt = -1;
                for (int i = 0; i < plan.Length; i++)
                {
                    ref readonly var action = ref plan[i];
                    if (action.Owner != 0) { Forget($"reaction rows outside an attack input (slot {slot})"); return; }
                    switch (action.Kind)
                    {
                        case BattleActionKind.Approach: if (approachAt >= 0) _playbackRows[i] = approachAt; break;
                        case BattleActionKind.Relocate: break;   // moves only (80087edc / 800881b8)
                        case BattleActionKind.Attack:
                        {
                            // 80087af0 for both bodies (on foot 80081f98 / 80080fec, mounted 80083f00): the reaction's rows
                            // follow the attack record.
                            int at = i;
                            while (at + 1 < plan.Length && plan[at + 1].Owner != 0) at++;
                            var rows = plan.Slice(i + 1, at - i);
                            var impact = action.Impact;
                            int resultAt = _indexKnown ? _index + (Flagged(target) ? 1 : 0) : -1;
                            AttackInput(slot, target, Flagged(target), action.DamageRecord, impact, false, rows, i + 1);
                            if (_indexKnown) _playbackRows[i] = resultAt;
                            i = at; break;
                        }
                        case BattleActionKind.Return: Return(slot); break;
                        default: Forget($"a {action.Kind} (record {action.DamageRecord}) in the attack sequence of slot {slot} (mounted {actor.Mounted})"); return;
                    }
                    if (!_indexKnown) return;
                }
                return;
            case BattleProgram.PlayerCombo:
            {
                // 8008c4a8: one record per selected Deathblow, no approach record, no 80087af0 reaction call.
                var inputs=new int[battle.ComboSelection.Count];var packets=new DamagePacket[inputs.Length][];
                int count=0,record=_index+(battle.ComboSelection.TargetFlagged?1:0);
                for(int i=0;i<plan.Length;i++)
                {
                    ref readonly var action=ref plan[i];
                    if(action.Kind is BattleActionKind.Relocate or BattleActionKind.Return)continue;
                    if(action.Kind!=BattleActionKind.Attack || action.Owner!=0 || count>=inputs.Length || action.DamageRecord!=7+battle.ComboSelection.Queued[count])
                    {Forget($"an unselected action in the Combo of slot {slot}");return;}
                    inputs[count]=action.DamageRecord-7;var impact=action.Impact;ReadOnlySpan<DamagePacket> values=impact;packets[count++]=values.ToArray();
                    _playbackRows[i]=record++;
                }
                if(count!=inputs.Length){Forget($"an incomplete Combo of slot {slot}");return;}
                ComboInput(slot,target,battle.ComboSelection.TargetFlagged,inputs,packets,false);return;
            }
            case BattleProgram.PlayerTechnique:
                // 8008add0 (on foot 80082fd4 / 80081750, mounted Special Options 800837a0, the automatic Ether 80081088): its
                // record and the return 80080b64. A cast pose is drawn from the record, it builds none.
                for (int i = 0; i < plan.Length; i++)
                {
                    ref readonly var action = ref plan[i];
                    switch (action.Kind)
                    {
                        case BattleActionKind.CastPrepare or BattleActionKind.Return: break;
                        case BattleActionKind.Attack:
                        {
                            int mask = action.TargetMask & 0xffff;
                            AbilityInput(slot, mask, FlaggedEnemies(mask), action.DamageRecord, action.Impact, false);
                            if (_indexKnown) _playbackRows[i] = _index - 1; break;
                        }
                        default: Forget($"a {action.Kind} in the technique sequence of slot {slot}"); return;
                    }
                }
                return;
            case BattleProgram.PlayerItem:
                // 8008b908 (80082c00 / 80081368 / 80082314 / 80083390 after the item list): kind f5h, +3a the word 800d2c98,
                // which the item calculation (80098c6c) sets to c2h only under 800d2c9eh bit 15 and otherwise leaves from the
                // last calculation: not modelled, so +3a is written unknown.
                for (int i = 0; i < plan.Length; i++)
                {
                    ref readonly var action = ref plan[i];
                    switch (action.Kind)
                    {
                        case BattleActionKind.Return: break;
                        case BattleActionKind.Item:
                        {
                            int mask = action.TargetMask & 0xffff;
                            ItemInput(slot, mask, FlaggedEnemies(mask), Unwritten, action.Impact, false);
                            if (_indexKnown) _playbackRows[i] = _index - 1; break;
                        }
                        default: Forget($"a {action.Kind} in the item sequence of slot {slot}"); return;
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

    /// <summary>[800c3eac]+2e9: the command phase built its approach record (800819a4 sets it; 80080194 clears it at the
    /// phase's start).</summary>
    private bool _approachBuilt;
    /// <summary>The command phase passed the Attack choice (80087a38 -> 800879a8).</summary>
    private bool _targetChosen;
    /// <summary>80080160 (80080194): a party member's command phase starts; its first input builds the approach record.</summary>
    public void BeginCommandPhase() { _approachBuilt = false; _targetChosen = false; }

    /// <summary>80089c08: the slot's bit (table 800c3448).</summary>
    public static int Bit(int slot) => (uint)slot < 16 ? 1 << slot : throw new InvalidOperationException($"80089c08 reads the bit of slot {slot} past the table 800c3448.");

    /// <summary>The f3h test of 80087cc0 / 8008c5b0: the target's entity +34 (800ccd1c + slot*170h) bit 800h.</summary>
    private bool Flagged(int target) => (uint)target < BattleState.SlotCount ? (Status34(target) & 0x800) != 0
        : throw new InvalidOperationException($"80087cc0 reads the entity of target {target}.");
    /// <summary>8008ac88's mask: the enemies (slots 3..10) of <paramref name="mask"/> whose entity +34 has bit 800h.</summary>
    private int FlaggedEnemies(int mask)
    {
        int flagged = 0;
        for (int slot = 3; slot < BattleState.SlotCount; slot++)
            if ((mask & 0xfff8 & (1 << slot)) != 0 && (Status34(slot) & 0x800) != 0) flagged |= 1 << slot;
        return flagged;
    }

    /// <summary>80080b64: the return record (kind feh, the actor) at the index, which does not advance.</summary>
    public void Return(int slot) => Record(0xfe, slot, Untouched, Untouched, advance: false);

    /// <summary>800819a4 (80081a44..80081b28) and the automatic turn's copy 80080e60..80080f4c: unless the battle's character
    /// byte (800d2d24) is 4, the approach record: the actor, kind fdh, +3a 0, +16 the target's bit; the index advances.</summary>
    public void ApproachRecord(int slot, int character, int target)
    {
        if (character == 4) return;
        Record(0xfd, slot, Bit(target), 0);
    }

    /// <summary>800d2c98: the record number the last calculation (80085ccc) was given; -1 unknown.</summary>
    private int _calculated = -1;

    /// <summary>80087af0 after its move (80087ba8..80087eac): 80085388; when the target is flagged (entity +34 bit 800h) an
    /// f3h record (actor, +3a the target's bit, +16 untouched); 80085ccc(slot, target bit, record); the attack record (actor,
    /// +16 the mask 800d2c94, kind the record number 800d2c98, +3a untouched) and the index past it; the reaction's rows
    /// (80079ab0 -> 800793f0, only for a target from slot 3 on); then the commit 80085c88 of the attack record.
    /// <paramref name="totals"/>: run 80085454's accumulators here (the rules have run them otherwise).</summary>
    public void AttackInput(int slot, int target, bool flagged, int record, ReadOnlySpan<DamagePacket> packets, bool totals, ReadOnlySpan<BattleAction> rows = default, int playbackBase = -1)
    {
        Clear();
        if (!_indexKnown) return;
        if (flagged) Record(0xf3, slot, Untouched, Bit(target));
        _calculated = record & 0xffff;
        int at = _index;
        Record(_calculated & 0xff, slot, Bit(target), Untouched);
        for (int i = 0; i < rows.Length; i++)
        {
            ref readonly var row = ref rows[i]; int before = _index;
            EnemyRow(row.Owner - 1, in row);
            if (playbackBase >= 0 && _indexKnown && _index > before) _playbackRows[playbackBase + i] =
                row.Kind is BattleActionKind.Attack or BattleActionKind.PrepareAbility ? _index - 1 : before;
            if (!_indexKnown) return;
        }
        CommitAt(at, packets, totals);
    }

    /// <summary>8008add0, an ability input (Ether, Special Option): every kind ffh; 8008ac88's f3h record (actor, +3a the
    /// flagged enemies of the mask) when any is flagged; 80085388; 80085ccc(slot, mask, record); the commit at the index; the
    /// record (kind 800d2c98, actor, +16 the mask) and the index past it; the return record 80080b64.</summary>
    public void AbilityInput(int slot, int mask, int flaggedEnemies, int record, ReadOnlySpan<DamagePacket> packets, bool totals)
    {
        ResetKinds();
        if (!_indexKnown) { Forget($"the ability input of slot {slot} at an unknown record index"); return; }
        if (flaggedEnemies != 0) Record(0xf3, slot, Untouched, flaggedEnemies);
        Clear();
        _calculated = record & 0xffff;
        CommitAt(_index, packets, totals);
        Record(_calculated & 0xff, slot, mask & 0xffff, Untouched);
        Return(slot);
    }

    /// <summary>8008b908, an item input: every kind ffh; 8008ac88's f3h record; 80085388; 80085c48 (mask); the commit at the
    /// index; the record (kind f5h, +3a the word 800d2c98 <paramref name="word"/>, actor, +16 the mask) and the index past
    /// it; the return record.</summary>
    public void ItemInput(int slot, int mask, int flaggedEnemies, int word, ReadOnlySpan<DamagePacket> packets, bool totals)
    {
        ResetKinds();
        if (!_indexKnown) { Forget($"the item input of slot {slot} at an unknown record index"); return; }
        if (flaggedEnemies != 0) Record(0xf3, slot, Untouched, flaggedEnemies);
        Clear();
        CommitAt(_index, packets, totals);
        Record(0xf5, slot, mask & 0xffff, word);
        Return(slot);
    }

    /// <summary>8008c4a8, a Combo (its Deathblow test 8008c81c failed): 80087a38's 800879a8 (every kind ffh, actor, target
    /// bit); an f3h record when the target is flagged (actor, +3a the target's bit); no 80085388; for each input byte
    /// (+2c4.., up to seven, ffh ends) 80085ccc(slot, target bit, byte + 7), the commit at the index and the record (kind
    /// byte + 7, actor, +16 the target's bit), the index past it; the return record. (The row move 80087edc follows.)</summary>
    public void ComboInput(int slot, int target, bool flagged, ReadOnlySpan<int> inputs, ReadOnlySpan<DamagePacket[]> packets, bool totals)
    {
        ResetKinds(0xff, slot, Bit(target));
        if (!_indexKnown) { Forget($"the Combo of slot {slot} at an unknown record index"); return; }
        if (flagged) Record(0xf3, slot, Untouched, Bit(target));
        for (int i = 0; i < 7 && i < inputs.Length; i++)
        {
            if ((inputs[i] & 0xff) == 0xff) continue;   // 8008c688: an ffh byte builds nothing (the loop runs all seven)
            _calculated = (inputs[i] + 7) & 0xffff;
            CommitAt(_index, packets[i], totals);
            Record((inputs[i] + 8 + 0xff) & 0xff, slot, Bit(target), Untouched);
        }
        Return(slot);
    }

    private void CommitAt(int record, ReadOnlySpan<DamagePacket> packets, bool totals)
    {
        if (!totals) { Commit(record, packets); return; }
        Span<DamagePacket> copy = stackalloc DamagePacket[BattleState.SlotCount];
        packets.CopyTo(copy); CommitTotals(copy); Commit(record, copy);
    }

    private BattleState? _battle;
    /// <summary>Entity +34 (800ccd1c + slot*170h) of a combatant, which the f3h tests read.</summary>
    private int Status34(int slot) => (_battle ?? throw new InvalidOperationException("No battle is building records."))[slot].Character.Status34;

    /// <summary>80079778 (turn and end-of-turn programs): index 0, 80085350, 80085388, the actor into record 0; the rows
    /// (800793f0); 80079674: a mounted actor's 1bh record, then the return record feh.</summary>
    private void EnemyPlan(BattleParticipant actor, ReadOnlySpan<BattleAction> plan)
    {
        SetIndex(0); Clear();   // 80079790's 80085350 runs as the plan is calculated (CalculatePlan)
        Set(_index, Actor, actor.Slot);
        for (int i = 0; i < plan.Length; i++)
        {
            ref readonly var action = ref plan[i];
            if (action.Kind == BattleActionKind.Return) continue;   // the encounter's own return entry (80079674 below)
            if (action.Owner != 0) { Forget($"reaction rows in the plan of enemy slot {actor.Slot}"); return; }
            int before = _index;
            EnemyRow(actor.Slot, in action);
            if (_indexKnown && _index > before) _playbackRows[i] =
                action.Kind is BattleActionKind.Attack or BattleActionKind.PrepareAbility ? _index - 1 : before;
            if (!_indexKnown) return;
        }
        if (actor.Mounted) Record(0x1b, actor.Slot, Untouched, Untouched);
        Return(actor.Slot);
    }

    /// <summary>One row of 800793f0: 80085388 at the index (8007945c), then the type's builder.</summary>
    private void EnemyRow(int slot, in BattleAction row)
    {
        Clear();
        switch (row.Kind)
        {
            case BattleActionKind.Attack:                                   // 80078998
                Named(slot, in row); _calculated = row.Animation & 0xff; Commit(_index, row.Impact); Record(row.Animation & 0xff, slot); break;
            case BattleActionKind.Approach: Record(0xfd, slot); break;      // 80078b34
            case BattleActionKind.DefaultAnimation: Record(0xfc, slot); break;   // 80078c9c
            case BattleActionKind.Animation: Record(row.Animation & 0xff, slot); break;   // 80078cec (row byte 4)
            case BattleActionKind.FollowUp: break;                          // 80078d48: no record
            case BattleActionKind.CopyEnemy: Record(0xfb, slot); break;     // 80078e24
            case BattleActionKind.ShowName: ShowName(slot, row.Label); break;   // 80078658
            case BattleActionKind.PrepareAbility: Named(slot, in row); Record(0xf4, slot); break;   // 800791fc
            case BattleActionKind.Delay: Record(0xf7, slot); break;         // 800787e0
            case BattleActionKind.Camera: Record(0xf6, slot); break;        // 80079270
            case BattleActionKind.HideName: if (row.Label >= 0) Record(0xf8, slot); break;   // 8007887c: 800c3e8c (label + 1) non-zero
            default: Forget($"row kind {row.Kind} of slot {slot}"); break;
        }
    }

    /// <summary>80078658: the name record when the row took a label (800c3e8c below 9 when the plan was built).</summary>
    private void ShowName(int slot, int label) { if (label >= 0) Record(0xfa, slot); }

    /// <summary>8007893c: a row with a name (byte 3) first builds the name (80078658, the label the row took), a delay of
    /// 1eh (800787e0) and the hide row (8007887c; 800c3e8c is at least 1, so it always builds).</summary>
    private void Named(int slot, in BattleAction row)
    {
        if (row.Name == 0) return;
        ShowName(slot, row.Label); Record(0xf7, slot); Record(0xf8, slot);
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
