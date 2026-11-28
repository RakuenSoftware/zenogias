// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class EnemyDecisionContracts
{
    /// <summary>State that enemy commands 28, 63 and 74 write has one owner that the turn cycle, targeting and item rules read.</summary>
    public static void RunState()
    {
        var world=new XenoWorld();world.Roster.AddInactive(new CharacterState(0) { Available=true,Hp=50,MaxHp=50,Agility=5 });world.Roster.SetActive(new[] { 0 });
        var battle=world.BeginBattle();var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        for(int slot=3;slot<6;slot++){battle[slot].SetEnemy(new CharacterState(20+slot) { Hp=40,MaxHp=40,Agility=4 });battle[slot].Row=1;battle[slot].Member=slot-3;}
        battle.Formations[9]=new() { Count=3,MemberMask=7 };var memory=battle.Decisions.Enemies[1];
        bool Run(CombatCommand command)=>executor.ExecuteImmediate(world,command).Succeeded;
        // The placement byte: a boolean hide is the reserve value; other non-zero values hide without it.
        battle[5].Hidden=true;if(battle[5].HiddenState!=0x80 || !battle[5].Reserve)throw new Exception("A hidden reserve lost bit 0x80.");
        battle[5].Hidden=false;if(battle[5].HiddenState!=0 || battle[5].Reserve)throw new Exception("A revealed participant kept its placement byte.");
        if(Run(new(CombatOperation.SetHidden,battle[0],Group:1)) || Run(new(CombatOperation.SetHidden,battle[6],Group:1)) || Run(new(CombatOperation.SetHidden,battle[3],Group:256)))throw new Exception("A placement write accepted a party, empty or out-of-range operand.");
        if(!Run(new(CombatOperation.SetHidden,battle[3],Group:1)) || battle[3].HiddenState!=1 || !battle[3].Hidden || battle[3].Reserve || battle.Formations[9].Count!=2 || battle.Formations[9].MemberMask!=6)
            throw new Exception("Enemy command 63 did not withdraw the enemy from its formation row.");
        // Withdrawn enemy: not a target, not counted in its row, never chosen as a reserve to reveal.
        memory.Words[0]=1<<4;world.RandomSeed=7;
        if(!Run(new(CombatOperation.CountRow,battle[4],Variable:2,WordVariable:0)) || memory.Bytes[2]!=2)throw new Exception("A withdrawn enemy stayed in its row count.");
        if(!Run(new(CombatOperation.ChooseHiddenEnemy,battle[4],Variable:1)) || memory.Words[1]!=0 || world.RandomSeed!=7)throw new Exception("A withdrawn enemy was offered as a reserve.");
        if(battle.AbilityTargets.Candidate(battle[3],false))throw new Exception("A withdrawn enemy stayed an ability target.");
        // Bit 0x80 leaves the formation alone and makes the reserve choice find the enemy.
        if(!Run(new(CombatOperation.SetHidden,battle[5],Group:0x80)) || battle.Formations[9].Count!=2 || battle.Formations[9].MemberMask!=6 || !battle[5].Reserve)throw new Exception("A reserve placement changed the formation row.");
        if(!Run(new(CombatOperation.ChooseHiddenEnemy,battle[4],Variable:1)) || memory.Words[1]!=1<<5)throw new Exception("The reserve choice missed bit 0x80.");
        // Party twin of the row count (4f): same filter over slots 0..2.
        battle[0].Row=1;if(!Run(new(CombatOperation.CountRow,battle[4],Variable:3,WordVariable:0,Party:true)) || memory.Bytes[3]!=1)throw new Exception("The party row count read the wrong side.");
        battle[0].Character.Status84=0x20;if(!Run(new(CombatOperation.CountRow,battle[4],Variable:3,WordVariable:0,Party:true)) || memory.Bytes[3]!=0)throw new Exception("The party row count kept a protected member.");
        battle[0].Character.Status84=0;
        // The living-side test (retail 800725cc/80072714) ignores withdrawn and reserve enemies.
        battle[4].Character.Hp=0;battle[4].Character.Status7c=0x8000;battle.Cycle.Stage=TurnStage.Check;
        if(!Run(new(CombatOperation.AdvanceTurn)) || battle.Phase!=BattlePhase.Victory)throw new Exception("Withdrawn enemies kept the encounter alive.");
        // Reload-all (74) owns only the readiness cells; a turn's own reload request and the order survive it.
        battle[4].Character.Hp=40;battle[4].Character.Status7c=0;var timing=battle.Timing;
        timing.Enabled=true;timing.Cursor=4;timing.ReloadCompletedSlot=-1;timing.ReloadTarget=battle[4];timing.ReloadValue=77;for(int index=0;index<11;index++)timing.Order[index]=10-index;
        for(int slot=0;slot<11;slot++){battle[slot].Readiness=battle[slot].ReadinessSaved=500;battle[slot].ReadinessReady=slot==4?1:-1;battle[slot].ReadinessHalf=1;}
        battle[4].Character.Agility=17;world.RandomSeed=1;uint seed=1;
        if(!Run(new(CombatOperation.ReloadAllReadiness)))throw new Exception("Reload-all failed.");
        for(int slot=0;slot<11;slot++)
        {
            var actor=battle[slot];int expected=255;
            if(actor.Filled)
            {
                seed=unchecked(seed*1103515245u+12345u);int score=actor.Character.Agility*9;if(score>165)score=160;
                expected=(165-score-((int)((seed>>16)&7)-4))&255;
            }
            if(actor.Readiness!=expected || actor.ReadinessSaved!=expected || actor.ReadinessReady!=0 || actor.ReadinessHalf!=0)throw new Exception("Reload-all wrote slot "+slot+" differently from the single reload.");
        }
        if(world.RandomSeed!=seed || !timing.Enabled || timing.Cursor!=4 || timing.ReloadCompletedSlot!=-1 || !ReferenceEquals(timing.ReloadTarget,battle[4]) || timing.ReloadValue!=77 || timing.Order[0]!=10 || timing.Order[10]!=0)
            throw new Exception("Reload-all disturbed the turn order, clock or the pending end-of-turn reload.");
        // The end-of-turn reload then draws again from the same agility owner.
        seed=unchecked(seed*1103515245u+12345u);
        if(!Run(new(CombatOperation.ReloadReadiness,Target:battle[4])) || timing.ReloadCompletedSlot!=4 || timing.ReloadValue!=((165-153-((int)((seed>>16)&7)-4))&255))throw new Exception("The turn reload ignored the enemy's written agility.");
        Console.WriteLine("XENO_ENEMY_STATE_CONTRACTS_PASS placement_byte=1 reserve_bit=1 formation_leave=1 party_row_count=1 living_side=1 reload_all=1 turn_reload_preserved=1");
    }
}
