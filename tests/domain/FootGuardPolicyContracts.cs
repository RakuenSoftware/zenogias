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
        var pose = Seen(1); guard.Observe(fight, pose);
        Check(!guard.AvoidPhysical(4), "An unfinished displayed pose armed caution.");
        state.Queue.Completed = 1; guard.Observe(fight, pose);
        Check(guard.AvoidPhysical(4) && !guard.AvoidPhysical(5), "Completed named default pose did not arm its own target.");
        Completed(Seen(2, name: false, pose: false)); Check(guard.AvoidPhysical(4), "Quiet stance turn lost caution.");
        Completed(Seen(3, slot: 5)); Check(guard.AvoidPhysical(4), "Another enemy's named buff cleared target caution.");
        Completed(Seen(4, attack: true)); Check(guard.AvoidPhysical(4), "Foreign-owner inline attack cleared the turn actor's caution.");
        for (int n = 0; n < 4; n++) { Check(guard.AvoidPhysical(4), "Guard budget ended before four committed Guards."); guard.GuardAttempted(4); }
        Check(!guard.AvoidPhysical(4), "A support-only pose could stall indefinitely.");
        Completed(Seen(5)); Check(!guard.AvoidPhysical(4), "Repeated pose renewed an exhausted budget.");
        Completed(Seen(6, name: false, pose: false, attack: true, ownAttack: true)); Check(!guard.AvoidPhysical(4), "Observed recovery attack retained caution.");
        Completed(Seen(7)); Check(guard.AvoidPhysical(4), "A new stance after an actual attack did not get a new budget.");
        Completed(Seen(8, name: false, pose: false, attack: true, ownAttack: true));
        guard.Observe(fight, Seen(7)); Check(!guard.AvoidPhysical(4), "A stale completed pose rearmed caution.");
        Check(guard.AvoidPhysical(5) && !guard.AvoidPhysical(4), "Unrelated support caution forced Guard on the selected enemy.");
        Completed(Seen(9, pose: false)); Check(!guard.AvoidPhysical(4), "A name without a default pose armed caution.");
        Completed(Seen(10, name: false)); Check(!guard.AvoidPhysical(4), "An unnamed pose armed caution.");
        Completed(Seen(11, attack: true, ownAttack: true)); Check(!guard.AvoidPhysical(4), "A named pose followed by an actual attack armed caution.");
        Completed(Seen(12, program: BattleProgram.EndTurn)); Check(!guard.AvoidPhysical(4), "A reaction/end-turn cue was mistaken for an own turn.");
        var wrong = Seen(13) with { Actor = state[5].Character }; Completed(wrong); Check(!guard.AvoidPhysical(4), "A foreign identity at the same slot armed caution.");
        state[4].SetBody(true); Completed(Seen(14)); Check(!guard.AvoidPhysical(4), "A Gear pose entered foot guard policy."); state[4].SetBody(false);
        // Completion of a cached aggregate survives the next queue's first public presentation.
        var partial = Seen(15, pose: false); guard.Observe(fight, partial);
        var final = Seen(15); guard.Observe(fight, final); state.Queue.Completed = 15;
        guard.Observe(fight, Seen(16, slot: 5, name: false, pose: false)); Check(guard.AvoidPhysical(4), "Next queue replaced a pending completed stance.");
        var other = Fixture(); guard.Observe(other, default); Check(!guard.AvoidPhysical(4), "A new encounter borrowed stale enemy identity/caution.");
        guard.Observe(other, final); Check(!guard.AvoidPhysical(4), "An old encounter's receipt armed a replacement enemy.");
        var fresh = new BattlePresentedAction(1, BattleProgram.Turn, 4, other.State[4].Character, true, true, false, false, 0);
        other.State.Queue.Completed = 1; guard.Observe(other, fresh); Check(guard.AvoidPhysical(4), "Stale foreign identity poisoned the new encounter queue sequence.");
        Check(!guard.AvoidPhysical(-1) && !guard.AvoidPhysical(0) && !guard.AvoidPhysical(11), "Invalid/party target accepted.");
        Console.WriteLine($"XENO_FOOT_GUARD_POLICY checks={checks} failed=0");
    }
}
