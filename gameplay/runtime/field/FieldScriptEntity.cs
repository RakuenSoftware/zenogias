// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// One of an actor's eight script slots (script entity +0x8c + 8*i). Layout as retail uses it:
/// +0 u16 PC, +2 u8 per-slot counter (opcode 26 WAIT, 8009dd34), +3 u8 running script index (0xff = none),
/// +4 u32 flags: bits 0..15 per-instruction state (moves keep 0xffff while idle), 16..17 request status
/// (opcodes 08/09), 18..21 priority (0xf = free), 22 reserved for a waiting requester.
/// </summary>
public sealed class FieldScriptSlot
{
    public const int Free = 0xf;
    public ushort Pc;
    public byte Counter;
    public byte Script;
    public uint Flags;

    public FieldScriptSlot() { Reset(); }

    public int Priority { get => (int)(Flags >> 18) & 0xf; set => Flags = (Flags & ~0x3c0000u) | ((uint)(value & 0xf) << 18); }
    public int Status { get => (int)(Flags >> 16) & 3; set => Flags = (Flags & ~0x30000u) | ((uint)(value & 3) << 16); }
    public bool Reserved { get => (Flags & 0x400000) != 0; set => Flags = value ? Flags | 0x400000 : Flags & ~0x400000u; }
    public ushort State { get => (ushort)Flags; set => Flags = (Flags & 0xffff0000) | value; }
    public bool IsFree => Priority == Free;

    /// <summary>The slot reset of 800a2364 (and opcode 92, 800a19b0): free, no script, PC 0xffff, state 0xffff.</summary>
    public void Reset()
    {
        Counter = 0; Script = 0xff; Pc = 0xffff;
        Flags = ((Flags & 0xfffcffff) | 0x3c0000) & 0xffbfffff;
        Flags = (Flags & 0xffff0000) | 0xffff;
        Flags &= 0xfe7fffff;
    }
}

/// <summary>
/// The script-side state of one field actor (the retail script entity, field entity +0x4c). The interpreter owns
/// these words; engine-facing state (position, model, motion) lives in the engine and is reached through the host.
/// </summary>
public sealed class FieldScriptEntity
{
    public const int SlotCount = 8, StackDepth = 4;
    public readonly FieldScriptSlot[] Slots = new FieldScriptSlot[SlotCount];
    /// <summary>+0x78: return addresses of 05/06 calls, indexed by the depth in <see cref="Flags12C"/> bits 6..8.</summary>
    public readonly ushort[] Stack = new ushort[StackDepth];

    /// <summary>Field entity +0x58: the object-table flags (archive +0x190 row +0, copied at 800713a0). Bits 0xf00 make the
    /// actor take part in script scheduling (800a20a4); opcodes rewrite them.</summary>
    public ushort ObjectFlags;

    public FieldScriptEntity()
    {
        for (int slot = 0; slot < SlotCount; slot++) Slots[slot] = new FieldScriptSlot();
    }

    /// <summary>+0x00: bit 0 stops the interpreter for this actor (800a2248); bit 0x1000000 is cleared before each run (800a2124).</summary>
    public uint Flags0;
    /// <summary>+0x04: bit 0x100000 removes the actor from scheduling and requests (800a20c8, 8009ebd4); 0x4000000 = empty entry 2 (800a2e70); 0x800 = default graphics (800a2f84).</summary>
    public uint Flags4;
    /// <summary>+0x10a: the actor's positional sound (fe 13 / fe 14), +0x10c its volume byte, +0x10d its mode
    /// (0xff = none, set at entity creation 80080cdc; fe 13 writes 0, fe 14 0x80).</summary>
    public ushort SoundId;
    public byte SoundVolume, SoundMode = 0xff;
    /// <summary>+0x12c: bits 6..8 call depth (800a17f4, 800a18b8).</summary>
    public uint Flags12C;
    /// <summary>+0x130 bits 0..27: the page-table words fe a6 / fe a7 keep (rows bits 0..8 and 19..27, second page 15..18).
    /// Bits 28..29 (the drawing's CLUT bank) are <see cref="FieldActor.Drawing"/>'s.</summary>
    public uint Flags130;
    /// <summary>+0xcc: the PC of the running slot.</summary>
    public ushort Pc;
    /// <summary>+0xce: the slot that runs (lowest priority value, 800a2198).</summary>
    public byte CurrentSlot;
    /// <summary>+0xcf: the slot of another actor this one waits on (opcodes 08/09).</summary>
    public byte WaitedSlot;

    /// <summary>+0x80: the actor's dialogue portrait (fe0d, 8008cfc0; 0xff = none, set at entity creation 80080ce0), read by the openers (8009c668).</summary>
    public byte DialoguePortrait = 0xff;
    /// <summary>+0x81: the choice the actor's last dialogue window returned (9c copies it to variable 0x14, 8009bb44).</summary>
    public byte DialogueChoice;
    /// <summary>The actor's dialogue window style (cf 8009ce48, d0 8009cee0; cleared by f4 8009bf3c): +0x88 x (s16),
    /// +0x8a y (s16), +0x82 width byte (three times the operand), +0x83 height byte, +0x84 flags word.</summary>
    public short WindowX, WindowY;
    public byte WindowWidth, WindowHeight;
    public uint WindowFlags;

    public int Depth { get => (int)(Flags12C >> 6) & 7; set => Flags12C = (Flags12C & ~0x1c0u) | ((uint)(value & 7) << 6); }
    public FieldScriptSlot Current => Slots[CurrentSlot];

    /// <summary>Every word of <paramref name="other"/>'s record (+0x00..+0x137) copied over this one (800a2300 / 800a242c); the
    /// object flags belong to the field entity (+0x58), not to this record.</summary>
    public void CopyFrom(FieldScriptEntity other)
    {
        for (int slot = 0; slot < SlotCount; slot++) { var to = Slots[slot]; var from = other.Slots[slot]; to.Pc = from.Pc; to.Counter = from.Counter; to.Script = from.Script; to.Flags = from.Flags; }
        other.Stack.CopyTo(Stack, 0);
        Flags0 = other.Flags0; Flags4 = other.Flags4; SoundId = other.SoundId; SoundVolume = other.SoundVolume; SoundMode = other.SoundMode;
        Flags12C = other.Flags12C; Flags130 = other.Flags130; Pc = other.Pc; CurrentSlot = other.CurrentSlot; WaitedSlot = other.WaitedSlot; DialoguePortrait = other.DialoguePortrait; DialogueChoice = other.DialogueChoice;
        WindowX = other.WindowX; WindowY = other.WindowY; WindowWidth = other.WindowWidth; WindowHeight = other.WindowHeight; WindowFlags = other.WindowFlags;
    }
}
