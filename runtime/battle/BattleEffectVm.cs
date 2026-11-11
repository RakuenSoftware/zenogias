using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Battle;

/// <summary>What the battle effect VM asks of the battle and the renderer. The battle presentation (the action playback
/// and the scene) implements it; the VM itself only runs instructions on task records.</summary>
public interface IBattleEffectHost
{
    /// <summary>Kernel random 8003fa38 (the battle's generator, seed 8005a1fc).</summary>
    int Random();
    /// <summary>f8 kinds 0..6: the result byte of the current action record for the task's target (800c3eb0 +
    /// (800c360c-1)*48h + 150h + target index, 800c1924).</summary>
    int ActionResult(BattleEffectTask task);
    /// <summary>f8 kind 8: the Combo flag 800c4928.</summary>
    bool ComboActive { get; }
    /// <summary>The task drew: its frame counter (+34), view index, mirror flags or drawing words changed.</summary>
    void Drew(BattleEffectTask task);
    /// <summary>A sound of a sound set: set (task +50, or the battle's common set 8005919c), number, and the sound driver
    /// routine retail calls (80039db8 / 80039e60).</summary>
    void Sound(BattleEffectTask task, object soundSet, int sound, uint routine);
    /// <summary>ca (800c1390 -> 800b39c0): the screen fader with blend mode, colour and duration byte (record +3 &gt;&gt; 1).</summary>
    void Fade(int mode, int red, int green, int blue, int duration);
    /// <summary>cb (800c13e4 -> 800b3658): the camera tremor with amplitude (80021b04 from three bytes) and duration.</summary>
    void Shake(int x, int y, int z, int duration);
    /// <summary>A spawn (e0) made <paramref name="child"/>.</summary>
    void Spawned(BattleEffectTask child);
    /// <summary>The task's program ended or the task was released (96, 8e on a child).</summary>
    void Released(BattleEffectTask task);
}

/// <summary>An effect instruction the interpreter has no handler for, or a state the handler cannot model.</summary>
public sealed class BattleEffectException(string message) : Exception(message);

/// <summary>
/// The one battle effect interpreter: the battle sprite VM 800c11cc over the kernel handlers 8001fbe4, run per frame as
/// 80023210 runs it (each task's wait +9e counts down; at zero the step runs until an instruction sets a new wait).
/// One handler per opcode and sub-opcode, each the port of its retail routine on the task record.
/// </summary>
public sealed partial class BattleEffectVm
{
    /// <summary>How a handler leaves: 800c1ffc (advance by 8004fc40[op]), 800c11f4 (the handler set the cursor), 800c201c
    /// (stop stepping this frame).</summary>
    public enum Exit : byte { Advance, Continue, Stop }
    public delegate Exit Handler(BattleEffectVm vm, BattleEffectTask task, int at, Operands o);
    /// <summary>The operand bytes a handler reads (s1 in the retail handlers): the bytes after the opcode, or for c8 the
    /// resolved local (8001fba4) that 800c1fc8 hands to the kernel handler.</summary>
    public readonly record struct Operands(byte[] Data, int At)
    {
        public byte this[int index] => Data[At + index];
        public short S16(int index) => (short)(Data[At + index] | Data[At + index + 1] << 8);
    }
    /// <summary>A sub-opcode handler gets the operand address: the byte after the sub-opcode (c3/ec/f9) or the resolved
    /// local (e8, 8001fba4); <paramref name="local"/> tells which buffer it lies in.</summary>
    public delegate void SubHandler(BattleEffectVm vm, BattleEffectTask task, int at, Operands o);

    private static readonly Handler?[] Main = new Handler?[256];
    private static readonly SubHandler?[] Subs = new SubHandler?[BattleEffectOpcodes.SubCount + 1];
    public IBattleEffectHost Host { get; }
    public readonly List<BattleEffectTask> Tasks = new();
    /// <summary>800c3624: set by 8f.</summary>
    public bool SignalRaised;
    /// <summary>80059428: a global pause (a7 with bit 7) of n frames.</summary>
    public int GlobalPause;
    /// <summary>80059198: frames skipped per step (0 in battle; kept for the formulas that scale by it + 1).</summary>
    public int FrameSkip;
    /// <summary>8005919c: the battle's common sound set (b0), null = none.</summary>
    public object? CommonSounds;
    /// <summary>800c3558 +41: the running fader's blend mode, which a ca record with mode byte 0 keeps (800b3b6c: 1 without
    /// a fader).</summary>
    public int? FaderMode;

    public BattleEffectVm(IBattleEffectHost host) => Host = host;

    public static bool Implemented(int opcode, int sub = -1) =>
        opcode < 0x40 || (sub >= 0 ? sub <= BattleEffectOpcodes.SubCount && Subs[sub] != null && Main[opcode] != null : Main[opcode] != null);

    private static void Register(Handler handler, params int[] opcodes) { foreach (int op in opcodes) Main[op] = handler; }
    private static void RegisterSub(SubHandler handler, params int[] subs) { foreach (int sub in subs) Subs[sub] = handler; }

    /// <summary>80023538: start the program of <paramref name="header"/> (a bank offset) on the task.</summary>
    public void Start(BattleEffectTask task, byte[] bank, int header)
    {
        task.Code = bank; task.Header = header;
        int flags = bank[header] | bank[header + 1] << 8;
        task.Cursor = BattleEffectDecoder.ProgramOf(bank, header);
        task.VmWord = (task.VmWord & 0xffcfffffu) | (uint)(flags & 3) << 20;
        task.ViewTable = header + 4 + (bank[header + 4] | bank[header + 5] << 8);
        int gravity = (flags >> 2) & 0x3f; if ((gravity & 0x20) != 0) gravity |= -0x40;
        int a1 = gravity << 10, skip = FrameSkip + 1, a0 = skip * skip * task.S16(0x82);
        if (a0 < 0) a0 += 0xfff;
        int inverse = 0x10000 / Math.Max(1, task.TimeFactor);
        int g = a1 * (a0 >> 12); int square = inverse * inverse; if (square < 0) square += 0xff;
        long scaled = (long)g * (square >> 8); if (scaled < 0) scaled += 0xff;
        task.Set32(0x1c, (int)(scaled >> 8));
        if ((flags & 0x800) == 0) { task.Set32(0x14, 0); task.Set32(0x10, 0); task.Set32(0xc, 0); task.Set32(0x18, 0); }
        task.LocalStack = 0x10; task.Set16(0x30, 0);
        uint word = task.VmWord & 0xfffff801u & 0xf03fffffu & 0xcfffffffu;
        task.VmWord = word | 0x20000000u | 0x1f800u;
        task.Wait = 1;
    }

    /// <summary>80023210 for one frame: every live task's wait counts down; a task whose wait reaches zero steps.</summary>
    public void Frame()
    {
        if (GlobalPause > 0) { GlobalPause--; return; }
        foreach (var task in Tasks.ToArray())
        {
            if (task.Released || task.Cursor < 0) continue;
            int wait = task.Wait; if (wait == 0) continue;
            task.Wait = wait - 1;
            if (task.Wait == 0) Step(task);
        }
        Tasks.RemoveAll(task => task.Released);
    }

    /// <summary>800c11cc: run instructions until one sets a wait or stops.</summary>
    public void Step(BattleEffectTask task)
    {
        for (int guard = 0; guard < 100000; guard++)
        {
            if (task.Wait != 0 || task.Cursor < 0) return;
            if (!Execute(task)) return;
        }
        throw new BattleEffectException($"Battle effect task {task.Name}: 100000 instructions without a wait at bank offset 0x{task.Cursor:x}.");
    }

    /// <summary>One instruction of 800c11cc (from the loop head 800c11f4); false when it left the step (800c201c).</summary>
    public bool Execute(BattleEffectTask task)
    {
        int at = task.Cursor, op = task.Code[at];
        if (op < 0x80) { Draw(task, op); return false; }
        var handler = Main[op] ?? throw Unimplemented(task, at, op, -1);
        switch (handler(this, task, at, new Operands(task.Code, at + 1)))
        {
            case Exit.Advance: task.Cursor = at + BattleEffectOpcodes.TableLength(op); return true;
            case Exit.Continue: return true;
            default: return false;
        }
    }

    internal BattleEffectException Unimplemented(BattleEffectTask task, int at, int op, int sub)
    {
        int length = Math.Min(BattleEffectOpcodes.Length(op), task.Code.Length - at);
        string operands = Convert.ToHexString(task.Code, at + 1, Math.Max(0, length - 1)).ToLowerInvariant();
        string handler = sub >= 0 ? $"sub {sub:x2} handler {BattleEffectOpcodes.SubHandler(sub):x8}" : $"handler {BattleEffectOpcodes.BattleHandler(op):x8}" + (BattleEffectOpcodes.KernelHandler(op) != 0 && BattleEffectOpcodes.BattleHandler(op) == BattleEffectOpcodes.DefaultHandler ? $" -> kernel {BattleEffectOpcodes.KernelHandler(op):x8}" : "");
        return new BattleEffectException($"Battle effect interpreter: opcode {op:x2}{(sub >= 0 ? $" {sub:x2}" : "")} ({handler}) not implemented; operands {operands}; task {task.Name} at bank offset 0x{at:x}.");
    }

    /// <summary>800c11cc for 00..3f: 00 frame + 1, 10 next view-table entry (80022d44), 20 frame - 1, 30 hold; the drawing
    /// is held (op &amp; 15) + 1 ticks scaled by the time factor, at least one.</summary>
    private void Draw(BattleEffectTask task, int op)
    {
        task.Cursor++;
        if (op >= 0x40) throw new BattleEffectException($"Battle effect opcode {op:x2} at bank offset 0x{task.Cursor - 1:x} (task {task.Name}): 800c11cc leaves the duration register unset for 40..7f.");
        if (op < 0x10) SetFrame(task, task.Frame + 1);
        else if (op < 0x20)
        {
            uint word = task.VmWord; int index = (int)((word >> 11) + 1) & 0x3f;
            task.VmWord = (word & 0xfffe07ffu) | (uint)index << 11;
            ViewFrame(task);
        }
        else if (op < 0x30) SetFrame(task, task.Frame - 1);
        Hold(task, (op & 15) + 1);
    }

    /// <summary>800c12b8..800c1338: add a drawing hold of <paramref name="ticks"/> (time-scaled) and count the draw.</summary>
    internal static void Hold(BattleEffectTask task, int ticks)
    {
        int scaled = ticks * task.TimeFactor; if (scaled < 0) scaled += 0xff; scaled >>= 8; if (scaled == 0) scaled = 1;
        uint word = task.VmWord; int draws = (int)((word >> 22) + 1) & 0x3f;
        word = (word & 0xf03fffffu) | (uint)draws << 22;
        task.Wait = task.Wait + scaled;
        if (draws == 0) word = (word & 0xf03fffffu) | 63u << 22; // 800c1324 -> 800c1ed8: saturates at 63
        task.VmWord = word;
    }

    /// <summary>8001d2b0: a sprite (+3c mode 1) takes frame +34, clears +40 bit 20 and is queued for composition (+40 bit 17,
    /// the list at gp+20 that the composer 8001f8e8 walks; the picture is the host's); any other task's +34 becomes 0.</summary>
    internal void SetFrame(BattleEffectTask task, int frame)
    {
        if ((task.U32(0x3c) & 3) != 1) { task.Frame = 0; return; }
        task.Set32(0x40, (task.U32(0x40) & ~0x100000u) | 0x20000u);
        task.Frame = frame; Host.Drew(task);
    }

    /// <summary>80022d44: the view-table entry at the task's index: frame (low nine bits) and mirror (200h -> +ac bit 3,
    /// +3c bit 3 = +ac bit 3 xor bit 2).</summary>
    internal void ViewFrame(BattleEffectTask task)
    {
        int index = (int)((task.VmWord >> 11) & 0x3f), entry = task.Code[task.ViewTable + index * 2] | task.Code[task.ViewTable + index * 2 + 1] << 8;
        uint speed = (entry & 0x200) != 0 ? task.SpeedWord | 8u : task.SpeedWord & ~8u; task.SpeedWord = speed;
        uint mode = task.U32(0x3c) & ~8u; mode |= (((speed >> 3) ^ (speed >> 2)) & 1u) << 3; task.Set32(0x3c, mode);
        SetFrame(task, entry & 0x1ff);
    }

    // ---- shared operand access -------------------------------------------------------------------------------------

    internal static int S16(byte[] code, int at) => (short)(code[at] | code[at + 1] << 8);
    /// <summary>8001fba4: the address of a local operand byte: bit 7 = window +88 + (b &amp; 7f) in the bank, else the local
    /// stack +8e + (+8c + (s8)b) in the record.</summary>
    internal static (bool Local, int Address) Local(BattleEffectTask task, int selector)
    {
        if ((selector & 0x80) != 0) return (false, task.Window + (selector & 0x7f));
        int address = 0x8e + task.LocalStack + (sbyte)selector;
        if (address < 0 || address >= BattleEffectTask.RecordSize) throw new BattleEffectException($"Battle effect task {task.Name}: local {selector:x2} with stack byte {task.LocalStack} lies outside the task record.");
        return (true, address);
    }
    internal static void WriteLocal(BattleEffectTask task, (bool Local, int Address) at, int value) { if (at.Local) task.Record[at.Address] = (byte)value; else task.Code[at.Address] = (byte)value; }
    internal static byte ReadLocal(BattleEffectTask task, (bool Local, int Address) at) => at.Local ? task.Record[at.Address] : task.Code[at.Address];
}
