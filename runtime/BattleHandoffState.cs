using Wol.Engine.Flow;

namespace Xeno;

public readonly record struct BattleHandoff(int Field, int Formation, bool Resume, FieldDestination? Return);

/// <summary>One source battle request. Party records remain on the campaign throughout the scene handoff.</summary>
public sealed class BattleHandoffState
{
    public BattleHandoff? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    public bool Request(in BattleHandoff battle, in PresentationReceipt receipt)
    {
        if (Active.HasValue || !receipt.Awaited) return false;
        Active=battle; Receipt=receipt; return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events, in PresentationReceipt receipt)
    {
        if (Active is not { Resume:true } || Receipt!=receipt || !events.Complete(receipt)) return false;
        Active=null; Receipt=default; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (!Active.HasValue || Receipt!=receipt) return false;
        Active=null; Receipt=default; return true;
    }
}
