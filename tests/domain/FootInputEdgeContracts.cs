// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Unit command-phase/playback fixtures over original disc tables, not a campaign result.</summary>
internal static class FootInputEdgeContracts
{
    public static void Run(string image)
    {
        int checks=0;
        void Check(bool ok,string why) { if(!ok)throw new Exception(why);checks++; }
        using var disc=XenoDisc.OpenImage(image);
        var world=XenoNewGame.Create(disc);var bart=world.Roster.Get(3);
        bart.Available=true;bart.Mounted=false;bart.Hp=bart.MaxHp=170;bart.Ep=0;bart.MaxEp=25;
        bart.ApPerTurn=5;bart.Abilities0=0x8000;bart.Abilities1=0;
        world.Roster.SetActive(new[]{3});
        var fight=BattleEncounter.FromDisc(world,disc,152,13);var state=fight.State;
        if(state.Script is {} script)script.CombatActive=true;
        state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Kind=TurnKind.Command;
        state.Cycle.Slot=0;state.Cycle.Requested=1;state.Cycle.Completed=0;
        state.Controls.TurnSeen=1;state.Controls.Menu=1;state.Controls.Ready=true;state.SelectedTarget=4;
        state.RemainingAp=5;state[0].CommandTable=0;
        var player=new RouteBattlePlayer(_=>{});
        int Pad(string? action)=>action==null?0:RouteBattlePlayer.Mask(action);
        string? Step() { string? action=player.Step(fight);fight.SetButtons(Pad(action));return action; }
        // Queue playback is explicitly advanced/acknowledged by this unit fixture. No renderer/damage result is simulated.
        void StartPlayback()
        {
            var queue=state.Queue;queue.Running=queue.Requested;queue.Actor=queue.ExpectedActor;queue.Program=queue.ExpectedProgram;
            queue.Playback.Begin(ref state.PlayerPlan);queue.Playback.Advance();
        }
        void FinishPlayback()
        {
            var queue=state.Queue;
            while(queue.Playback.Phase==SequencePhase.Playing)
            { Check(queue.Playback.Acknowledge(queue.Playback.Requested),"Fixture lost its playback receipt");queue.Playback.Advance(); }
            queue.Completed=queue.Running;
        }
        void NeutralPlayback(string name)
        {
            for(int tick=0;tick<18;tick++)Check(Step()==null && state.Controls.Buttons==0,name+" leaked a held/passive confirm");
        }
        Check(fight.PlayerCanAct,"Native foot fixture has no command ownership");
        Check(Step()=="ui_accept" && state.Queue.ExpectedProgram==BattleProgram.PlayerApproach && !fight.PlayerCanAct,"Controller did not prime an accepted Approach confirm");
        StartPlayback();NeutralPlayback("Approach");FinishPlayback();
        Check(fight.PlayerCanAct && state.Controls.AttackPage,"Approach did not return to the original attack page");
        Check(Step()=="field_jump" && state.RemainingAp==4 && state.InputCount==1 && state.InputCodes[0]==2,"Planned Light was not accepted as the first native input");
        Check(state.PlayerPlan.Exists(action=>action.Kind==BattleActionKind.Attack && action.DamageRecord==0),"Accepted Light did not queue original basic record0");
        StartPlayback();NeutralPlayback("Light");FinishPlayback();
        Check(fight.FootDeathblowRow(state[0],3)==0,"Original learned Hagan row is unavailable after Light");
        Check(Step()=="ui_accept" && state.DeathblowsTriggered==1 && state.InputCount==2 && state.InputCodes[1]==0,"Fresh Strong edge was refused or failed to trigger the original Deathblow");
        Check(state.PlayerPlan.Exists(action=>action.Kind==BattleActionKind.Attack && action.DamageRecord==7),"Accepted Strong failed to queue original Hagan record7");
        StartPlayback();NeutralPlayback("Strong");FinishPlayback();
        // Explicit public phase fixtures ensure the neutral gate leaves each confirm-owning mode available.
        bool Pulses(Action configure,string name)
        {
            configure();var passive=new RouteBattlePlayer(_=>{});bool pressed=false,released=false;
            for(int tick=0;tick<24;tick++){string? action=passive.Step(fight);pressed|=action=="ui_accept";released|=action==null;}
            Check(pressed && released,name+" lost its normal confirm/release pulses");return pressed;
        }
        Pulses(()=>{state.Cycle.Completed=state.Cycle.Requested;state.Message.Stage=BattleMessage.Step.Shown;},"Completed command condition message");
        Pulses(()=>{state.Cycle.Completed=0;state.Script!.CombatActive=false;},"Event dialogue");
        Pulses(()=>{state.Script!.CombatActive=true;state.Cycle.Stage=TurnStage.Finished;state.Phase=BattlePhase.Victory;},"Result screen");
        world.EndBattle();
        Console.WriteLine($"XENO_FOOT_INPUT_EDGE checks={checks} failed=0 actual_codes=2,0 deathblow_record=7 triggered=1 unit_fixture=1");
    }
}
