// SPDX-License-Identifier: AGPL-3.0-only
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    private static readonly CommandStep<XenoWorld,CombatCommand>[] PrepareAwards=
    [
        new(new(CombatOperation.AwardResults)),new(new(CombatOperation.CommitRewardGold)),new(new(CombatOperation.ApplyLevels)),
        new(new(CombatOperation.ApplyUnlocks)),new(new(CombatOperation.ApplyApLevels)),new(new(CombatOperation.RollDrops)),new(new(CombatOperation.PublishNotices))
    ];
    public CommandResult PrepareResults()
    {
        if (!ReferenceEquals(World.Battle,State) || State.Phase!=BattlePhase.Victory || State.Cycle.Stage!=TurnStage.Finished || State.Queue.Requested!=State.Queue.Completed) return new(false,"Victory has not completed its action playback.");
        return Commands.ExecuteSteps(World,PrepareAwards);
    }
    public CommandResult DeliverResults()
    {
        var rewards=State.Rewards;
        if (!ReferenceEquals(World.Battle,State) || !rewards.Ready || !rewards.LevelsApplied || !rewards.UnlocksApplied || !rewards.ApLevelsApplied || !rewards.DropsReady || !rewards.NoticesReady) return new(false,"The original result stages have not completed.");
        return Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.DeliverResults,Categories:_rewardCategories));
    }
    public CommandResult FinalizeResults()
    {
        if (!ReferenceEquals(World.Battle,State) || State.Cycle.Stage!=TurnStage.Finished || State.Queue.Requested!=State.Queue.Completed || State.Queue.Playback.AwaitingPlayback || !(State.Phase is BattlePhase.Escaped or BattlePhase.Defeat || State.Phase==BattlePhase.Victory && (State.Rewards.Delivered || State.Rewards.Cancelled))) return new(false,"The current outcome has not completed result delivery.");
        return Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.FinalizeResults));
    }
    public CommandResult Escape()
    {
        if (!PlayerCanAct) return new(false,"No current player turn can attempt escape.");
        return Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.AttemptEscape,State[State.Cycle.Slot]));
    }
}
