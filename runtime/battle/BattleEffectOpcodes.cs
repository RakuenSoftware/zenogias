// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Battle;

/// <summary>How a battle effect (sprite task) instruction moves the program cursor (task +64).</summary>
public enum EffectFlow : byte
{
    /// <summary>Advances by its length.</summary>
    Next,
    /// <summary>Opcodes 00..3f: a drawing step (800c11cc: 00 frame+1, 10 view table, 20 frame-1, 30 hold) held (op &amp; 15) + 1
    /// ticks, then the next instruction.</summary>
    Draw,
    /// <summary>80 (800c1dbc: cycle callback +68 or the default animation +b0), 8e (800c1cbc: cursor 0), 8f (800c18fc:
    /// cursor 0, 800c3624 = 1): the program ends.</summary>
    End,
    /// <summary>81 (800c1e9c): holds on itself (flag 10000000h at +a8) after the cycle callback.</summary>
    Hold,
    /// <summary>82 (800c1e5c): cycle callback, then the task's animation +af restarts (800245d8).</summary>
    Restart,
    /// <summary>e1 (800c1f08), d4 (800c1d4c, then the cycle callback): cursor = instruction + s16 at +1.</summary>
    Jump,
    /// <summary>e2 (800c1cc4): pushes the next instruction (80021cf8, three local bytes) and jumps to instruction + s16.</summary>
    Call,
    /// <summary>85 (800c1d00): pops the return address (80021c6c).</summary>
    Return,
    /// <summary>e4 (800c1ee4): counter on the local stack (80021c20); while it is non-zero, jumps to instruction + s16.</summary>
    Loop,
    /// <summary>f8 (800c1924: action result kind at +3) and fa (800c1d20: local at +1 non-zero): jump to instruction + s16
    /// (at +1 / +2) when the test holds.</summary>
    Branch,
    /// <summary>9e (800c188c): waits a tick on itself until bit 100h of 800c3eb0 + 8c58 is set, then advances.</summary>
    Wait,
    /// <summary>fb (800c1454 -> 800b5924): arms an approach callback at instruction + s16 (+1) with radius byte +3; the
    /// task jumps there when the callback fires.</summary>
    Callback,
}

/// <summary>
/// The battle effect language: the kernel sprite program VM as the battle overlay runs it. While byte 800591ad is set the
/// kernel step 800248d4 hands every sprite task to the battle step 800c11cc, which reads the opcode at task +64. 00..7f
/// draw (be draws a packed frame word, 800c1ba0); 80..fb dispatch through 80070c14 + (op-80)*4, whose 800c1fe4 entries call the kernel handler 8001fbe4 (table
/// 800183d8 + (op-8a)*4); afterwards 800c1ffc advances the cursor by the kernel's length table 8004fc40[op] unless the
/// handler moved it. c3 / ec / f9 (800c1488) and e8 (800c136c, operand through the local resolver 8001fba4) run a
/// sub-opcode (1..6b) through 800b3f04 (table 80070850 + (sub-1)*4). Lengths are measured in the MIPS sandbox
/// (tests/battlefx/retail/probe_effect_lengths.py -> probe_effect_lengths.json).
/// </summary>
public static class BattleEffectOpcodes
{
    public const uint Step = 0x800c11cc, MainTable = 0x80070c14, SubDispatch = 0x800b3f04, SubTable = 0x80070850, KernelDispatch = 0x8001fbe4, KernelTable = 0x800183d8, LengthTable = 0x8004fc40, DefaultHandler = 0x800c1fe4;
    public const int SubCount = 0x6b;

    private static readonly uint[] Main =
    [
        0x800c1dbc, 0x800c1e9c, 0x800c1e5c, 0x800c1fe4, 0x800c1fe4, 0x800c1d00, 0x800c1d84, 0x800c1d9c,
        0x800c18ec, 0x800c18dc, 0x800c1fe4, 0x800c1b90, 0x800c1fe4, 0x800c1fe4, 0x800c1cbc, 0x800c18fc,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c18c0, 0x800c1fe4, 0x800c16f4,
        0x800c1e14, 0x800c14f4, 0x800c1528, 0x800c154c, 0x800c1570, 0x800c14a0, 0x800c188c, 0x800c1ff8,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c181c, 0x800c1fe4, 0x800c1fe4, 0x800c1f2c,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1ba0, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1674, 0x800c1488, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fc8, 0x800c1fe4, 0x800c1390, 0x800c13e4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1d4c, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1f08, 0x800c1cc4, 0x800c1420, 0x800c1ee4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c136c, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1488, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1a84, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4, 0x800c1fe4,
        0x800c1924, 0x800c1488, 0x800c1d20, 0x800c1454,
    ];
    private static readonly uint[] Sub =
    [
        0x800b4cb4, 0x800b4d04, 0x800b4d38, 0x800b4d4c, 0x800b4da0, 0x800b4db4, 0x800b4e04, 0x800b4ea8,
        0x800b4c80, 0x800b4bb0, 0x800b4bc4, 0x800b4c6c, 0x800b4b9c, 0x800b4b84, 0x800b4b44, 0x800b4adc,
        0x800b4a0c, 0x800b4a1c, 0x800b4a80, 0x800b4a8c, 0x800b4a00, 0x800b49f4, 0x800b4988, 0x800b4974,
        0x800b4960, 0x800b48b0, 0x800b489c, 0x800b4888, 0x800b494c, 0x800b4d7c, 0x800b47f8, 0x800b4d90,
        0x800b4728, 0x800b4758, 0x800b4860, 0x800b4cdc, 0x800b4cf0, 0x800b46ac, 0x800b4698, 0x800b46c0,
        0x800b46f0, 0x800b4790, 0x800b47c0, 0x800b4684, 0x800b48c4, 0x800b48d8, 0x800b4674, 0x800b4604,
        0x800b45dc, 0x800b45f0, 0x800b45b8, 0x800b4568, 0x800b483c, 0x800b4848, 0x800b4558, 0x800b4544,
        0x800b4ec4, 0x800b451c, 0x800b4828, 0x800b4834, 0x800b450c, 0x800b44fc, 0x800b481c, 0x800b4874,
        0x800b4e50, 0x800b4530, 0x800b44f0, 0x800b44b8, 0x800b44d4, 0x800b4478, 0x800b44a4, 0x800b433c,
        0x800b4bd8, 0x800b4c04, 0x800b4c30, 0x800b4328, 0x800b42dc, 0x800b42f8, 0x800b4280, 0x800b443c,
        0x800b4490, 0x800b42ac, 0x800b4b14, 0x800b4270, 0x800b4dc4, 0x800b41b8, 0x800b4198, 0x800b41a8,
        0x800b417c, 0x800b4188, 0x800b48ec, 0x800b4904, 0x800b491c, 0x800b4934, 0x800b4144, 0x800b4154,
        0x800b4070, 0x800b404c, 0x800b4018, 0x800b4008, 0x800b4e38, 0x800b3ff8, 0x800b4350, 0x800b3fa8,
        0x800b3f88, 0x800b3f58, 0x800b3f48,
    ];
    private static readonly uint[] Kernel =
    [
        0x80021794, 0x80021ab8, 0x8001fd50, 0x8001fc34, 0x80021ab8, 0x80021ab8, 0x800210f0, 0x80020de8,
        0x80020df8, 0x80020e30, 0x8001fdc8, 0x80021ab8, 0x8001feec, 0x80021ab8, 0x80021ab8, 0x80021ab8,
        0x80021ab8, 0x80021ab8, 0x80021ab8, 0x80021ab8, 0x80021ab8, 0x80021ab8, 0x80021958, 0x800219ac,
        0x8001ff00, 0x800217a4, 0x80020d9c, 0x80021884, 0x800218dc, 0x8001fdf0, 0x8002176c, 0x80021698,
        0x800216f4, 0x80021730, 0x80021644, 0x80021468, 0x800214d4, 0x80021570, 0x8001fcfc, 0x80021ab8,
        0x80021ab8, 0x800214ac, 0x80021480, 0x80021318, 0x80021518, 0x80021544, 0x80021494, 0x8001fcf0,
        0x80020f38, 0x80020e14, 0x800202f4, 0x80021410, 0x80021ab8, 0x8001fee0, 0x80020158, 0x800201f0,
        0x80021ab8, 0x80021ab8, 0x800215b8, 0x8001fcac, 0x8001fc54, 0x80021ab8, 0x80021ab8, 0x8001fc78,
        0x80021ab8, 0x80021ab8, 0x8001fd2c, 0x8001ff0c, 0x8001ffc0, 0x8002008c, 0x80020d68, 0x80020bb0,
        0x80020be8, 0x80020d68, 0x80021ab8, 0x80020be8, 0x80020c50, 0x80020c74, 0x80020c9c, 0x80020cc4,
        0x80020ce8, 0x80020d0c, 0x80020d34, 0x80020d68, 0x80020d68, 0x80020db4, 0x80021440, 0x80021ab8,
        0x80021ab8, 0x80021ab8, 0x80021ab8, 0x80020c20, 0x80020dcc, 0x80021340, 0x80021ab8, 0x80021374,
        0x800213a8, 0x800213dc, 0x80021ab8, 0x80021a44, 0x80021a60, 0x80021aa0, 0x80021ab8, 0x80020f4c,
        0x80020fc8, 0x80021ab8, 0x80021ab8, 0x80021140, 0x800211dc, 0x80021278, 0x80021ab8, 0x80021ab8,
        0x80021ab8, 0x80021ab8, 0x8001fe64,
    ];

    /// <summary>80021ab8: the common exit of the kernel handlers; an entry pointing at it does nothing.</summary>
    public const uint KernelExit = 0x80021ab8, KernelStep = 0x800248d4, KernelStepTable = 0x800186e0;

    /// <summary>The kernel step 800248d4 runs these itself (table 800186e0 entries other than 80024ec8, the call of
    /// 8001fbe4): 80 81 82 85 86 87 8e 98 a7 be c8 d4 e1 e2 e4 fa.</summary>
    public static bool KernelStepInline(int op) => op is 0x80 or 0x81 or 0x82 or 0x85 or 0x86 or 0x87 or 0x8e or 0x98 or 0xa7 or 0xbe or 0xc8 or 0xd4 or 0xe1 or 0xe2 or 0xe4 or 0xfa;

    /// <summary>8004fc40[op]: 80..9f 1, a0..c7 2, c8..f0 3, f1..ff 4 bytes (opcode included).</summary>
    public static int TableLength(int op) => op < 0x80 ? 1 : op < 0xa0 ? 1 : op < 0xc8 ? 2 : op < 0xf1 ? 3 : 4;

    /// <summary>The instruction length: the table's, except be (800c1ba0 reads a u16 and advances 3 itself).</summary>
    public static int Length(int op) => op == 0xbe ? 3 : TableLength(op);

    /// <summary>The battle handler of a main opcode (80..fb), or the default entry.</summary>
    public static uint BattleHandler(int op) => op >= 0x80 && op - 0x80 < Main.Length ? Main[op - 0x80] : DefaultHandler;
    /// <summary>The kernel handler 8001fbe4 runs for a default entry (8a..fc), or 0.</summary>
    public static uint KernelHandler(int op) => op >= 0x8a && op - 0x8a < Kernel.Length ? Kernel[op - 0x8a] : 0;
    public static uint SubHandler(int sub) => sub >= 1 && sub <= SubCount ? Sub[sub - 1] : 0;
    public static bool IsSubPrefix(int op) => op is 0xc3 or 0xe8 or 0xec or 0xf9;

    /// <summary>Sub-opcodes the sandbox could not run to the dispatcher's advance (their callees need live battle state
    /// or a module loaded at 801fc000): 02 04 18 1a 3a 3d 46 54 6b. Their length is the dispatcher's (800c1488 / 800c136c
    /// -> 800c1ffc) until a handler is read to move the cursor.</summary>
    public static readonly IReadOnlySet<int> SubUnmeasured = new HashSet<int> { 0x02, 0x04, 0x18, 0x1a, 0x3a, 0x3d, 0x46, 0x54, 0x6b };
    /// <summary>Sub 50 (800b443c): sets a wait and moves the cursor back two bytes (re-runs as c3 50 next frame).</summary>
    public const int SubRetry = 0x50;

    public static EffectFlow Flow(int op) => op switch
    {
        < 0x40 or 0xbe => EffectFlow.Draw,
        0x9e => EffectFlow.Wait,
        0x80 or 0x8e or 0x8f => EffectFlow.End,
        0x81 => EffectFlow.Hold,
        0x82 => EffectFlow.Restart,
        0x85 => EffectFlow.Return,
        0xd4 or 0xe1 => EffectFlow.Jump,
        0xe2 => EffectFlow.Call,
        0xe4 => EffectFlow.Loop,
        0xf8 or 0xfa => EffectFlow.Branch,
        0xfb => EffectFlow.Callback,
        _ => EffectFlow.Next,
    };
}
