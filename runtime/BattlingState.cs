using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Field fe bf operand @2 (8005061c). Battling tests it at 80085654: 1 opens the program's own menu
/// and never starts a bout from the operands; 2 starts the bout with 800928c4 set, which keeps player 2's HP at or above
/// 80/256 of its maximum (80077368), adds player 2's zone steering (8008facc) and starts the event script
/// 800910c4 once a fighter is at or below 96/255 of its HP (800751fc -> 800720d4); only 0 and 2 leave the program for the field once the bout is decided
/// (80085d44 -> 800851d4).</summary>
public enum BattlingLaunch : byte { Bout=0, Menu=1, ScriptedBout=2 }

/// <summary>Field fe bf operand @4 (8005061d), selected at 800856f8: 0 stores game kind 1 in 800928c8 and loads
/// both Gears' rule records (80080644); 1 stores kind 4, the practice loop whose player 2 runs a practice
/// behaviour (8008f280); 2 stores kind 5 with player 2 not computer-controlled (80099d9e=0) and enters the
/// lesson scripts (program state 7, 80071ad0).</summary>
public enum BattlingRule : byte { Bout=0, Practice=1, Tutorial=2 }

/// <summary>The six bytes field fe bf (80087848) stores at 8005061c..80050621 for the Battling program
/// (kernel module 4). Gear ids index the program's Gear table; Rounds is the number of round wins that decides the
/// bout (80099d9f, tested against both win counters at 80085d70; 0 never decides it, as the practice launches
/// use); Level is the computer level 0..2
/// (80099d98, read by the opponent logic at 80090e48).</summary>
public readonly record struct BattlingRequest(BattlingLaunch Launch, BattlingRule Rule, byte PlayerGear, byte OpponentGear, byte Rounds, byte Level);

/// <summary>One field-owned Battling invocation and the result byte 80050622 that field fe c0 (80087800) reads.
/// The program clears the result when a bout starts (80079c04); 80075060 stores 1..3 for a player-1 round win
/// and 0x81..0x88 for a loss, and giving up stores 0x7f (800724c0).</summary>
public sealed class BattlingHandoffState
{
    public BattlingRequest? Active { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    public byte Result;
    public bool Request(in BattlingRequest request, in PresentationReceipt receipt)
    {
        if (Active.HasValue || !receipt.Awaited) return false;
        Active=request; Receipt=receipt; return true;
    }
    /// <summary>The disc path's request (field fe bf run by the interpreter): no presentation receipt; the field waits behind
    /// its fe 7f on 800adb88 instead.</summary>
    public bool Request(in BattlingRequest request)
    {
        if (Active.HasValue) return false;
        Active=request; Receipt=default; return true;
    }
    public bool Finish(IFlowControl<XenoWorld> events, in PresentationReceipt receipt, byte result)
    {
        if (!Active.HasValue || Receipt!=receipt || !events.Complete(receipt)) return false;
        Result=result; Active=null; Receipt=default; return true;
    }
    /// <summary>The disc path: the program left with its result byte 80050622, which the field's fe c0 reads.</summary>
    public bool Return(byte result)
    {
        if (!Active.HasValue || Receipt!=default) return false;
        Result=result; Active=null; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (!Active.HasValue || Receipt!=receipt) return false;
        Active=null; Receipt=default; return true;
    }
}
