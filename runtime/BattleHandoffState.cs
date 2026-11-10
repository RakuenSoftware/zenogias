using Wol.Engine.Flow;

namespace Xeno;

/// <summary>The battle-entry mode byte the field hands to the battle program (8005954c, read by 800b8098).
/// Encounter and Scripted both run the standard entry (800b7870, 86 frames over a clear that fades from white): the
/// captured field screen breaks into 560 triangles that fly at the viewer. Only Encounter (0) also starts party
/// action 0x17 (801e6be0). The other four replace the standard entry with 82-frame routines over a black clear:
/// Tiles (801e8588) draws the captured screen as additive 32-pixel tiles that approach and fade, StillTiles
/// (801e893c) is the same routine with the approach disabled (801e963c) and is the one mode that leaves the field's
/// music playing (80071290), Spin (801e91e8) bends the captured screen with a growing depth wave while it rushes at
/// the viewer, and Tumble (801e9594) is that routine's slow travelling-ripple variant (801e9680). BattleEntryTransition
/// holds the routines; the member names predate their rendering.</summary>
public enum BattleEntryMode : byte { Encounter=0, Tiles=1, Spin=2, Tumble=3, StillTiles=4, Scripted=5 }

/// <summary>Field fe b8 registers: 800b2355 for random encounters, 800b2356 for scripted battles, and the value a
/// launch copied to 8005954c. A field starts with 0 and 5 (800708d0, 80070670).</summary>
public sealed class BattleEntryRegisters
{
    public BattleEntryMode Encounter=BattleEntryMode.Encounter, Scripted=BattleEntryMode.Scripted, Selected=BattleEntryMode.Encounter;
    public static BattleEntryMode Mode(long value)=>value is >=0 and <=5?(BattleEntryMode)value:throw new System.ArgumentOutOfRangeException(nameof(value),"Unknown battle entry mode: "+value);
}

public readonly record struct BattleHandoff(int Field, int Formation, bool Resume, FieldDestination? Return, BattleEntryMode Entry=BattleEntryMode.Encounter)
{
    /// <summary>Every entry but StillTiles stops the field's music once the battle has loaded (80071290).</summary>
    public bool KeepsFieldMusic=>Entry==BattleEntryMode.StillTiles;
    /// <summary>Only the random-encounter default starts party action 0x17 on entry (801e6be0).</summary>
    public bool RunsPartyEntry=>Entry==BattleEntryMode.Encounter;
}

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
