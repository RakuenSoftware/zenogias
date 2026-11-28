// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Battle;

/// <summary>How a Gear action/animation instruction leaves the interpreter loop (battle overlay 800ab0d4..800adee8).</summary>
public enum GearFlow : byte
{
    /// <summary>Advances by its length and continues (exit 800adebc).</summary>
    Next,
    /// <summary>Stays on itself every frame (00: 800ab114 restores s3 = s5 and exits 800adeb8).</summary>
    Stop,
    /// <summary>Waits on itself (s3 = s5, 800adeb8) until its condition holds, then advances by its length.</summary>
    Wait,
    /// <summary>Jumps to the instruction start + s16 operand (+2): 32 (800ac80c -> 800ad704).</summary>
    Jump,
    /// <summary>Jumps to start + s16 when its condition holds, else advances by its length.</summary>
    Branch,
    /// <summary>63 (800ad6dc): stores the next instruction at controller +a0 (resumed by the sub-timeline 800ae304) and
    /// jumps to start + s16.</summary>
    Call,
    /// <summary>Ends the program: 16/17 (800a9ff0) and 74 (800bf998) reset the controller and leave through 800adee8
    /// without storing the cursor.</summary>
    End,
}

public readonly record struct GearOpcodeInfo(int Opcode, uint Handler, int Length, GearFlow Flow);

/// <summary>
/// The Gear action/animation language: u16 words, opcode = low byte, argument = high byte, operands follow as u16 words.
/// Opcodes below 76h dispatch through the battle overlay's table 8007056c + op*4 (800ab0f8); 76h and above stop on
/// themselves (800adeb4: s3 -= 2). Lengths are the cursor advance measured in the MIPS sandbox for every handler
/// (tests/battlefx/retail/probe_gear_lengths.py -> probe_gear_lengths.json, probe_gear_stubbed.json: the cursor is the
/// callee-saved s3, so stubbing a handler's callees cannot change it) and the hand-read flows cited below.
/// </summary>
public static class GearProgramOpcodes
{
    public const uint DispatchTable = 0x8007056c, Interpreter = 0x800ab0d4;
    public const int Count = 0x76;

    private static readonly uint[] Handlers =
    [
        0x800ab114, 0x800ab11c, 0x800ab180, 0x800ab1b0, 0x800ab1fc, 0x800ab284, 0x800ab44c, 0x800ab45c, 0x800ab46c, 0x800ab484, 0x800ab49c, 0x800ab4b8, 0x800ab520, 0x800ab554, 0x800ab570, 0x800ab58c,
        0x800ab5b0, 0x800ab5d4, 0x800ab678, 0x800ab704, 0x800ab778, 0x800ab898, 0x800abb48, 0x800abbb8, 0x800abbcc, 0x800abbf8, 0x800abc08, 0x800abccc, 0x800abefc, 0x800abf2c, 0x800abfec, 0x800abff4,
        0x800ac030, 0x800ac058, 0x800ac088, 0x800ac154, 0x800ac184, 0x800ac194, 0x800ac4a8, 0x800ac520, 0x800ac560, 0x800ac560, 0x800ac660, 0x800ac684, 0x800ac6a8, 0x800ac6a8, 0x800ac758, 0x800ac794,
        0x800ac7ac, 0x800ac7b8, 0x800ac80c, 0x800ac818, 0x800ac838, 0x800ac85c, 0x800ac880, 0x800ac8c0, 0x800ac8f0, 0x800ac930, 0x800ac984, 0x800ac9d4, 0x800aca04, 0x800aca3c, 0x800acaa0, 0x800acbcc,
        0x800acbdc, 0x800acc24, 0x800acc98, 0x800acc98, 0x800acd64, 0x800acd8c, 0x800acdcc, 0x800acdf4, 0x800ace34, 0x800ace3c, 0x800ace70, 0x800ad020, 0x800ad048, 0x800ad088, 0x800ad0b0, 0x800ad0f0,
        0x800ad230, 0x800ad25c, 0x800ad2bc, 0x800ad2fc, 0x800ad338, 0x800ad370, 0x800ad3a8, 0x800ad3c0, 0x800ad3f0, 0x800ad424, 0x800ad468, 0x800ad4ac, 0x800ad550, 0x800ad5a0, 0x800ad5d4, 0x800ad5e8,
        0x800ad5fc, 0x800ad660, 0x800ad68c, 0x800ad6dc, 0x800ad714, 0x800ad724, 0x800ad724, 0x800ad990, 0x800adbf4, 0x800adc9c, 0x800adcf0, 0x800add04, 0x800add34, 0x800add4c, 0x800add58, 0x800adda8,
        0x800addcc, 0x800addf8, 0x800ade1c, 0x800ade38, 0x800ade50, 0x800ade60,
    ];

    // Bytes per instruction (opcode word included), sandbox-measured; a Wait/Branch opcode's length is its advance when
    // its condition lets it continue.
    private static readonly byte[] Lengths =
    [
        2, 4, 2, 2, 4, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2,
        2, 4, 4, 6, 4, 4, 2, 2, 4, 2, 14, 32, 2, 20, 2, 2,
        2, 2, 4, 4, 2, 10, 2, 2, 4, 4, 2, 2, 8, 8, 4, 2,
        4, 4, 4, 4, 4, 4, 6, 4, 4, 4, 2, 4, 4, 2, 4, 2,
        8, 8, 2, 2, 8, 8, 8, 8, 2, 8, 2, 8, 8, 8, 8, 2,
        8, 2, 10, 2, 4, 4, 4, 2, 2, 2, 2, 2, 4, 4, 4, 4,
        2, 4, 10, 4, 4, 8, 8, 10, 2, 2, 2, 4, 2, 2, 4, 2,
        4, 4, 2, 2, 2, 4,
    ];

    private static GearFlow FlowOf(int op) => op switch
    {
        0x00 => GearFlow.Stop,
        // 01 800ab11c: counter +40 += frame step until the operand; 22 800ac088, 28/29 800ac560 (800aeef8), 2a/2b
        // 800ac660/800ac684, 2c/2d 800ac6a8: restore s3 = s5 until their test passes.
        0x01 or 0x22 or 0x28 or 0x29 or 0x2a or 0x2b or 0x2c or 0x2d => GearFlow.Wait,
        0x16 or 0x17 or 0x74 => GearFlow.End,
        0x32 => GearFlow.Jump,
        // 34 800ac838 (byte +22 clear), 35 800ac85c / field 801e4dc4 (kernel random >= 4000h),
        // 3e 800acaa0 (target scan), 5c 800ad550 (position equals +88/+8a/+8c),
        // 70 800addcc (+3a equals 800c3e30; jumps and waits), 75 800ade60 (heading equals +56).
        0x34 or 0x35 or 0x3e or 0x5c or 0x70 or 0x75 => GearFlow.Branch,
        0x63 => GearFlow.Call,
        _ => GearFlow.Next,
    };

    public static GearOpcodeInfo Info(int opcode)
    {
        if ((uint)opcode >= Count) return new(opcode, 0x800adeb4, 0, GearFlow.Stop);
        return new(opcode, Handlers[opcode], Lengths[opcode], FlowOf(opcode));
    }
}

/// <summary>One decoded Gear program instruction.</summary>
public readonly record struct GearInstruction(int Offset, int Opcode, int Argument, int Length, GearFlow Flow, int Target)
{
    /// <summary>u16 operand word n (0-based, after the opcode word) of the instruction in <paramref name="program"/>.</summary>
    public ushort Word(ReadOnlySpan<byte> program, int n) => (ushort)(program[Offset + 2 + n * 2] | program[Offset + 3 + n * 2] << 8);
}

/// <summary>Decodes Gear programs with the established lengths, following jumps, branches and calls.</summary>
public static class GearProgramDecoder
{
    public static GearInstruction Decode(ReadOnlySpan<byte> program, int at)
    {
        if (at < 0 || at + 2 > program.Length) throw new InvalidDataException($"Gear program instruction at 0x{at:x} is outside the {program.Length}-byte program.");
        int op = program[at], argument = program[at + 1];
        var info = GearProgramOpcodes.Info(op);
        int length = info.Opcode >= GearProgramOpcodes.Count ? 2 : info.Length;
        if (at + length > program.Length) throw new InvalidDataException($"Gear program opcode 0x{op:x2} at 0x{at:x} ({length} bytes) runs past the {program.Length}-byte program.");
        int target = -1;
        // 14 with argument fd (800ab870..800ab874): after starting its programs through 800aa934 it leaves through
        // 800adee8 without storing the cursor, so the program the call installed runs on; this one ends.
        if (op == 0x14 && argument == 0xfd) return new(at, op, argument, length, GearFlow.End, -1);
        if (info.Flow is GearFlow.Jump or GearFlow.Branch or GearFlow.Call) target = at + (short)(program[at + 2] | program[at + 3] << 8);
        return new(at, op, argument, length, info.Flow, target);
    }

    /// <summary>Every instruction reachable from <paramref name="entry"/>, in offset order.</summary>
    public static SortedDictionary<int, GearInstruction> Reachable(ReadOnlySpan<byte> program, int entry = 0)
    {
        var result = new SortedDictionary<int, GearInstruction>(); var todo = new Stack<int>(); todo.Push(entry);
        while (todo.Count > 0)
        {
            int at = todo.Pop();
            while (!result.ContainsKey(at))
            {
                var instruction = Decode(program, at); result[at] = instruction;
                if (instruction.Target >= 0)
                {
                    if (instruction.Target >= program.Length) throw new InvalidDataException($"Gear program opcode 0x{instruction.Opcode:x2} at 0x{at:x} targets 0x{instruction.Target:x}, outside the program.");
                    todo.Push(instruction.Target);
                }
                if (instruction.Flow is GearFlow.Stop or GearFlow.End or GearFlow.Jump || instruction.Opcode >= GearProgramOpcodes.Count) break;
                at += instruction.Length;
            }
        }
        return result;
    }
}
