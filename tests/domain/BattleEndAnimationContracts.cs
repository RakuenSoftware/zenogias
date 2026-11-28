// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;

/// <summary>Native closing selector and real disc party animations; these are isolated presentation contracts, not played victories.</summary>
internal static class BattleEndAnimationContracts
{
    private static void Require(bool ok,string message){if(!ok)throw new Exception("Battle end animation: "+message);}
    private static void Op21(BattleCinematicState state)
    {
        var bytes=new byte[0x56];BitConverter.TryWriteBytes(bytes.AsSpan(0x40),1);bytes[0x54]=0x21;bytes[0x55]=0x22;
        // OP21 has no host routine: its actual interpreter handler must write the encounter-owned state.
        var vm=new BattleEventInterpreter(new BattleEventProgram(bytes),state,null!);
        Require(vm.Step(0)==0x21 && vm.EndResultOne && state.SkipEndAnimations,"OP21 did not bind to canonical state");
    }
    public static void Run(string image)
    {
        using var disc=XenoDisc.OpenImage(image);int cases=0;
        foreach(var phase in new[]{BattlePhase.Victory,BattlePhase.Escaped,BattlePhase.Defeat})
        foreach(bool skip in new[]{false,true})
        {
            var world=DiscBattleContracts.Campaign(disc,["15.0","0+2"],out _);
            var row=BattleArenaSource.Formation(FieldArchive.Load(disc,15).Encounters,0);var arena=BattleArenaSource.Load(disc,row);
            var encounter=BattleEncounter.FromDisc(world,disc,15,0);var state=encounter.State;
            var playback=new BattlePlayback(encounter,disc,new BattleFormation(row).EnemySet,arena.Configuration,world.NextRandom,BattleEntryMode.Scripted);
            state.Script=new(){EventInstalled=true,CombatActive=true,ScriptedDefeat=phase==BattlePhase.Defeat};state.Script.Halt();
            state.Phase=phase;state.Cycle.Stage=TurnStage.Finished;
            if(phase==BattlePhase.Defeat){state.Rewards.ResultCode=0x81;playback.Vm.StartAnimation(playback.Sprites[0]!,0x15);playback.Sprites[0]!.Set8(0xaf,0x15);}
            else if(phase==BattlePhase.Escaped)state.Rewards.ResultCode=0x40;
            bool closed=encounter.AdvanceClosing();
            if(skip)Op21(state.Script);
            if(!closed){state.Script.CombatActive=true;Require(encounter.AdvanceClosing(),"closing event did not return");}
            // 800b853c(s3): s3 starts 1 (80070f48); only a victory clears it (80071494), an escape sets 2 (80071570); OP25's
            // scripted defeat (80071438) leaves it 1, so no party pose.
            var expected=skip||phase==BattlePhase.Defeat?BattleEndAnimation.None:phase==BattlePhase.Escaped?BattleEndAnimation.Escape:BattleEndAnimation.Victory;
            Require(encounter.EndAnimation==expected,"selector "+phase+" OP21="+skip);
            uint gold=world.Gold,experience=world.Roster.Get(0).PhysicalExp;int exit=state.Rewards.ExitMode,result=state.Rewards.ResultCode;bool cancelled=state.Rewards.Cancelled;
            var sprite=playback.Sprites[1]!;int prior=sprite.Animation;
            var common=playback.Vm.CommonBank!;var status=playback.Vm.Spawn(sprite,common.Data,common.AnimationHeader(9));status.Set8(0xaf,9);status.Target=sprite;
            var other=playback.Vm.Spawn(playback.Sprites[0]!,common.Data,common.AnimationHeader(9));other.Set8(0xaf,9);other.Target=playback.Sprites[0];
            playback.BeginEndAnimation(encounter.EndAnimation);
            Require(sprite.Animation==(expected==BattleEndAnimation.None?prior:expected==BattleEndAnimation.Victory?0x18:5),"party animation "+phase+" OP21="+skip);
            Require(status.Released==(expected==BattleEndAnimation.Victory),"status cleanup "+phase);
            if(phase==BattlePhase.Defeat)Require(playback.Sprites[0]!.Animation==0x15 && !other.Released,"dead party pose/status changed");
            for(int i=0;i<120;i++)playback.Frame();
            Require(world.Gold==gold && world.Roster.Get(0).PhysicalExp==experience && state.Rewards.ExitMode==exit && state.Rewards.ResultCode==result && state.Rewards.Cancelled==cancelled,"presentation changed result or awards");
            Require(encounter.Exit==(phase==BattlePhase.Victory?BattleExit.Victory:phase==BattlePhase.Escaped?BattleExit.Escape:BattleExit.ScriptedDefeat),"field result changed");
            Console.WriteLine($"BATTLE_END_ANIMATION_CASE phase={phase} op21={skip} selector={(int)encounter.EndAnimation} pose={sprite.Animation:x} exit={exit} result={result:x} cancelled={cancelled}");
            world.EndBattle();cases++;
        }
        Console.WriteLine($"BATTLE_END_ANIMATION_CONTRACTS_PASS cases={cases} real_party_animation=1 op21_no_reward_or_exit_change=1");
    }
}
