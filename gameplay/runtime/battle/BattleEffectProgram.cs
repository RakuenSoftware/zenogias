// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Battle;

/// <summary>One decoded effect instruction. <see cref="Sub"/> is the sub-opcode of c3/e8/ec/f9 (else -1);
/// <see cref="Target"/> the code target of a jump/call/loop/branch/callback (else -1); <see cref="Child"/> the header a
/// spawn names in the same bank (e0: instruction + 1 + s16, kernel 80023b84; e3: instruction + s16, 800c1420 ->
/// 80023538) (else -1).</summary>
public readonly record struct EffectInstruction(int Offset, int Opcode, int Sub, int Length, EffectFlow Flow, int Target, int Child);

/// <summary>
/// Decodes battle effect programs of a sprite bank with the established lengths. An animation header (u16 flags,
/// u16 program offset relative to header + 2, u16 frame-table offsets per view) starts a task at header + 2 + offset
/// (8002233c / 800245d8). Reachable code follows jumps, calls, loops, branches, approach callbacks and spawned
/// children's headers.
/// </summary>
public static class BattleEffectDecoder
{
    public static int ProgramOf(byte[] bank, int header)
    {
        if (header < 0 || header + 4 > bank.Length) throw new InvalidDataException($"Effect header 0x{header:x} is outside the {bank.Length}-byte bank.");
        return header + 2 + (bank[header + 2] | bank[header + 3] << 8);
    }

    public static EffectInstruction Decode(byte[] bank, int at)
    {
        if (at < 0 || at >= bank.Length) throw new InvalidDataException($"Effect instruction at 0x{at:x} is outside the {bank.Length}-byte bank.");
        int op = bank[at];
        if (op is >= 0x40 and < 0x80) throw new InvalidDataException($"Effect opcode 0x{op:x2} at 0x{at:x}: 800c11cc draws 40..7f with an unset duration register (s6); not a defined instruction.");
        int length = BattleEffectOpcodes.Length(op);
        if (at + length > bank.Length) throw new InvalidDataException($"Effect opcode 0x{op:x2} at 0x{at:x} ({length} bytes) runs past the bank.");
        int sub = BattleEffectOpcodes.IsSubPrefix(op) ? bank[at + 1] : -1;
        if (sub >= 0 && (sub < 1 || sub > BattleEffectOpcodes.SubCount)) throw new InvalidDataException($"Effect sub-opcode 0x{op:x2} 0x{sub:x2} at 0x{at:x} is outside 800b3f04's 1..6b.");
        var flow = BattleEffectOpcodes.Flow(op);
        int S16(int offset) => (short)(bank[at + offset] | bank[at + offset + 1] << 8);
        int target = flow switch
        {
            EffectFlow.Jump or EffectFlow.Call or EffectFlow.Loop or EffectFlow.Callback => at + S16(1),
            EffectFlow.Branch => at + S16(op == 0xfa ? 2 : 1),
            _ => -1,
        };
        int child = op switch { 0xe0 => at + 1 + S16(1), 0xe3 => at + S16(1), _ => -1 };
        return new(at, op, sub, length, flow, target, child);
    }

    /// <summary>The instructions reachable from the programs of <paramref name="headers"/> (and of the children they
    /// spawn), keyed by bank offset; <paramref name="children"/> collects every spawned header.</summary>
    public static SortedDictionary<int, EffectInstruction> Reachable(byte[] bank, IEnumerable<int> headers, ISet<int>? children = null)
    {
        var result = new SortedDictionary<int, EffectInstruction>(); var seenHeaders = new HashSet<int>(); var todo = new Stack<int>();
        void Header(int header) { if (seenHeaders.Add(header)) todo.Push(ProgramOf(bank, header)); }
        foreach (int header in headers) Header(header);
        while (todo.Count > 0)
        {
            int at = todo.Pop();
            while (!result.ContainsKey(at))
            {
                var instruction = Decode(bank, at); result[at] = instruction;
                if (instruction.Target >= 0) todo.Push(instruction.Target);
                if (instruction.Child >= 0) { children?.Add(instruction.Child); Header(instruction.Child); }
                if (instruction.Flow is EffectFlow.End or EffectFlow.Hold or EffectFlow.Restart or EffectFlow.Jump or EffectFlow.Return) break;
                at += instruction.Length;
            }
        }
        return result;
    }
}
