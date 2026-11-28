// SPDX-License-Identifier: AGPL-3.0-only
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>The result byte the field reads after a battle (800594d0, published to script variable 0x46 by 800a314c).</summary>
public enum BattleExit : byte { Victory=0, GameOver=1, Escape=2, ScriptedDefeat=3 }
/// <summary>800b853c's presentation selector, independent of the field result byte.</summary>
public enum BattleEndAnimation : byte { Victory=0, None=1, Escape=2 }

public sealed partial class BattleEncounter
{
    /// <summary>Script variable that mirrors the battle result byte for the field (800a3148..800a3150).</summary>
    public const int FieldResultVariable=0x46;
    public BattleExit Exit=>(BattleExit)State.Rewards.ExitMode;
    /// <summary>80071560..715a0, read after the closing event: OP21 overrides the party poses/fader, never the result.
    /// The selector s3 starts 1 (80070f48); only a victory clears it (8007148c..80071494) and an escape sets 2 (80071570),
    /// so a defeat, game over or OP25's scripted one (80071438 leaves s3 alone), plays no end pose.</summary>
    public BattleEndAnimation EndAnimation => SelectEndAnimation(State);
    public static BattleEndAnimation SelectEndAnimation(BattleState state) => state.Script is { SkipEndAnimations:true }
        ? BattleEndAnimation.None : (BattleExit)state.Rewards.ExitMode switch
        { BattleExit.Victory=>BattleEndAnimation.Victory, BattleExit.Escape=>BattleEndAnimation.Escape, _=>BattleEndAnimation.None };

    /// <summary>Retail battle end, 800713d4..80071558, once the outcome's playback has retired. An escape returns 2
    /// and a defeat 1 (game over) without another run of the event. A victory returns 0. A defeat in a battle whose
    /// event executed OP25 returns 3 with the end byte rewritten to 1, so nothing is awarded (801e2644). After a
    /// victory or such a defeat the event runs once more, unless it ended the battle itself without ever halting
    /// (800714c0..800714d8): variable 0 becomes 0xff, variables 16..18 the knock-out bit of each party member and
    /// of its Gear, the halt is cleared and the interpreter runs to the next OP22. An OP37 (801e74b8) during that run only
    /// cancels the awards. Returns true once the result program may follow.</summary>
    public bool AdvanceClosing()=>ReferenceEquals(World.Battle,State) && AdvanceClosing(State);
    public static bool AdvanceClosing(BattleState State)
    {
        if (State.Cycle.Stage!=TurnStage.Finished) return false;
        var script=State.Script is { EventInstalled:true } installed?installed:null;var rewards=State.Rewards;
        if (script is { Closing:BattleClosing.Running })
        {
            if (!script.CombatActive) return false;
            script.Closing=BattleClosing.Finished;
        }
        else if (script is not { Closing:BattleClosing.Finished })
        {
            bool scripted=script is { ScriptedDefeat:true };
            if (State.Phase==BattlePhase.Defeat && scripted) rewards.ResultCode=1;
            rewards.ExitMode=(int)(State.Phase switch
            {
                BattlePhase.Victory=>BattleExit.Victory,
                BattlePhase.Escaped=>BattleExit.Escape,
                BattlePhase.Defeat=>scripted?BattleExit.ScriptedDefeat:BattleExit.GameOver,
                _=>throw new System.InvalidOperationException("A finished encounter has no outcome.")
            });
            if (script==null) return true;
            if ((BattleExit)rewards.ExitMode is BattleExit.Victory or BattleExit.ScriptedDefeat && (script.HaltedByScript || !script.EndRequested))
            {
                script.Variables[0]=0xff;
                for (int slot=0;slot<3;slot++)
                {
                    var member=State[slot];
                    script.Variables[16+slot]=member.Filled?unchecked((short)((member.Character.Status7c|member.Character.Gear.Status7c)&0x8000)):(short)0;
                }
                script.BeginClosingRun();return false;
            }
            script.Closing=BattleClosing.Finished;
        }
        if (script is { EndRequested:true }) rewards.Cancelled=true;
        return true;
    }
}
