// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    /// <summary>One drawn battle frame of the battle loop. Readiness steps once per HUD tick of the frame
    /// (<paramref name="hudTicks"/>: 8008a9c0 runs once per vertical blank, BattleFrameClock.HudTicks, and calls the readiness
    /// step 8007171c in HUD mode 1) before the next actor is chosen; action playback waits on its exact renderer receipt.</summary>
    public CommandResult AdvanceTick(int hudTicks = 1)
    {
        if (hudTicks < 1) return new(false, "A battle frame runs at least one HUD tick (8008a9c0).");
        if (!ReferenceEquals(World.Battle,State)) return new(false,"The encounter has retired.");
        if(State.Script is {CombatActive:false})return CommandResult.Success;
        // The hit display's objects run in the battle frame's update pass when a playback runs it (BattlePlayback: 8001c964).
        if(!State.Displays.InFramePass)State.Displays.AdvanceTick();
        State.Selection.AdvanceTick();
        bool clockAdvanced=false;
        for (int transitions=0;transitions<32;transitions++)
        {
            var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.AdvanceTurn));if (!result.Succeeded) return result;
            // A call site of the battle loop handed the frame to the event program (AdvanceEvent runs the call).
            if(State.Script is {CombatActive:false})return CommandResult.Success;
            var cycle=State.Cycle;var queue=State.Queue;var timing=State.Timing;
            switch (cycle.Stage)
            {
                case TurnStage.Initialized:
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.InitializeReadiness));break;
                case TurnStage.Time:
                    if (clockAdvanced) return CommandResult.Success;
                    clockAdvanced=true;result=CommandResult.Success;
                    for(int tick=0;tick<hudTicks && result.Succeeded;tick++)
                    {
                        timing.Requested=checked(timing.Requested+1);
                        result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.TickReadiness));
                    }
                    break;
                case TurnStage.Selected:
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.SelectReady));break;
                case TurnStage.Status:
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.ExpireStatus,Target:State.StatusExpiration.Target));break;
                case TurnStage.Reloaded:
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.ReloadReadiness,Target:timing.ReloadTarget));break;
                case TurnStage.Active:
                case TurnStage.PostWait:
                    if (cycle.Stage==TurnStage.Active && cycle.Slot<3 && State.Controls.TurnSeen!=cycle.Requested)
                    {
                        // 80072090 / 800720a0: the command phase, or the turn the game plays for the member.
                        result=cycle.Kind==TurnKind.Automatic?AutomaticTurn():InitializePlayerControls();if (!result.Succeeded) return result;
                    }
                    // A Gear call (800826cc) holds the battle loop inside the command until its drawing has returned.
                    if (_boardingSlot>=0 && !FinishBoarding()) return CommandResult.Success;
                    if (queue.Requested==queue.Completed) return CommandResult.Success;
                    if (queue.Running!=queue.Requested)
                    {
                        var actor=queue.ExpectedActor;
                        if (actor==null || !ReferenceEquals(State[actor.Slot],actor)) return new(false,"The action has no current encounter owner.");
                        if (actor.Slot>=3)
                        {
                            result=Decide(actor.Slot,queue.ExpectedProgram);if (!result.Succeeded) return result;
                            // 80071d8c..80071de8: a skipped enemy turn decided (800799c8) but its plan is not played (80079778).
                            if (cycle.Kind==TurnKind.Skipped && queue.ExpectedProgram==BattleProgram.Turn) { queue.Running=queue.Completed=queue.Requested;break; }
                        }
                        result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.BeginSequence,actor));if (!result.Succeeded) return result;
                        result=Calculate(actor.Slot);if (!result.Succeeded) return result;
                        // 80079778 -> 80079674: every played mounted enemy Turn/EndTurn ends with 0x1b and 0xfe (Return),
                        // whose Gear animation 4 releases the bundle loaded by 800b8c28's 0x1a (opcode 06) before 800c0314 falls.
                        bool returnsHome=actor.Slot>=3 && actor.Mounted && queue.Playback.Preparation.Length>0 && queue.ExpectedProgram is BattleProgram.Turn or BattleProgram.EndTurn;
                        foreach(ref var action in queue.Playback.Preparation)
                            returnsHome|=action.Kind is BattleActionKind.Attack or BattleActionKind.Approach or BattleActionKind.Relocate or BattleActionKind.Item;
                        // An item input (8008b908) ends like the ability input: after its f5h record it advances the record
                        // index (+2da) and writes the return record (8008bba8..8008bbac -> 80080b64: kind feh, actor +0bh),
                        // whose playback restarts the actor's stance (a held item pose, e.g. Billy's 13h ending 81h, ends there).
                        bool continues=queue.ExpectedProgram==BattleProgram.PlayerAttack && State.RemainingAp>0 && actor.Hp>0 && (uint)State.SelectedTarget<11 && State[State.SelectedTarget].Hp>0 && !InputEndsTurn(actor);
                        if (returnsHome && queue.ExpectedProgram!=BattleProgram.PlayerApproach && queue.ExpectedProgram!=BattleProgram.PlayerReturn && !continues)
                            queue.Playback.AppendPrepared(new BattleAction(BattleActionKind.Return) { Home=actor.Home,Target=actor.CurrentTarget });
                        State.Records.Build(State,actor,queue.ExpectedProgram,cycle.Kind,queue.Playback.Preparation);
                    }
                    if (queue.Playback.AwaitingPlayback) return CommandResult.Success;
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.AdvanceSequence));if (!result.Succeeded) return result;
                    if (queue.Playback.Phase==SequencePhase.Playing) return CommandResult.Success;
                    result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.FinishSequence));
                    // Player AP choices own the remaining turn. Completing an animation does not end it.
                    if (cycle.Stage==TurnStage.Active && cycle.Slot<3)
                    {
                        if (queue.Program is BattleProgram.PlayerReturn or BattleProgram.PlayerItem or BattleProgram.PlayerTechnique or BattleProgram.PlayerCombo || queue.Program==BattleProgram.PlayerAttack && (State.RemainingAp<=0 || State[cycle.Slot].Hp<=0 || (uint)State.SelectedTarget>=11 || State[State.SelectedTarget].Hp<=0 || InputEndsTurn(State[cycle.Slot])))
                        {
                            cycle.Completed=cycle.Requested;
                            // 80080ac0 is the command epilogue, before the main loop's condition notice.
                            if(queue.Program==BattleProgram.PlayerCombo)State.Combo=false;
                        }
                        return result;
                    }
                    break;
                case TurnStage.Finished:return CommandResult.Success;
                // A follow-up pass (80072324) ended: the main loop draws its frame (800716d8) and passes again.
                case TurnStage.Check:return CommandResult.Success;
                // 800bfe48's end poses: the loop waits until the presenter has drawn them.
                case TurnStage.Poses:if (State.TurnEnd.Requested!=State.TurnEnd.Completed) return CommandResult.Success;break;
                default:return new(false,"No native handler owns this turn boundary.");
            }
            if (!result.Succeeded) return result;
        }
        return new(false,"Native combat exceeded its turn-boundary progression budget.");
    }
    /// <summary>
    /// Retail 80081fac stores the reaction's return (80079ab0 -> 80087af0) at [800c3eac]+2e5; 80082064 then returns
    /// the attacker home (80080b64) and closes the turn (+2e1), as when AP is exhausted. Only the on-foot input
    /// handler reads it: the Gear (80083f00) and auto-controlled (80080fec) callers drop the value.
    /// </summary>
    private bool ReactionEndsTurn(BattleParticipant actor)=>actor.Slot<3 && !actor.Mounted && State.Decisions.ReactionEndsTurn;
    /// <summary>80087af0 also returns 1 for a Deathblow (chain row+8 with its row learned): the same +2e5 path ends the input.
    /// The automatic turn (80080c94) plays one input and returns home (80080b64) whatever is left.</summary>
    private bool InputEndsTurn(BattleParticipant actor)=>State.Cycle.Kind==TurnKind.Automatic || ReactionEndsTurn(actor) || actor.Slot<3 && !actor.Mounted && State.Chain>=8;
    public bool CompletePlayback(long receipt)=>ReferenceEquals(World.Battle,State) && State.Queue.Playback.Acknowledge(receipt);
}
