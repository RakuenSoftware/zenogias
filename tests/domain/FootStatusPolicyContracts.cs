// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;
internal static class FootStatusPolicyContracts
{
    public static void Run(string image)
    {
        int checks=0;void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;}
        using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);
        world.Roster.SetActive(new[]{3});foreach(var actor in world.Roster.Active)actor.Available=true;
        var fight=BattleEncounter.FromDisc(world,disc,152,13);var state=fight.State;state.Cycle.Slot=0;
        Check(fight.TechniqueLowersPhysicalAccuracy(0),"Original WildSmile missing supported accuracy-down metadata");
        Check(!fight.TechniqueLowersPhysicalAccuracy(1) && fight.TechniqueDealsEtherDamage(1),"HeavenCent confused with accuracy-down");
        var policy=new RouteFootStatusPolicy();policy.Observe(fight);
        Check(policy.Allowed(3)&&policy.Allowed(4)&&!policy.Allowed(0)&&!policy.Allowed(-1),"Initial enemy-only attempt eligibility");
        policy.Arm(state[0],22,4);policy.Observe(fight);Check(policy.Allowed(4),"Intent consumed attempt");
        long request=0;
        void Begin(BattleProgram kind,int actor,int record,int mask)
        {
            var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:record,TargetMask:mask),new(BattleActionKind.Return)};
            var q=state.Queue;while(q.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing){q.Playback.Acknowledge(q.Playback.Requested);q.Playback.Advance();}q.Playback.Begin(ref plan);q.Playback.Advance();q.Actor=state[actor];q.Program=kind;q.Running=q.Requested=++request;
        }
        Begin(BattleProgram.PlayerAttack,0,22,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);Check(policy.Allowed(4),"Physical queue consumed status intent");
        Begin(BattleProgram.PlayerTechnique,3,22,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);Check(policy.Allowed(4),"Enemy queue consumed status intent");
        Begin(BattleProgram.PlayerTechnique,0,23,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);Check(policy.Allowed(4),"Different record consumed status intent");
        Begin(BattleProgram.PlayerTechnique,0,22,16);policy.Observe(fight);Check(policy.Allowed(4),"Unfinished cast consumed attempt");
        // Outcome and popup are deliberately absent: one completed attempt is sufficient even on native Miss.
        state.Queue.Completed=request;policy.Observe(fight);policy.Observe(fight);
        Check(!policy.Allowed(4)&&policy.Allowed(3),"Completed cast not scoped to enemy target");
        bool rejected=false;try{policy.Arm(state[0],22,4);}catch(ArgumentException){rejected=true;}Check(rejected,"Another party caster could repeat the completed enemy attempt");
        // Labelled public-presentation method receipts, not a playing campaign or hidden status inspection.
        int clearRecord=-1;for(int record=0;record<256;record++)if(fight.RecordRemovesPhysicalAccuracy(state[3],record)){clearRecord=record;break;}
        Check(clearRecord>=0,"Original supported common cleanse metadata missing");
        Check(!fight.RecordRemovesPhysicalAccuracy(state[0],22),"Accuracy application confused with removal");
        BattlePresentedAction Receipt(bool name,bool attack,int mask)=>new(request,BattleProgram.Turn,3,state[3].Character,name,false,attack,attack,mask);
        Begin(BattleProgram.Turn,3,clearRecord,16);policy.Observe(fight,Receipt(false,true,16));state.Queue.Completed=request;policy.Observe(fight);
        Check(!policy.Allowed(4),"Unpresented action invalidated enemy attempt");
        Begin(BattleProgram.Turn,3,clearRecord,16);policy.Observe(fight,Receipt(true,false,16));state.Queue.Completed=request;policy.Observe(fight);
        Check(!policy.Allowed(4),"Future/unplayed Attack invalidated enemy attempt");
        Begin(BattleProgram.Turn,3,clearRecord,1);policy.Observe(fight,Receipt(true,true,1));state.Queue.Completed=request;policy.Observe(fight);
        Check(!policy.Allowed(4),"Cleanse on another recipient invalidated enemy attempt");
        Begin(BattleProgram.Turn,3,clearRecord,16);var clearReceipt=Receipt(true,true,16);policy.Observe(fight,clearReceipt);
        Check(!policy.Allowed(4),"Incomplete public cleanse invalidated enemy attempt");
        state.Queue.Completed=request;policy.Observe(fight,clearReceipt);policy.Observe(fight,clearReceipt);
        Check(policy.Allowed(4),"Completed public cleanse did not permit one new attempt");
        policy.Arm(state[0],22,4);Begin(BattleProgram.PlayerTechnique,0,22,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);
        Check(!policy.Allowed(4),"Reapplication was not bounded by completion");
        policy.Observe(fight,clearReceipt);Check(!policy.Allowed(4),"Stale public cleanse permitted repeated casts");
        policy=new();policy.Observe(fight);
        policy.Arm(state[0],22,4);policy.Disarm();Begin(BattleProgram.PlayerTechnique,0,22,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);Check(policy.Allowed(4),"Cancelled intent consumed later unrelated cast");
        policy.Arm(state[0],22,4);Begin(BattleProgram.PlayerTechnique,0,22,17);rejected=false;try{policy.Observe(fight);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Mixed party/enemy committed target accepted");
        policy=new();policy.Observe(fight);policy.Arm(state[0],22,4);Begin(BattleProgram.PlayerTechnique,0,22,8);rejected=false;try{policy.Observe(fight);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Wrong selected enemy consumed attempt");
        world.EndBattle();fight=BattleEncounter.FromDisc(world,disc,152,13);policy.Observe(fight);Check(policy.Allowed(4),"Status attempts leaked between encounters");
        Console.WriteLine($"XENO_FOOT_STATUS_POLICY_PASS checks={checks}");
    }
}
