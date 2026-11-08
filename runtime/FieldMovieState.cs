using System;
using Wol.Engine.Flow;

namespace Xeno;

public sealed record FieldMoviePlan(string Asset, int FirstFrame, int FinalFrame, bool Skippable, int Mode, int FileNumber, int SectorOffset);

/// <summary>The field owns its movie and completion; decoding observes this request without copying game state.</summary>
public sealed class FieldMovieState
{
    public FieldMoviePlan? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    public int Frame { get; private set; }
    public bool Request(FieldMoviePlan movie, in PresentationReceipt receipt)
    {
        if (Active!=null || !receipt.Awaited) return false;
        Active=movie; Receipt=receipt; Frame=movie.FirstFrame; return true;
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
