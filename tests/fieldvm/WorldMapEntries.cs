// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// Lists every field instruction 56 (80093014: leave for the world map) of every field archive on a disc, decoded with
/// the runtime decoder from every actor's entry points, following branch, jump and call targets (as the opcode scan).
/// Operands: +1 field (flag 0x80), +3 position (0x40), +5 heading (0x20), +7 mode (0x10); a set flag bit makes the
/// operand an immediate, a clear one names a script variable. The JSON lists each site with the operands as written.
/// </summary>
internal static class WorldMapEntries
{
    public static int Run(string image, string output)
    {
        using var disc = XenoDisc.OpenImage(image);
        var sites = new List<Dictionary<string, object>>();
        int count = FieldArchive.FieldCount(disc), fields = 0;
        for (int index = 0; index < count; index++)
        {
            var raw = disc.Field(index);
            if (!FieldArchive.IsArchive(raw)) continue;
            var script = new FieldScript(new FieldArchive(raw).Script); fields++;
            var code = script.Code.Span;
            var seen = new HashSet<int>(); var pending = new Stack<(int Pc, int Actor, int Slot)>();
            for (int actor = 0; actor < script.ActorCount; actor++)
                for (int slot = 0; slot < FieldScript.SlotsPerActor; slot++)
                    if (script.Entry(actor, slot) != 0) pending.Push((script.Entry(actor, slot), actor, slot));
            while (pending.Count > 0)
            {
                var (pc, actor, slot) = pending.Pop();
                while ((uint)pc < (uint)code.Length && seen.Add(pc))
                {
                    FieldInstruction instruction;
                    try { instruction = FieldOpcodes.Decode(code, pc); }
                    catch (FieldScriptException) { break; }
                    if (instruction.Code == 0x56)
                    {
                        int flags = code[pc + 9]; var bytes = code.Slice(pc, 10).ToArray();
                        object Operand(int offset, int mask) => (flags & mask) != 0
                            ? BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset))
                            : $"var{BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset))}";
                        sites.Add(new()
                        {
                            ["disc"] = disc.DiscNumber, ["field"] = index, ["actor"] = actor, ["slot"] = slot, ["pc"] = pc,
                            ["target"] = Operand(1, 0x80), ["position"] = Operand(3, 0x40), ["heading"] = Operand(5, 0x20), ["mode"] = Operand(7, 0x10),
                        });
                    }
                    var flow = instruction.Opcode.Flow;
                    if (flow is OpcodeFlow.Jump or OpcodeFlow.Branch or OpcodeFlow.Call) pending.Push((FieldOpcodes.Target(code, instruction), actor, slot));
                    if (flow is OpcodeFlow.Jump or OpcodeFlow.Return or OpcodeFlow.Stop) break;
                    pc = instruction.Next;
                }
            }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(sites, new JsonSerializerOptions { WriteIndented = false }) + "\n");
        var positions = sites.Select(site => site["position"].ToString()).Distinct().OrderBy(text => text, StringComparer.Ordinal);
        var modes = sites.Select(site => site["mode"].ToString()).Distinct().OrderBy(text => text, StringComparer.Ordinal);
        Console.WriteLine($"XENO_WORLDMAP_ENTRY_SCAN disc={disc.DiscNumber} fields={fields} sites={sites.Count} fields_with_56={sites.Select(site => site["field"]).Distinct().Count()} positions={string.Join(',', positions)} modes={string.Join(',', modes)}");
        return 0;
    }
}
