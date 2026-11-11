using System;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    /// <summary>Directory 32 file 0: the battle event bank; part 2e is event e's program (LZSS), part 2e+1 its messages.</summary>
    public const int EventDirectory = 32;

    /// <summary>The formation's event program (formation flag 0x20, event byte 3; 800c3d48 set), or null.</summary>
    public BattleEventProgram? EventProgram { get; private set; }
    /// <summary>The event's message block (part 2e+1), read by the dialogue routine 801e6ce8 through the one text decoder.</summary>
    public byte[] EventMessages { get; private set; } = [];
    /// <summary>The one event interpreter of this battle, once the scene attached its engine routines.</summary>
    public BattleEventInterpreter? Event { get; private set; }
    /// <summary>The opening call (800712e4) has not returned yet.</summary>
    public bool EventOpening { get; private set; }

    /// <summary>Battle start with an event (800711a0..800712e4): the event state is installed, the camera mode byte
    /// 800c3e4c is 2 (80071180) and the opening call is due before the first turn.</summary>
    public void InstallEvent(BattleEventProgram program, byte[] messages)
    {
        if (State.Script != null) throw new InvalidOperationException("The encounter already has a battle event state.");
        EventProgram = program; EventMessages = messages;
        State.Script = new BattleCinematicState { EventInstalled = true, CameraMode = 2, CombatActive = false };
        EventOpening = true;
    }

    /// <summary>The event program of <paramref name="formation"/> from the disc's event bank, or null without flag 0x20.</summary>
    public static (BattleEventProgram Program, byte[] Messages)? DiscEvent(XenoDisc disc, BattleFormation formation)
    {
        if (!formation.EventEnabled) return null;
        var bank = ResourceContainer.Split(disc.DirectoryFile(EventDirectory, 0));
        int part = formation.Event * 2;
        if (part + 1 >= bank.Length || bank[part].Length == 0) throw new InvalidOperationException($"Formation event {formation.Event} has no program in directory {EventDirectory} file 0 (part {part} of {bank.Length}).");
        return (new BattleEventProgram(XenoDisc.Unpack(bank[part])), bank[part + 1].Length == 0 ? [] : XenoDisc.Unpack(bank[part + 1]));
    }

    /// <summary>The scene hands the event its engine routines; party positions resolve through the battle party
    /// (800d2d24: the character in each party slot, ff empty).</summary>
    public BattleEventInterpreter AttachEvent(IBattleEventHost host)
    {
        var program = EventProgram ?? throw new InvalidOperationException("The encounter has no event program.");
        if (Event != null) throw new InvalidOperationException("The encounter's event already has its host.");
        Event = new BattleEventInterpreter(program, State.Script!, host, position => position is >= 0 and < 3 && State[position].Filled ? State[position].Character.Id : 0xff) { Battle = State };
        return Event;
    }

    /// <summary>
    /// One battle frame of the event (801e879c): while the battle loop handed it the frame (CombatActive false: the
    /// opening 800712e4, a call site 80071e14 / 80072110 / 80079db0, or battle end's closing run 80071548) the call
    /// runs one actor slice. A halted event refuses the call (801e87d0) and the battle goes on. After the opening call
    /// the camera mode becomes 1 unless the event ended the battle (800712ec..80071304). Returns whether the event had
    /// the frame.
    /// </summary>
    public bool AdvanceEvent()
    {
        if (!ReferenceEquals(World.Battle, State) || Event is not { } ev || State.Script is not { } script) return false;
        if (!ev.Calling)
        {
            if (script.CombatActive) return false;
            if (!ev.BeginCall()) { script.CombatActive = true; return false; }
        }
        if (!ev.Frame() && EventOpening)
        {
            EventOpening = false;
            if (!script.EndRequested) script.CameraMode = 1;
        }
        return true;
    }
}
