// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>Debug listing: dump disc field pc count — linear decode from pc, plus the entry table of each actor.</summary>
internal static class Dump
{
    public static int Run(string image, int field, int pc, int count)
    {
        using var disc = XenoDisc.OpenImage(image);
        var script = new FieldScript(new FieldArchive(disc.Field(field)).Script);
        var code = script.Code.Span;
        Console.WriteLine($"actors {script.ActorCount}, code 0x{code.Length:x}");
        for (int actor = 0; actor < script.ActorCount; actor++)
        {
            var entries = new System.Text.StringBuilder();
            for (int slot = 0; slot < 32; slot++) entries.Append($"{script.Entry(actor, slot):x4} ");
            Console.WriteLine($" actor {actor}: {entries}");
        }
        for (int index = 0; index < count && pc < code.Length; index++)
        {
            try
            {
                var instruction = FieldOpcodes.Decode(code, pc);
                Console.WriteLine($"{pc:x4}: {instruction.Opcode.Name,-5} {FieldOpcodes.Bytes(code, pc, instruction.Length)}  [{instruction.Opcode.Flow} {instruction.Opcode.Evidence}]");
                pc = instruction.Next;
            }
            catch (FieldScriptException error) { Console.WriteLine($"{pc:x4}: {error.Message}  raw {FieldOpcodes.Bytes(code, pc, 16)}"); break; }
        }
        return 0;
    }
}
