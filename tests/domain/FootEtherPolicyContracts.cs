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
        Check(RouteFootEtherPolicy.OpponentOnly(0x1000) && RouteFootEtherPolicy.OpponentOnly(0x1001) && !RouteFootEtherPolicy.OpponentOnly(0x3000) && !RouteFootEtherPolicy.OpponentOnly(0x4000), "Offensive target sides.");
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
        world.EndBattle();
        Console.WriteLine($"XENO_FOOT_ETHER_POLICY checks={checks} failed=0");
    }
}
