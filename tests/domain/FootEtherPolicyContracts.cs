// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class FootEtherPolicyContracts
{
    public static void Run(string image)
    {
        int checks = 0;
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
        var policy = new RouteFootEtherPolicy();
        Check(!policy.EtherTurn(0) && policy.EtherTurn(0) && !policy.EtherTurn(0) && policy.EtherTurn(0), "Offense does not alternate.");
        Check(!policy.EtherTurn(1), "Cadence leaked between actors.");
        Check(RouteFootEtherPolicy.Affordable(4,2,2) && !RouteFootEtherPolicy.Affordable(3,2,2) && RouteFootEtherPolicy.Affordable(2,2,0), "Healing reserve boundary.");
        Check(RouteFootEtherPolicy.OpponentSelectable(0x1000) && RouteFootEtherPolicy.OpponentSelectable(0x1001) && RouteFootEtherPolicy.OpponentSelectable(0x3000) && !RouteFootEtherPolicy.OpponentSelectable(0x3001) && !RouteFootEtherPolicy.OpponentSelectable(0x2000) && !RouteFootEtherPolicy.OpponentSelectable(0x5000) && !RouteFootEtherPolicy.OpponentSelectable(0x9000) && !RouteFootEtherPolicy.OpponentSelectable(0x4000), "Offensive target sides.");
        Check(RouteFootEtherPolicy.OpponentSelectable(0x1fff) && RouteFootEtherPolicy.OpponentSelectable(0x3080) && !RouteFootEtherPolicy.OpponentSelectable(0x3002) && !RouteFootEtherPolicy.OpponentSelectable(0x3004), "Preserve enemy-only shapes; mixed-side groups remain excluded.");
        Check(RouteFootEtherPolicy.OpponentMask(8) && RouteFootEtherPolicy.OpponentMask(24) && !RouteFootEtherPolicy.OpponentMask(9) && !RouteFootEtherPolicy.OpponentMask(0) && !RouteFootEtherPolicy.OpponentMask(1<<11), "Committed opponent mask bounds.");
        Check(RouteFootEtherPolicy.ValidTarget(3,8) && !RouteFootEtherPolicy.ValidTarget(0,1) && !RouteFootEtherPolicy.ValidTarget(3,9) && !RouteFootEtherPolicy.ValidTarget(-1,0), "Unsafe offensive targeting.");
        using var disc = XenoDisc.OpenImage(image);
        var world = XenoNewGame.Create(disc);
        var fight = BattleEncounter.FromDisc(world,disc,135,2);
        var state = fight.State; state.Cycle.Slot = 0;
        Check(fight.Techniques[0] is {Record:22,Cost:2,Descriptor:0x1000} && fight.TechniqueDealsEtherDamage(0), "Original foot Guided Shot record classification.");
        Check(!fight.TechniqueDealsEtherDamage(2), "Self/support Ether classified as HP damage.");
        Check(fight.Techniques[1] is {Record:23} && fight.TechniqueRestoresHp(1) && !fight.TechniqueDealsEtherDamage(1), "Original Inner Healing classification.");
        Check(fight.Techniques[2] is {Record:24,Descriptor:0x4000} && !fight.TechniqueRestoresHp(2), "Original Iron Valor is a self buff, not HP recovery.");
        policy.Observe(fight);
        policy.Arm(0,0,22);
        // An intent alone, enemy cast and physical attack do not become committed Ether attempts.
        policy.Observe(fight); Check(policy.Allowed(0,0), "Intent counted as a cast.");
        void Unrelated(BattleProgram program, int actor, long request)
        {
            var plan = new List<BattleAction> { new(BattleActionKind.Attack,DamageRecord:22,TargetMask:8) };
            state.Queue.Playback.Begin(ref plan); state.Queue.Playback.Advance();
            state.Queue.Actor = state[actor]; state.Queue.Program = program;
            state.Queue.Running = state.Queue.Requested = request;
            policy.Observe(fight); state.Displays.Begin(3,0,0,default); policy.Observe(fight);
            state.Queue.Completed = request; policy.Observe(fight);
            state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested); state.Queue.Playback.Advance();
        }
        Unrelated(BattleProgram.PlayerTechnique,3,1);
        Unrelated(BattleProgram.PlayerAttack,0,2);
        Check(policy.Allowed(0,0), "Enemy/physical queues consumed the armed Ether intent.");
        void Cast(long request, int kind, int amount)
        {
            var plan = new List<BattleAction> { new(BattleActionKind.Attack,DamageRecord:22,TargetMask:8), new(BattleActionKind.Return) };
            state.Queue.Playback.Begin(ref plan); state.Queue.Playback.Advance();
            state.Queue.Actor = state[0]; state.Queue.Program = BattleProgram.PlayerTechnique;
            state.Queue.Running = state.Queue.Requested = request;
            policy.Arm(0,0,22); policy.Observe(fight);
            // The original ability child can reach8B after the actor begins Return in the SAME queue.
            state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested); state.Queue.Playback.Advance();
            policy.Observe(fight);
            state.Displays.Begin(3,kind,amount,default); policy.Observe(fight); policy.Observe(fight);
            state.Queue.Completed = request; policy.Observe(fight);
            state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested); state.Queue.Playback.Advance();
        }
        Cast(3,4,0); Check(policy.Allowed(0,0), "One Miss blacklisted ability.");
        Cast(4,5,1); Check(policy.Allowed(0,0), "Positive half damage did not reset failed casts.");
        Cast(5,0,0); Check(policy.Allowed(0,0), "Popup serial counted more than once.");
        Cast(6,4,0); Check(!policy.Allowed(0,0) && policy.Allowed(1,0), "Two completed ineffective casts not scoped to actor/ability.");
        world.EndBattle();
        fight = BattleEncounter.FromDisc(world,disc,135,2); policy.Observe(fight);
        Check(policy.Allowed(0,0) && !policy.EtherTurn(0), "Policy leaked between encounters.");
        ComparisonFeedback(fight, Check);
        world.EndBattle();
        Console.WriteLine($"XENO_FOOT_ETHER_POLICY checks={checks} failed=0");
    }
    private static void ComparisonFeedback(BattleEncounter fight, Action<bool,string> check)
    {
        long request=10;
        RouteFootEtherPolicy Fresh()
        {
            var result=new RouteFootEtherPolicy();result.Observe(fight);
            result.PreparePhysicalPlan(0,fight.State[0].Character,0xe000,5,new[]{1,1,3});return result;
        }
        void Action(RouteFootEtherPolicy feedback,BattleProgram program,int amount,int mask=8,bool returns=true,bool reaction=false,int popupTarget=3,int secondAmount=-1,int extra=0,int record=22)
        {
            feedback.EtherTurn(0);
            var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:record,TargetMask:mask)};
            if(reaction)plan.Add(new(BattleActionKind.Animation){Owner=4});
            if(extra==1)plan.Add(new(BattleActionKind.Delay,Delay:1){Owner=5});
            if(extra==2)plan.Add(new(BattleActionKind.Attack,DamageRecord:1,TargetMask:mask){Owner=5});
            if(extra==3)plan.Add(new(BattleActionKind.CopyEnemy){Owner=5});
            if(extra==4)plan.Add(new(BattleActionKind.Attack,DamageRecord:1,TargetMask:mask));
            if(extra==5)plan.Add(new(BattleActionKind.Item));
            if(returns)plan.Add(new(BattleActionKind.Return));
            var q=fight.State.Queue;q.Playback.Begin(ref plan);q.Playback.Advance();q.Actor=fight.State[0];q.Program=program;q.Running=q.Requested=++request;
            if(program==BattleProgram.PlayerTechnique)feedback.Arm(0,0,22);
            feedback.Observe(fight);
            // A cue may arrive on Return; repeated serial observations must not sum/recount one episode.
            if(returns){q.Playback.Acknowledge(q.Playback.Requested);q.Playback.Advance();feedback.Observe(fight);}
            fight.State.Displays.Begin(popupTarget,0,amount,default,driver:false);feedback.Observe(fight);
            if(secondAmount>=0){fight.State.Displays.Begin(popupTarget,0,secondAmount,default,driver:false);feedback.Observe(fight);}
            for(int i=0;i<8;i++)feedback.Observe(fight);
            q.Completed=request;feedback.Observe(fight);
            while(q.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing){q.Playback.Acknowledge(q.Playback.Requested);q.Playback.Advance();}
        }
        // Original native nonstance Ramsus contributes exactly a foreign Delay after the owned record7.
        // That harmless row must not discard two visible finisher samples versus two weak Ether samples.
        var nativeDelay=Fresh();
        Action(nativeDelay,BattleProgram.PlayerAttack,55,extra:1,record:7);Action(nativeDelay,BattleProgram.PlayerTechnique,5);
        Action(nativeDelay,BattleProgram.PlayerAttack,57,extra:1,record:7);Action(nativeDelay,BattleProgram.PlayerTechnique,6);
        check(!nativeDelay.TryOffense(0,3,0),"Native foreign Delay discarded completed physical finisher samples");
        foreach(int extra in new[]{2,3,4,5})
        {
            var rejected=Fresh();
            Action(rejected,BattleProgram.PlayerAttack,59,extra:extra);Action(rejected,BattleProgram.PlayerTechnique,5);
            Action(rejected,BattleProgram.PlayerAttack,61,extra:extra);Action(rejected,BattleProgram.PlayerTechnique,6);
            check(rejected.TryOffense(0,3,0),"Foreign result/state change or multiple attacks became a physical sample");
        }
        var mixed=Fresh();
        Action(mixed,BattleProgram.PlayerAttack,59,mask:9,extra:1);Action(mixed,BattleProgram.PlayerTechnique,5);
        Action(mixed,BattleProgram.PlayerAttack,61,mask:9,extra:1);Action(mixed,BattleProgram.PlayerTechnique,6);
        check(mixed.TryOffense(0,3,0),"Mixed party/enemy physical targets became a comparison sample");
        var policy=Fresh();Action(policy,BattleProgram.PlayerAttack,95);Action(policy,BattleProgram.PlayerTechnique,1);
        check(policy.TryOffense(0,3,0),"Repeated popup observation fabricated two samples");
        Action(policy,BattleProgram.PlayerAttack,90);Action(policy,BattleProgram.PlayerTechnique,1);
        check(!policy.TryOffense(0,3,0)&&policy.TryOffense(0,4,0),"Completed visible samples did not scope physical preference to target");
        policy.EtherTurn(0);policy.EtherTurn(0);check(!policy.TryOffense(0,3,0),"Dominated Ether retried before four opportunities");
        policy.EtherTurn(0);policy.EtherTurn(0);check(policy.TryOffense(0,3,0),"Four-opportunity retrial missing");
        policy.PreparePhysicalPlan(0,fight.State[0].Character,0xe000,4,new[]{1,3});check(policy.TryOffense(0,3,0),"Changed AP/plan reused physical evidence");
        foreach(var mode in new[]{0,1,2})
        {
            policy=Fresh();
            Action(policy,BattleProgram.PlayerAttack,500,returns:mode!=0,reaction:mode==1,popupTarget:mode==2?4:3);
            Action(policy,BattleProgram.PlayerTechnique,1);
            Action(policy,BattleProgram.PlayerAttack,500,returns:mode!=0,reaction:mode==1,popupTarget:mode==2?4:3);
            Action(policy,BattleProgram.PlayerTechnique,1);
            check(policy.TryOffense(0,3,0),"Prelude/reaction/unrelated popup became physical evidence");
        }
        policy=Fresh();Action(policy,BattleProgram.PlayerAttack,60,secondAmount:60);Action(policy,BattleProgram.PlayerTechnique,50);
        Action(policy,BattleProgram.PlayerAttack,60,secondAmount:60);Action(policy,BattleProgram.PlayerTechnique,50);
        check(policy.TryOffense(0,3,0),"Repeated physical cues were summed instead of taking one episode maximum");
        policy=Fresh();Action(policy,BattleProgram.PlayerAttack,100);Action(policy,BattleProgram.PlayerTechnique,40,secondAmount:40);
        Action(policy,BattleProgram.PlayerAttack,100);Action(policy,BattleProgram.PlayerTechnique,40,secondAmount:40);
        check(!policy.TryOffense(0,3,0),"Repeated Ether cues were summed instead of taking one episode maximum");
        policy=Fresh();Action(policy,BattleProgram.PlayerAttack,95);Action(policy,BattleProgram.PlayerTechnique,1,mask:24);
        Action(policy,BattleProgram.PlayerAttack,95);Action(policy,BattleProgram.PlayerTechnique,1,mask:24);
        check(policy.TryOffense(0,3,0),"Multi-target Ether was compared as a single-target cast");
    }

}
