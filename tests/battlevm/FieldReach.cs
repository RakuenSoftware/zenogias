// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Field;

namespace Xeno.Tests.BattleVm;

/// <summary>The field scanner's reachability walk, shared by the opcode scan (tests/fieldvm OpcodeScanner) and the
/// destination scan (FieldDestinations).</summary>
internal static class FieldReach
{
    /// <summary>The instructions reachable from every entry point of every actor, following branch, jump and call targets;
    /// each decode problem goes to <paramref name="fail"/> (message, opcode name).</summary>
    public static Dictionary<int, FieldInstruction> Reach(FieldScript script, Action<string, string?> fail)
    {
        var code = script.Code.Span;
        var starts = new Dictionary<int, FieldInstruction>();
        var owner = new int[code.Length];
        Array.Fill(owner, -1);
        var pending = new Stack<(int Pc, string From)>();
        for (int actor = 0; actor < script.ActorCount; actor++)
            for (int slot = 0; slot < FieldScript.SlotsPerActor; slot++)
                if (script.Entry(actor, slot) != 0) pending.Push((script.Entry(actor, slot), $"actor {actor} slot {slot}"));
        void Fail(string message, string? opcode = null) => fail(message, opcode);
        while (pending.Count > 0)
        {
            var (pc, from) = pending.Pop();
            while (true)
            {
                if (pc == code.Length) break; // a fall-through onto the code end (padding after a terminal)
                if ((uint)pc >= (uint)code.Length) { Fail($"target 0x{pc:x4} outside the 0x{code.Length:x}-byte code (from {from})"); break; }
                if (starts.ContainsKey(pc)) break;
                if (owner[pc] >= 0) { Fail($"misaligned: 0x{pc:x4} lies inside the instruction at 0x{owner[pc]:x4} (from {from})"); break; }
                FieldInstruction instruction;
                try { instruction = FieldOpcodes.Decode(code, pc); }
                catch (FieldScriptException error)
                {
                    Fail(error.Message, error.Code >= 0x100 ? $"fe{error.Code & 0xff:x2}" : error.Code >= 0 ? $"{error.Code:x2}" : null);
                    break;
                }
                for (int at = pc + 1; at < instruction.Next; at++)
                    if (starts.ContainsKey(at) || owner[at] >= 0) { Fail($"misaligned: instruction {instruction.Opcode.Name} at 0x{pc:x4} covers 0x{at:x4}, already decoded (from {from})"); break; }
                starts[pc] = instruction;
                for (int at = pc; at < instruction.Next; at++) owner[at] = pc;
                var flow = instruction.Opcode.Flow;
                if (flow is OpcodeFlow.Jump or OpcodeFlow.Branch or OpcodeFlow.Call)
                    pending.Push((FieldOpcodes.Target(code, instruction), $"{instruction.Opcode.Name} at 0x{pc:x4}"));
                if (flow is OpcodeFlow.Jump or OpcodeFlow.Return or OpcodeFlow.Stop) break;
                from = $"{instruction.Opcode.Name} at 0x{pc:x4}";
                pc = instruction.Next;
            }
        }
        return starts;
    }
}
