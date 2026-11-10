using System;
using Wol.Engine.Flow;

namespace Xeno;

public sealed record FieldMoviePlan(string Asset, int FirstFrame, int FinalFrame, bool Skippable, int Mode, int FileNumber, int SectorOffset, MovieCue[]? Cues = null);
/// <summary>A sound fe a0's cue list plays once the movie reaches FirstFrame + Frame (80085678). The sound is the engine stream the bindings installed, untyped so this state stays engine-free.</summary>
public readonly record struct MovieCue(int Frame, object Sound, int Channel, float Volume);

/// <summary>The field owns its movie and completion; decoding observes this request without copying game state.</summary>
public sealed class FieldMovieState
{
    public FieldMoviePlan? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    public int Frame { get; private set; }
    /// <summary>The next cue of the active movie's list (800c3a64).</summary>
    public int NextCue { get; private set; }
    public bool Request(FieldMoviePlan movie, in PresentationReceipt receipt)
    {
        if (Active!=null || !receipt.Awaited) return false;
        Active=movie; Receipt=receipt; Frame=movie.FirstFrame; NextCue=0; return true;
    }
    /// <summary>80085678: the cues whose frame the movie has reached, each taken once.</summary>
    public bool TakeCue(in PresentationReceipt receipt, out MovieCue cue)
    {
        cue=default;
        if (Active is not { Cues:{ } cues } movie || Receipt!=receipt || NextCue>=cues.Length || movie.FirstFrame+cues[NextCue].Frame>Frame) return false;
        cue=cues[NextCue++]; return true;
    }
    public bool SetFrame(in PresentationReceipt receipt, int frame)
    {
        if (Active is not { } movie || Receipt!=receipt || frame<Frame || movie.FinalFrame>0 && frame>movie.FinalFrame) return false;
        Frame=frame; return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events, in PresentationReceipt receipt)
    {
        if (Active==null || Receipt!=receipt || !events.Complete(receipt)) return false;
        Active=null; Receipt=default; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (Active==null || Receipt!=receipt) return false;
        Active=null; Receipt=default; return true;
    }
}
