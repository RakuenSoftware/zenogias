// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Battle end around an event program: retail 800713d4..80071558 and the interpreter's halt test 801e87d0.</summary>
internal static class BattleClosingContracts
{
    private static BattleState Begin(BattlePhase phase,bool script=true)
    {
        var world=new XenoWorld();world.Roster.AddInactive(new CharacterState(0));world.Roster.AddInactive(new CharacterState(1));world.Roster.SetActive([0,1]);foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var battle=world.BeginBattle();if(script)battle.Script=new() { EventInstalled=true,CombatActive=false };
        battle.Phase=phase;battle.Cycle.Stage=TurnStage.Finished;if(phase==BattlePhase.Defeat)battle.Rewards.ResultCode=0x81;if(phase==BattlePhase.Escaped)battle.Rewards.ResultCode=0x40;
        return battle;
    }
    private static void Require(bool condition,string name) { if(!condition)throw new Exception("Battle closing contract failed: "+name); }
    public static void Run()
    {
        int cases=0;
        {   // OP20 opening: the routine still reaches its OP22; decisions cannot resume a halted event; victory runs it once more.
            var battle=Begin(BattlePhase.Victory);var script=battle.Script!;battle.Cycle.Stage=TurnStage.Active;
            script.Halt();Require(!script.CombatActive && script.Halted && script.HaltedByScript,"halt keeps the opening run");
            script.CombatActive=true;script.CombatActive=false;Require(script.CombatActive,"a halted event ignores a decision's request");
            Require(!BattleEncounter.AdvanceClosing(battle) && script.Closing==BattleClosing.Pending,"closing waits for the finished outcome");
            battle.Cycle.Stage=TurnStage.Finished;battle[1].Character.Status7c=0x8000;battle[0].Character.Gear.Status7c=0x8000;
            Require(!BattleEncounter.AdvanceClosing(battle) && script.Closing==BattleClosing.Running && !script.Halted && !script.CombatActive,"victory starts the closing run");
            Require(script.Variables[0]==0xff && script.Variables[16]==unchecked((short)0x8000) && script.Variables[17]==unchecked((short)0x8000) && script.Variables[18]==0,"closing variables");
            Require(!BattleEncounter.AdvanceClosing(battle),"closing waits for OP22");
            script.CombatActive=true;Require(BattleEncounter.AdvanceClosing(battle) && script.Closing==BattleClosing.Finished && battle.Rewards.ExitMode==0 && !battle.Rewards.Cancelled,"victory result");
            Require(BattleEncounter.AdvanceClosing(battle) && script.CombatActive,"closing runs once");cases++;
        }
        {   // OP37 (801e74b8) inside the closing run cancels the awards (801e2624) but not the run.
            var battle=Begin(BattlePhase.Victory);var script=battle.Script!;script.Halt();script.CombatActive=true;
            Require(!BattleEncounter.AdvanceClosing(battle),"run");script.RequestEnd();script.CombatActive=true;
            Require(BattleEncounter.AdvanceClosing(battle) && battle.Rewards.Cancelled && battle.Rewards.ExitMode==0,"event end cancels awards");cases++;
        }
        {   // A live event that ended the battle itself is not run again (800714c0..800714d8).
            var battle=Begin(BattlePhase.Victory);var script=battle.Script!;script.RequestEnd();script.CombatActive=true;
            Require(BattleEncounter.AdvanceClosing(battle) && script.Closing==BattleClosing.Finished && script.Variables[0]==0 && battle.Rewards.Cancelled,"event-ended live battle");cases++;
        }
        {   // A live event runs once more with variable 0 = 0xff.
            var battle=Begin(BattlePhase.Victory);var script=battle.Script!;script.CombatActive=true;
            Require(!BattleEncounter.AdvanceClosing(battle) && !script.CombatActive && script.Variables[0]==0xff,"live event closing run");cases++;
        }
        {   // Defeat: game over without OP25, result 3 and a closing run with it (80071408..80071444).
            var battle=Begin(BattlePhase.Defeat);var script=battle.Script!;script.Halt();script.CombatActive=true;
            Require(BattleEncounter.AdvanceClosing(battle) && battle.Rewards.ExitMode==1 && battle.Rewards.ResultCode==0x81 && script.Variables[0]==0 && script.CombatActive,"game over");
            battle=Begin(BattlePhase.Defeat);script=battle.Script!;script.Halt();script.ScriptedDefeat=true;script.CombatActive=true;battle[0].Character.Status7c=0x8000;
            Require(!BattleEncounter.AdvanceClosing(battle) && battle.Rewards.ExitMode==3 && battle.Rewards.ResultCode==1 && script.Variables[0]==0xff && script.Variables[16]==unchecked((short)0x8000),"scripted defeat run");
            script.CombatActive=true;Require(BattleEncounter.AdvanceClosing(battle) && !battle.Rewards.Cancelled,"scripted defeat result");cases++;
        }
        {   // Escape returns 2 and never runs the event (80071404, 80071560).
            var battle=Begin(BattlePhase.Escaped);var script=battle.Script!;script.Halt();script.ScriptedDefeat=true;script.CombatActive=true;
            Require(BattleEncounter.AdvanceClosing(battle) && battle.Rewards.ExitMode==2 && script.Variables[0]==0 && script.Halted,"escape");cases++;
        }
        {   // An encounter installed without its event program has nothing to run.
            var battle=Begin(BattlePhase.Victory);battle.Script=new();
            Require(BattleEncounter.AdvanceClosing(battle) && battle.Script.CombatActive && battle.Script.Variables[0]==0 && battle.Rewards.ExitMode==0,"event-less install");cases++;
        }
        {   // Battles without an event only publish the result byte.
            foreach(var (phase,exit) in new[]{(BattlePhase.Victory,0),(BattlePhase.Defeat,1),(BattlePhase.Escaped,2)})
            { var battle=Begin(phase,false);Require(BattleEncounter.AdvanceClosing(battle) && battle.Rewards.ExitMode==exit,"plain "+phase);
              Require((int)BattleEncounter.SelectEndAnimation(battle)==(phase==BattlePhase.Defeat?1:exit),"plain end animation "+phase);cases++; }
        }
        Console.WriteLine($"XENO_BATTLE_CLOSING_CONTRACTS_PASS cases={cases} halted_event_stays_out_of_combat=1 closing_run=1 scripted_defeat_result=3 event_end_cancels_awards=1 escape_result=2");
    }
}
