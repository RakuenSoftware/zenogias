// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>
/// Enemy reaction inputs and programs (program 2). Retail order for one party attack input (80087af0):
/// evaluation (80085ccc -> 800941a4, which ends in the descriptor writer 80099fb0 or 8009c9c4), the attack's
/// queue record, 80079840 publishing the target enemy's inputs, the target's reaction 80079ab0, then the
/// commit 80085c88. Techniques (8008b088) and items (8008bb80) publish after their commit and run no reaction.
/// tests/validate_enemy_reactions.py executes those retail functions.
/// </summary>
public sealed partial class XenogearsCombatRules
{
    /// <summary>Retail 80099fb0 (on foot) and 8009c9c4 (Gear): copy the evaluated record's bytes 20h..23h and the record index.</summary>
    private static void DescribeAttack(BattleState battle,BattleParticipant attacker,AttackProfile profile,int evaluated,int record)
    {
        uint descriptor=(uint)evaluated<(uint)profile.Descriptors.Length?profile.Descriptors[evaluated]:0;
        var actor=attacker.Character;
        // The element nibble: on foot entity +8c|+8e, for a Gear the Gear block +84 | pilot +8a, both >>12.
        int element=((attacker.Mounted?actor.Gear.Status84|actor.Status8a:actor.Status8c|actor.Status8e)&0xffff)>>12;
        byte kind=(byte)(descriptor>>16);if((kind&0x3f)==0)kind=(byte)(kind|element);
        battle.LastAttack=new((byte)descriptor,(byte)(descriptor>>8),kind,(byte)(descriptor>>24),unchecked((byte)record));
    }

    /// <summary>Retail 80079840(attacker, target): the enemy target's word 7 and bytes 9..14.</summary>
    private static void Publish(BattleState battle,BattleParticipant attacker,int target)
    {
        if(target is <3 or >10)return;
        var memory=battle.Decisions.Enemies[target-3];var input=battle.LastAttack;
        memory.Words[7]=(ushort)(1<<attacker.Slot);
        memory.Bytes[9]=input.Kind;memory.Bytes[10]=input.Byte21;memory.Bytes[11]=input.Element;memory.Bytes[12]=input.Byte23;memory.Bytes[13]=input.Record;
        // Byte 14: the attacker's current target ([800c3eac]+slot*64+3c) is in the defeated mask 800c48e8.
        int current=attacker.CurrentTarget;
        memory.Bytes[14]=(byte)((uint)current<11 && (battle.DefeatedMask&(1<<current))!=0?1:0);
    }

    /// <summary>Retail 8008b088 / 8008bb80: after the commit, every enemy slot in the evaluation mask (800d2c94).</summary>
    private static void PublishCommitted(BattleState battle,BattleParticipant attacker,ref readonly BattleAction action)
    {
        // The item commit (80085618) sets the defeated bits as an attack's commit does.
        if(action.Kind==BattleActionKind.Item)
            for(int slot=0;slot<BattleState.SlotCount;slot++)
                if(action.Impact[slot].Type!=-1 && battle[slot].Filled && battle[slot].Hp<=0)battle.DefeatedMask|=1<<slot;
        for(int slot=3;slot<BattleState.SlotCount;slot++)if((action.TargetMask&(1<<slot))!=0)Publish(battle,attacker,slot);
    }

    /// <summary>
    /// Retail 80087e54..80087ea8: publish to the attacker's current target and, for an enemy, run its reaction
    /// 80079ab0. The program is skipped for a dead target (+7c bit 8000) without +34 bit 800 (80079af0).
    /// </summary>
    private static CommandResult React(XenoWorld world,BattleState battle,BattleParticipant attacker,Func<XenoWorld,CommandResult>?[]? reactions)
    {
        int target=attacker.CurrentTarget;if(target is <3 or >10)return CommandResult.Success;
        Publish(battle,attacker,target);
        var enemy=battle[target];
        if(reactions==null || !enemy.Filled || !enemy.ReactionProgram)return CommandResult.Success;
        if(reactions[target] is not { } reaction)return new(false,$"Enemy slot {target} has a reaction program (800c3d18) but no decision is bound to it.");
        if((enemy.Character.Status7c&0x8000)!=0 && (enemy.Character.Status34&0x800)==0)return CommandResult.Success;
        var ai=battle.Decisions;ai.ReadySlot=-1;ai.ReadyProgram=BattleProgram.None;ai.ReactionSlot=target;
        return reaction(world);
    }

    /// <summary>Retail 800793f0: the reaction's contexts become queue records after the attack's own record.</summary>
    private static void AppendReaction(BattleState battle)
    {
        var ai=battle.Decisions;if(ai.ReadyProgram!=BattleProgram.Reaction)return;
        int owner=ai.ReadySlot;ai.ReadySlot=-1;ai.ReadyProgram=BattleProgram.None;
        foreach(var planned in ai.Plan)battle.Queue.Playback.AppendPrepared(planned with { Owner=owner+1 });
        ai.Plan.Clear();
    }
}
