// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

internal static class FootGuardPolicyContracts
{
    public static void Run(string image)
    {
        int checks = 0; void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
        using var disc = XenoDisc.OpenImage(image);
        BattleEncounter Fixture() => BattleEncounter.FromDisc(XenoNewGame.Create(disc), disc, 152, 13);
        var fight = Fixture(); var state = fight.State; var guard = new RouteFootGuardPolicy();
        BattlePresentedAction Seen(long queue, int slot = 4, bool name = true, bool pose = true, bool attack = false, bool ownAttack = false, BattleProgram program = BattleProgram.Turn) =>
            new(queue, program, slot, state[slot].Character, name, pose, attack, ownAttack, 0);
        void Completed(BattlePresentedAction action) { state.Queue.Completed = action.QueueId; guard.Observe(fight, action); }
        void Quiet(long queue, int slot = 4, BattleProgram program = BattleProgram.Turn)
        { state.Queue.Actor = state[slot]; state.Queue.Program = program; state.Queue.Running = state.Queue.Completed = queue; guard.Observe(fight, default); }
        var pose = Seen(1); guard.Observe(fight, pose);
        Check(!guard.AvoidPhysical(4), "Unfinished pose armed caution.");
        state.Queue.Completed = 1; guard.Observe(fight, pose);
        Check(guard.AvoidPhysical(4) && !guard.AvoidPhysical(5), "Named default pose did not arm only its own target.");
        for (long q = 2; q < 8; q++) Quiet(q, 0, BattleProgram.PlayerReturn);
        Check(guard.AvoidPhysical(4), "Fast player Guards exhausted an enemy-turn bound.");
        Quiet(8); Check(guard.AvoidPhysical(4), "First completed quiet turn expired caution.");
        for (int n = 0; n < 10; n++) guard.Observe(fight, default);
        Check(guard.AvoidPhysical(4), "Repeated polling counted the same quiet queue twice.");
        Completed(Seen(9)); Check(guard.AvoidPhysical(4), "Repeated named pose renewed/expired instead of consuming one turn.");
        Completed(Seen(10, slot: 5)); Check(guard.AvoidPhysical(4), "Another enemy's buff changed target caution.");
        Completed(Seen(11, attack: true)); Check(guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "Foreign inline attack cleared caution or created recovery.");
        Quiet(12); Check(guard.AvoidPhysical(4), "Third quiet own turn expired the four-turn bound.");
        Quiet(13); Check(!guard.AvoidPhysical(4), "Support-only turns could stall indefinitely.");
        Completed(Seen(14)); Check(!guard.AvoidPhysical(4), "Repeated pose renewed an exhausted bound.");
        Completed(Seen(15, name: false, pose: false, attack: true, ownAttack: true));
        Check(!guard.AvoidPhysical(4) && guard.RecoveryOpening(4), "Observed own recovery attack did not create one opening.");
        guard.PhysicalCommitted(4, state[5].Character); Check(guard.RecoveryOpening(4), "Foreign target identity consumed an opening.");
        guard.PhysicalCommitted(5, state[5].Character); Check(guard.RecoveryOpening(4), "Other target's physical commitment consumed this opening.");
        guard.PhysicalCommitted(4, state[4].Character); Check(!guard.RecoveryOpening(4), "Actual same-target physical commitment did not consume opening.");
        Completed(Seen(16, name: false, pose: false, attack: true, ownAttack: true)); Check(!guard.RecoveryOpening(4), "Ordinary attack without prior caution created a new opening.");
        Completed(Seen(17)); Completed(Seen(18, name: false, pose: false, attack: true, ownAttack: true)); Check(guard.RecoveryOpening(4), "New stance/recovery failed to create another opening.");
        Completed(Seen(19)); Check(guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "A new visible stance retained an old opening.");
        guard.Observe(fight, Seen(18, name: false, pose: false, attack: true, ownAttack: true)); Check(guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "Stale recovery cleared a newer stance.");
        Completed(Seen(20) with { Actor = state[5].Character }); Check(guard.AvoidPhysical(4), "Foreign receipt identity changed target caution.");
        state[4].SetBody(true); Completed(Seen(21)); Check(!guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "Gear body inherited foot caution/opening."); state[4].SetBody(false);
        Completed(Seen(22, pose: false)); Check(!guard.AvoidPhysical(4), "Name without default pose armed caution.");
        Completed(Seen(23, name: false)); Check(!guard.AvoidPhysical(4), "Unnamed pose armed caution.");
        Completed(Seen(24, attack: true, ownAttack: true)); Check(!guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "Named actual attack created stance/opening.");
        Completed(Seen(25, program: BattleProgram.EndTurn)); Check(!guard.AvoidPhysical(4), "End-turn/reaction cue armed caution.");
        var partial = Seen(26, pose: false); guard.Observe(fight, partial); guard.Observe(fight, Seen(26)); state.Queue.Completed = 26;
        guard.Observe(fight, Seen(27, slot: 5, name: false, pose: false)); Check(guard.AvoidPhysical(4), "Next queue replaced pending completed stance.");
        var other = Fixture(); guard.Observe(other, default); Check(!guard.AvoidPhysical(4) && !guard.RecoveryOpening(4), "New encounter borrowed caution/opening.");
        guard.Observe(other, Seen(26)); var fresh = new BattlePresentedAction(1, BattleProgram.Turn, 4, other.State[4].Character, true, true, false, false, 0);
        other.State.Queue.Actor = other.State[4]; other.State.Queue.Program = BattleProgram.Turn; other.State.Queue.Running = other.State.Queue.Completed = 1; guard.Observe(other, fresh);
        Check(guard.AvoidPhysical(4), "Stale identity poisoned new encounter or quiet fallback overwrote its genuine cue.");
        other.State.Queue.Running = 2; other.State.Queue.Completed = 1; guard.Observe(other, default); Check(guard.AvoidPhysical(4), "An unfinished quiet queue consumed the bound.");
        for (long q = 2; q <= 4; q++) { other.State.Queue.Running = other.State.Queue.Completed = q; guard.Observe(other, default); }
        Check(guard.AvoidPhysical(4), "Initial stance consumed its own four-turn bound.");
        other.State.Queue.Running = other.State.Queue.Completed = 5; guard.Observe(other, default); Check(!guard.AvoidPhysical(4), "Fourth actual quiet turn did not expire the bound.");
        other.State.Queue.Actor = other.State[10]; other.State.Queue.Running = other.State.Queue.Completed = 6; guard.Observe(other, default); Check(!guard.RecoveryOpening(4), "An empty queue owner created recovery.");
        Check(!guard.AvoidPhysical(-1) && !guard.AvoidPhysical(0) && !guard.RecoveryOpening(11), "Invalid/party target accepted.");
        Console.WriteLine($"XENO_FOOT_GUARD_POLICY checks={checks} failed=0");
    }
}
