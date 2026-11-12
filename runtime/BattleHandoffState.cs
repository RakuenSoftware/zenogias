using System;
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

/// <param name="Encounters">The formation buffer 800658dc as the starter filled it, when it is not the field archive's
/// encounter section (80071054..80071068): the world map copies the chosen region's 0x260-byte block there (80075e7c).
/// Null for a field's battle.</param>
/// <param name="StarterMusic">The starter plays the battle piece and brings its own piece back itself: the world map plays
/// its map file b+8 with its piece held (800711b0..80071258) and resumes the held piece on the return (800723a4..800726bc).
/// False for a field's battle, whose piece the battle side starts (800783a0) and ends (800790b0).</param>
public readonly record struct BattleHandoff(int Field, int Formation, bool Resume, FieldDestination? Return, BattleEntryMode Entry=BattleEntryMode.Encounter, byte[]? Encounters=null, bool StarterMusic=false, Xeno.Field.GteDepthCue? DepthCue=null)
{
    /// <summary>The block the battle reads its formation from (800658dc): <see cref="Encounters"/>, else the archive's
    /// encounter section of <see cref="Field"/>.</summary>
    public byte[] EncounterBlock(Xeno.Disc.XenoDisc disc)=>Encounters??Xeno.Disc.FieldArchive.Load(disc,Field&0x3fff).Encounters;

    /// <summary>Once the entry phase ends the battle program frees the sound-effect set it was handed (800595d0, a
    /// "seds" set: 8003852c checks that magic) and, in every mode but Fade, first silences the voices playing from it
    /// (80071290, 8003a094). The music is a separate handle (80062528) that this code does not touch.</summary>
    public bool KeepsFieldSounds=>Entry==BattleEntryMode.Fade;
    /// <summary>Only the random-encounter default starts party action 0x17 on entry (801e6be0).</summary>
    public bool RunsPartyEntry=>Entry==BattleEntryMode.Encounter;
    /// <summary>
    /// The installed key (document; ".combat" and ".cinematic" follow it) of the battle the live party fights. A formation
    /// whose mounted party the player picks is linked once per slot order (battle.F.B.parties, battle.F.B.party.c0-c1-c2):
    /// the loader seats the packed fighters (801e53dc..801e547c) and every converted Gear action is linked against the
    /// bodies standing in the slots it names, so only the ordering the live packed party matches is valid; any other
    /// order is refused.
    /// </summary>
    public string AssetKey(System.Collections.Generic.IReadOnlyDictionary<string,string> assets,XenoWorld? campaign)
    {
        string key=$"battle.{Field}.{Formation}";
        if(!assets.ContainsKey(key+".parties"))return key;
        if(campaign==null)throw new System.InvalidOperationException("A battle linked per party order needs the live campaign party.");
        var order=new System.Collections.Generic.List<int>(3);
        for(int slot=0;slot<3;slot++)if(campaign.BattlePartyMember(slot) is { } member)order.Add(member.Id);
        string ordered=key+".party."+string.Join('-',order);
        if(!assets.ContainsKey(ordered))throw new System.InvalidOperationException($"No battle is installed for this party order: field={Field}, formation={Formation}, party={string.Join(',',order)}.");
        return ordered;
    }
}

/// <summary>One source battle request. Party records remain on the campaign throughout the scene handoff.</summary>
public sealed class BattleHandoffState
{
    public BattleHandoff? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    /// <summary>How the battle that last returned to this field asked the field to come back (event OP49).</summary>
    public BattleReturnMode ReturnMode { get; private set; }
    /// <summary>A typed scene owner's request (the world map's encounter, 80071774): its return is handed to the
    /// owner instead of a flow receipt.</summary>
    private Action? _returned;
    public bool Request(in BattleHandoff battle, in PresentationReceipt receipt, Action? returned = null)
    {
        if (Active.HasValue || !receipt.Awaited) return false;
        Active=battle; Receipt=receipt; _returned=returned; return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events, in PresentationReceipt receipt,BattleReturnMode mode=BattleReturnMode.Reveal)
    {
        if (Active is not { Resume:true } || Receipt!=receipt) return false;
        var returned=_returned;
        if (returned==null && !events.Complete(receipt)) return false;
        Active=null; Receipt=default; _returned=null; ReturnMode=mode; returned?.Invoke(); return true;
    }
    /// <summary>The disc path: the field interpreter's launch (71 / fe 84) hands the battle over directly; there is no flow
    /// receipt, the script has already advanced past the instruction and continues when the field resumes.</summary>
    public bool Request(in BattleHandoff battle)
    {
        if (Active.HasValue) return false;
        Active=battle; Receipt=default; _returned=null; return true;
    }
    /// <summary>The disc path's return to a resumed field: the request is retired with the battle's return mode.</summary>
    public bool Return(BattleReturnMode mode=BattleReturnMode.Reveal)
    {
        if (Active is not { Resume:true } || Receipt!=default) return false;
        Active=null; ReturnMode=mode; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (!Active.HasValue || Receipt!=receipt) return false;
        Active=null; Receipt=default; _returned=null; return true;
    }
}

/// <summary>A formation a battle event queued with OP24 (801e7700): the byte 8005947c holds the formation plus one and
/// 8005954c the entry mode. When the battle ends with end byte 1, 0x21 or 0x40 (a victory, an event's end, an OP25
/// defeat or an escape; only a plain defeat, 0x81, leaves for game over) the main loop selects the battle mode again
/// (8001b75c..8001b7cc, mode 2) instead of the field, and leaves the battle-program music flag 800594f8 clear
/// (8001b810..8001b828). The next battle start takes the formation into 80059508 and clears the queue
/// (80070fd4..8007104c), so the formation runs once, entered with the queued mode (8007115c, 8007128c), and the field
/// that launched the first battle receives the last battle's result.</summary>
public readonly record struct ChainedBattle(int Formation, BattleEntryMode Entry)
{
    public static ChainedBattle Queue(long formation,long entry)
    {
        if (formation is <0 or >=16) throw new System.ArgumentOutOfRangeException(nameof(formation),"Invalid chained battle formation: "+formation);
        return new((int)formation,BattleEntryRegisters.Mode(entry));
    }
    /// <summary>The battle the main loop starts in place of the field, or null when the field returns.</summary>
    public static BattleHandoff? Next(in BattleHandoff finished, ChainedBattle? queued, Combat.BattleExit exit)
    {
        if (queued is not { } chain || exit==Combat.BattleExit.GameOver) return null;
        return finished with { Formation=chain.Formation, Entry=chain.Entry };
    }
}
