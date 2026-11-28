// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>Where the menu request opcodes occur: field, actor, entry slot, operand (fe 58 / 59 / 5a / 56 / cf literal or variable).</summary>
internal static class MenuSites
{
    public static int Run(string image, int opcode)
    {
        using var disc = XenoDisc.OpenImage(image);
        for (int index = 0; index < FieldArchive.FieldCount(disc); index++)
        {
            var raw = disc.Field(index); if (!FieldArchive.IsArchive(raw)) continue;
            FieldScript script; try { script = new FieldScript(new FieldArchive(raw).Script); } catch { continue; }
            var code = script.Code.Span;
            for (int actor = 0; actor < script.ActorCount; actor++)
                for (int slot = 0; slot < FieldScript.SlotsPerActor; slot++)
                {
                    if (script.Entry(actor, slot) == 0) continue;
                    var seen = new HashSet<int>(); var pending = new Stack<int>(); pending.Push(script.Entry(actor, slot));
                    while (pending.Count > 0)
                    {
                        int pc = pending.Pop();
                        while ((uint)pc < (uint)code.Length && seen.Add(pc))
                        {
                            FieldInstruction instruction; try { instruction = FieldOpcodes.Decode(code, pc); } catch { break; }
                            if (instruction.Opcode.Code == opcode)
                            {
                                string operand = instruction.Next - pc >= 4 ? $" operand={BinaryPrimitives.ReadUInt16LittleEndian(code[(pc + 2)..]):x4}" : "";
                                Console.WriteLine($"MENU_SITE {disc.DiscNumber}:{index} actor={actor} slot={slot} pc={pc:x4}{operand} bytes={FieldOpcodes.Bytes(code, pc, instruction.Next - pc)}");
                            }
                            var flow = instruction.Opcode.Flow;
                            if (flow is OpcodeFlow.Jump or OpcodeFlow.Branch or OpcodeFlow.Call) pending.Push(FieldOpcodes.Target(code, instruction));
                            if (flow is OpcodeFlow.Jump or OpcodeFlow.Return or OpcodeFlow.Stop) break;
                            pc = instruction.Next;
                        }
                    }
                }
        }
        return 0;
    }
}
