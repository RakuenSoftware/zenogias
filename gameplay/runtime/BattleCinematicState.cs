// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Source cutscene scheduling and Gear animation ownership. Party statistics remain on XenoWorld.Roster.</summary>
public sealed class BattleCinematicState
{
    public readonly short[] Variables=new short[512];
    private bool _combatActive=true;
    /// <summary>False while the event program owns the frame. The battle loop only asks for a run of the event
    /// (80071e14, 80072110, 80079db0, and an enemy decision's variable write before them); the interpreter refuses
    /// one while the event is halted (801e87d0), so a halted event stays out of combat until battle end.</summary>
    public bool CombatActive { get=>_combatActive; set { if(value || !Halted)_combatActive=value; } }
    /// <summary>The halt byte (event state +0x800) that OP20 (801e746c) and OP37 (801e74b8) set; battle end clears it before the closing run (800714e8).</summary>
    public bool Halted { get; private set; }
    /// <summary>800c3d44: an OP20 halted this event at some point of the battle.</summary>
    public bool HaltedByScript { get; private set; }
    /// <summary>800c3d5c (OP25): a defeat returns result 3 to the field instead of ending the game.</summary>
    public bool ScriptedDefeat;
    /// <summary>800d2d50 (OP21): selector 1 at 800715a0 skips the party's end animations; outcomes and rewards are unchanged.</summary>
    public bool SkipEndAnimations;
    /// <summary>800d2fc4 (OP37, 801e74b8): the event ended the battle; the result program awards and shows nothing.</summary>
    public bool EndRequested { get; private set; }
    public BattleClosing Closing;
    /// <summary>The formation's event program is installed with the encounter (`battle_script`). An encounter
    /// installed without it has nothing to run at battle end.</summary>
    public bool EventInstalled;
    public void Halt() { Halted=true;HaltedByScript=true; }
    public void RequestEnd() { EndRequested=true;Halted=true; }
    /// <summary>Battle end 800714e8: clear the halt and hand the frame to the event until its next OP22.</summary>
    public void BeginClosingRun() { Halted=false;_combatActive=false;Closing=BattleClosing.Running; }
    public int CameraMode=1;
    public FieldDestination? ReturnDestination;
    /// <summary>Event OP49 (801e7424): the field return byte 8005942c.</summary>
    public BattleReturnMode FieldReturn;
    /// <summary>Event OP24 (801e7700): the formation the main loop starts after this battle instead of the field.</summary>
    public ChainedBattle? Chain;
    /// <summary>Event OP24 (801e7700): the entry mode byte 8005954c it wrote, whether or not it queued a formation; the
    /// battle's return hands it to the field's <see cref="BattleEntryRegisters.Selected"/>.</summary>
    public BattleEntryMode? SelectedEntry;
    public CinematicActorState[] Actors = [];
    public long Tick, Phase = -1, Quotient, GearTicket;
    public long[] ActorSteps = [], ChoreographyRequests = [];
    public GearControllerState[] Gears = [];
    public GearProgramState[] GearPrograms = [];
    public GearCallbackRun[] CallbackRuns = [];
    public GearTimelineRun[] TimelineRuns = [];
    public ChoreographyRun[] ChoreographyRuns = [];
    public GearInvocation[] Invocations = [];
    public GearFlushState[] Flushes = [];
    public FieldDialogueStyle Dialogue = new() { X = 32767, Y = 32767, Width = 16, Height = 8, Flags = 496 };
    public CinematicResult Result;
    public CinematicResultPresentation ResultPresentation;
    public PresentationReceipt? ReturnReceipt { get; private set; }
    public bool ReturnToTitle { get; private set; }
    public bool RequestReturn(in PresentationReceipt receipt,bool title)
    {
        if (ReturnReceipt.HasValue || !receipt.Awaited) return false;
        ReturnReceipt=receipt; ReturnToTitle=title; return true;
    }
    public bool CancelReturn(in PresentationReceipt receipt)
    {
        if (ReturnReceipt!=receipt) return false;
        ReturnReceipt=null; ReturnToTitle=false; return true;
    }
}
/// <summary>The event's last run at battle end (80071498..80071558).</summary>
public enum BattleClosing : byte { Pending, Running, Finished }
public enum CinematicOutcome : byte { None, Success, Defeat, Escape }
public readonly record struct CinematicResult(CinematicOutcome Outcome);
public readonly record struct CinematicResultPresentation(bool Silent);

public sealed class CinematicActorState
{
    public long LastEntry, SelectedSlot, SelectedSteps = -1;
    public readonly CinematicScriptSlot[] Slots = new CinematicScriptSlot[8];
}
public struct CinematicScriptSlot { public long Routine, Priority; }
public readonly record struct GearBankSelection(int? Bank);
public readonly record struct GearTargetSelection(string? Actor);
public sealed class GearControllerState
{
    public GearBankSelection Bank;
    public bool Ready, Busy, Defer, Facing;
    public string Target = "", WaitMode = "clip", Owner = "", AnchorActor = "";
    public GearTargetSelection TargetSnapshot;
    public Vector3 Anchor;
    public double Step = 1d / 64, CameraHeight;
    public long RandomValue, Generation, Initialized, Done, Ticket, CompletedTicket;
    public readonly GearQueueEntry[] Queue = new GearQueueEntry[4];
    public readonly GearCallbackState Distance = new(), Timer = new(), Ground = new();
    public string Timeline = "";
    public long TimelineSerial, HitType;
    public bool TimelineActive;
    public double Volume = 1;
}
public struct GearQueueEntry { public string Variant; public long Action, Ticket; }
public sealed class GearCallbackState
{
    public long Serial, Ready, Consumed, Destination, Ticks = 1;
    public bool Active;
    public double Radius;
}
public sealed class GearProgramState { public long Generation; public long[] LoopCounters=[]; }
public sealed class GearCallbackRun { public long Running, Completed; }
public sealed class GearTimelineRun { public long Serial; }
public sealed class ChoreographyRun { public long Running, Completed; }
public sealed class GearInvocation { public long Ticket; }
public sealed class GearFlushState { public long Requested, Consumed; }
