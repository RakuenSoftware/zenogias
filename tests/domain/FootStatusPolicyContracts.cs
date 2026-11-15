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
        policy=new();policy.Observe(fight);
        policy.Arm(state[0],22,4);policy.Disarm();Begin(BattleProgram.PlayerTechnique,0,22,16);policy.Observe(fight);state.Queue.Completed=request;policy.Observe(fight);Check(policy.Allowed(4),"Cancelled intent consumed later unrelated cast");
        policy.Arm(state[0],22,4);Begin(BattleProgram.PlayerTechnique,0,22,17);rejected=false;try{policy.Observe(fight);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Mixed party/enemy committed target accepted");
        policy=new();policy.Observe(fight);policy.Arm(state[0],22,4);Begin(BattleProgram.PlayerTechnique,0,22,8);rejected=false;try{policy.Observe(fight);}catch(InvalidOperationException){rejected=true;}Check(rejected,"Wrong selected enemy consumed attempt");
        world.EndBattle();fight=BattleEncounter.FromDisc(world,disc,152,13);policy.Observe(fight);Check(policy.Allowed(4),"Status attempts leaked between encounters");
        Console.WriteLine($"XENO_FOOT_STATUS_POLICY_PASS checks={checks}");
    }
}
