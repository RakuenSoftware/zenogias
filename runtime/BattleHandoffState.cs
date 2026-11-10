using Wol.Engine.Flow;

namespace Xeno;

/// <summary>The battle-entry mode byte the field hands to the battle program (8005954c, read by 800b8098).
/// Encounter and Scripted both run the standard entry (800b7870, 86 frames over a clear that fades from white): the
/// captured field screen breaks into 560 triangles that fly at the viewer. Only Encounter (0) also starts party
/// action 0x17 (801e6be0). The other four replace the standard entry with 82-frame routines over a black clear:
/// Zoom (801e8588) draws the captured screen as additive 32-pixel tiles that approach and fade, Fade (801e893c) is
/// the same routine with the approach disabled (801e963c), Bulge (801e91e8) bends the captured screen with a growing
/// depth wave while it rushes at the viewer, and Ripple (801e9594) is that routine's slow travelling-ripple variant
/// (801e9680). BattleEntryTransition holds the routines.</summary>
public enum BattleEntryMode : byte { Encounter=0, Zoom=1, Bulge=2, Ripple=3, Fade=4, Scripted=5 }

/// <summary>Field fe b8 registers: 800b2355 for random encounters, 800b2356 for scripted battles, and the value a
/// launch copied to 8005954c. A field starts with 0 and 5 (800708d0, 80070670).</summary>
public sealed class BattleEntryRegisters
{
    public BattleEntryMode Encounter=BattleEntryMode.Encounter, Scripted=BattleEntryMode.Scripted, Selected=BattleEntryMode.Encounter;
    public static BattleEntryMode Mode(long value)=>value is >=0 and <=5?(BattleEntryMode)value:throw new System.ArgumentOutOfRangeException(nameof(value),"Unknown battle entry mode: "+value);
}

/// <summary>The byte a battle event's OP49 leaves for the field's return (8005942c; battle entry clears it at 801e409c).
/// Reveal is the field's usual return. BrightnessRamp replaces its reveal step (80078ec8) with a brightness level that
/// 800a5600 receives falling from 0x80 to 0 in steps of 4 per frame (80078f44..80078fd4).</summary>
public enum BattleReturnMode : byte { Reveal=0, BrightnessRamp=1 }

public readonly record struct BattleHandoff(int Field, int Formation, bool Resume, FieldDestination? Return, BattleEntryMode Entry=BattleEntryMode.Encounter)
{
    /// <summary>Once the entry phase ends the battle program frees the sound-effect set it was handed (800595d0, a
    /// "seds" set: 8003852c checks that magic) and, in every mode but Fade, first silences the voices playing from it
    /// (80071290, 8003a094). The music is a separate handle (80062528) that this code does not touch.</summary>
    public bool KeepsFieldSounds=>Entry==BattleEntryMode.Fade;
    /// <summary>Only the random-encounter default starts party action 0x17 on entry (801e6be0).</summary>
    public bool RunsPartyEntry=>Entry==BattleEntryMode.Encounter;
}

/// <summary>One source battle request. Party records remain on the campaign throughout the scene handoff.</summary>
public sealed class BattleHandoffState
{
    public BattleHandoff? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    /// <summary>How the battle that last returned to this field asked the field to come back (event OP49).</summary>
    public BattleReturnMode ReturnMode { get; private set; }
    public bool Request(in BattleHandoff battle, in PresentationReceipt receipt)
    {
        if (Active.HasValue || !receipt.Awaited) return false;
        Active=battle; Receipt=receipt; return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events, in PresentationReceipt receipt,BattleReturnMode mode=BattleReturnMode.Reveal)
    {
        if (Active is not { Resume:true } || Receipt!=receipt || !events.Complete(receipt)) return false;
        Active=null; Receipt=default; ReturnMode=mode; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (!Active.HasValue || Receipt!=receipt) return false;
        Active=null; Receipt=default; return true;
    }
}
