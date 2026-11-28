// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Which scripts and maps can send the game to a field: every reachable field-change instruction on both discs (98 and 12
/// operand +1, 47 operand +2, fe cf operand +2, fe 84 operand +6 unless 0x7fff) and every world-map exit. A literal names
/// the field (low 14 bits; 0x4000 / 0x8000 are graphics flags); a variable operand is listed with the variable, and every
/// reachable store of a literal into such a variable is checked for the field as well.
/// </summary>
internal static class FieldDestinations
{
    public static int Run(string[] images, int target)
    {
        int literal = 0, variables = 0; var hits = new List<string>(); var variableSites = new SortedDictionary<int, int>();
        var stores = new List<string>();
        foreach (string image in images)
        {
            using var disc = XenoDisc.OpenImage(image);
            int count = FieldArchive.FieldCount(disc);
            var scripts = new List<(int Field, FieldScript Script, Dictionary<int, FieldInstruction> Reached)>();
            for (int index = 0; index < count; index++)
            {
                var raw = disc.Field(index);
                if (!FieldArchive.IsArchive(raw)) continue;
                FieldScript script;
                try { script = new FieldScript(new FieldArchive(raw).Script); } catch { continue; }
                scripts.Add((index, script, FieldReach.Reach(script, (_, _) => { })));
            }
            foreach (var (field, script, reached) in scripts)
            {
                var code = script.Code.Span;
                foreach (var (pc, instruction) in reached)
                {
                    int offset = instruction.Code switch { 0x98 or 0x12 => 1, 0x47 or 0x1cf => 2, 0x184 => 6, _ => -1 };
                    if (offset < 0) continue;
                    int word = code[pc + offset] | code[pc + offset + 1] << 8;
                    if (instruction.Code == 0x184 && word == (0x8000 | 0x7fff)) continue;
                    if ((word & 0x8000) == 0) { variables++; variableSites[word] = variableSites.GetValueOrDefault(word) + 1; continue; }
                    literal++;
                    if ((word & 0x3fff) == target) hits.Add($"{disc.DiscNumber}:{field}@{pc:x4} {instruction.Opcode.Name}");
                }
            }
            // Stores of a literal into a variable that names a destination: the arithmetic family's "set" (35/38 with the
            // literal flag) is the form scripts use; any reachable 35 storing the target into such a variable is reported.
            foreach (var (field, script, reached) in scripts)
            {
                var code = script.Code.Span;
                foreach (var (pc, instruction) in reached)
                {
                    if (instruction.Code != 0x35) continue;
                    int variable = code[pc + 1] | code[pc + 2] << 8, value = (short)(code[pc + 3] | code[pc + 4] << 8), flags = code[pc + 5];
                    if (!variableSites.ContainsKey(variable) || (flags & 0x40) == 0) continue;
                    if ((value & 0x3fff) == target) stores.Add($"{disc.DiscNumber}:{field}@{pc:x4} 35 var {variable:x} = {value:x}");
                }
            }
            var program = Xeno.WorldMapProgram.Load(disc);
            for (int configuration = 0; configuration < program.MapRecords.Length; configuration++)
            {
                Xeno.WorldMapPackage package;
                try { package = Xeno.WorldMapPackage.Load(disc, configuration, program); } catch { continue; }
                foreach (var group in package.ExitGroups) if (group != null) foreach (var exit in group)
                    if (exit.Kind != Xeno.WorldMapExitKind.Message && (exit.Field & 0x3fff) == target) hits.Add($"{disc.DiscNumber}:map{configuration} exit {exit}");
            }
        }
        Console.WriteLine($"FIELD_DESTINATIONS field={target} literal_changes={literal} variable_changes={variables} (variables {string.Join(' ', variableSites.Select(kv => $"{kv.Key:x}x{kv.Value}"))}) hits={hits.Count} {string.Join("; ", hits)} literal_stores_into_those_variables={stores.Count} {string.Join("; ", stores)}");
        return hits.Count == 0 && stores.Count == 0 ? 0 : 1;
    }
}
