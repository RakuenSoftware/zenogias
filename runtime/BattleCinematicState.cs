using System;
using System.Numerics;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Source cutscene scheduling and Gear animation ownership. Party statistics remain on XenoWorld.Roster.</summary>
public sealed class BattleCinematicState
{
    public readonly short[] Variables=new short[512];
    public bool CombatActive=true;
    public int CameraMode=1;
    public FieldDestination? ReturnDestination;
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
