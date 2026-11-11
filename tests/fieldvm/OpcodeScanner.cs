using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// Decodes every script of every field archive on the discs with the runtime decoder: from each actor's 32 entry
/// points, following fall-through, branch, jump and call targets. Proves the decoder (no instruction start inside
/// another instruction, every instruction ends inside the code) and lists per opcode: count, fields, implemented.
/// Entry 0 is not followed: code offset 0 holds the field's entrance table (0xff, then 7-byte rows), which unused
/// slots point at.
/// </summary>
internal static class OpcodeScanner
{
    private sealed class Usage
    {
        public int Count;
        public readonly SortedSet<string> Fields = new(StringComparer.Ordinal);
    }

    public static int Run(string[] images, string report, Func<int, bool> implemented)
    {
        var usage = new Dictionary<int, Usage>();
        var errors = new List<string>();
        var errorOpcodes = new Dictionary<string, int>();
        int fields = 0, scripts = 0, instructions = 0, cleanFields = 0;
        long reachedBytes = 0, codeBytes = 0;
        var linear = new int[3]; // exact end, stopped early on unknown, misaligned
        foreach (string image in images)
        {
            using var disc = XenoDisc.OpenImage(image);
            int count = FieldArchive.FieldCount(disc);
            for (int index = 0; index < count; index++)
            {
                var raw = disc.Field(index);
                if (!FieldArchive.IsArchive(raw)) continue;
                string name = $"{disc.DiscNumber}:{index}";
                FieldScript script;
                try { script = new FieldScript(new FieldArchive(raw).Script); }
                catch (Exception error) { errors.Add($"{name}: script container: {error.Message}"); continue; }
                fields++;
                var code = script.Code.Span;
                codeBytes += code.Length;
                var starts = new Dictionary<int, FieldInstruction>();
                var owner = new int[code.Length];
                Array.Fill(owner, -1);
                var pending = new Stack<(int Pc, string From)>();
                for (int actor = 0; actor < script.ActorCount; actor++)
                    for (int slot = 0; slot < FieldScript.SlotsPerActor; slot++)
                        if (script.Entry(actor, slot) != 0) pending.Push((script.Entry(actor, slot), $"actor {actor} slot {slot}"));
                scripts += script.ActorCount * FieldScript.SlotsPerActor;
                bool clean = true;
                void Fail(string message, string? opcode = null)
                {
                    clean = false;
                    if (errors.Count < 4000) errors.Add($"{name}: {message}");
                    if (opcode is not null) errorOpcodes[opcode] = errorOpcodes.GetValueOrDefault(opcode) + 1;
                }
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
                foreach (var instruction in starts.Values)
                {
                    if (!usage.TryGetValue(instruction.Code, out var entry)) usage[instruction.Code] = entry = new Usage();
                    entry.Count++; entry.Fields.Add(name);
                    reachedBytes += instruction.Length;
                }
                instructions += starts.Count;
                if (clean) cleanFields++;
                // Linear sweep from 0 as an extra alignment check (code may hold unreachable bytes).
                int sweep = 0; int state = 0;
                while (sweep < code.Length)
                {
                    try { sweep = FieldOpcodes.Decode(code, sweep).Next; }
                    catch (FieldScriptException) { state = 1; break; }
                }
                if (state == 0 && sweep != code.Length) state = 2;
                linear[state]++;
            }
        }
        var rows = FieldOpcodes.All.Select(info => (info, use: usage.GetValueOrDefault(info.Code))).ToList();
        int used = rows.Count(r => r.use is not null), usedImplemented = rows.Count(r => r.use is not null && implemented(r.info.Code));
        long occurrences = rows.Sum(r => (long)(r.use?.Count ?? 0)), covered = rows.Where(r => r.use is not null && implemented(r.info.Code)).Sum(r => (long)r.use!.Count);
        string summary = $"{fields} field scripts, {scripts} entry points, {instructions} reachable instructions ({reachedBytes} of {codeBytes} code bytes); {cleanFields} fields decode with no error, {fields - cleanFields} with errors; " +
                         $"opcodes used {used}, implemented {usedImplemented}; occurrences {occurrences}, covered {covered} ({(occurrences == 0 ? 0 : 100.0 * covered / occurrences):F1}%); linear sweep: {linear[0]} exact, {linear[1]} stop at an unestablished opcode, {linear[2]} overrun";
        Console.WriteLine(summary);
        foreach (var (op, n) in errorOpcodes.OrderByDescending(kv => kv.Value)) Console.WriteLine($"  decode stops at {op}: {n}");
        var text = new StringBuilder();
        text.AppendLine("# Field script opcodes (generated by `tests/fieldvm` scan)");
        text.AppendLine();
        text.AppendLine("Every script of every field archive on disc 1 and disc 2, decoded with the runtime decoder from all 32 entry points of every actor, following branch, jump and call targets.");
        text.AppendLine();
        text.AppendLine(summary);
        text.AppendLine();
        text.AppendLine("Evidence: Sandbox = retail handler run in the MIPS sandbox (consistent PC advance); Static = the handler's own PC update read from the overlay; Manual = handler read by hand (note cites addresses); Unconfirmed = outside table only.");
        text.AppendLine();
        text.AppendLine($"Fields are written disc:field; the full field list of every opcode is in {Path.GetFileName(Path.ChangeExtension(report, ".json"))}.");
        text.AppendLine();
        text.AppendLine("| opcode | handler | length | flow | evidence | count | fields | implemented | example fields |");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var (info, use) in rows.OrderByDescending(r => r.use?.Count ?? 0).ThenBy(r => r.info.Code))
        {
            if (use is null) continue;
            string examples = string.Join(" ", use.Fields.Take(6));
            text.AppendLine($"| {info.Name} | {info.Handler:x8} | {(info.Flow == OpcodeFlow.Unknown ? "?" : info.Length.ToString())} | {info.Flow} | {info.Evidence} | {use.Count} | {use.Fields.Count} | {(implemented(info.Code) ? "yes" : "no")} | {examples} |");
        }
        text.AppendLine();
        text.AppendLine("## Opcodes not reached by any script");
        text.AppendLine();
        text.AppendLine(string.Join(" ", rows.Where(r => r.use is null).Select(r => r.info.Name)));
        text.AppendLine();
        text.AppendLine($"## Decode errors ({errors.Count})");
        text.AppendLine();
        foreach (var line in errors.Take(300)) text.AppendLine($"- {line}");
        File.WriteAllText(report, text.ToString());
        // Full field lists per opcode next to the report.
        var full = rows.Where(r => r.use is not null).ToDictionary(r => r.info.Name, r => new { count = r.use!.Count, implemented = implemented(r.info.Code), fields = r.use.Fields.ToArray() });
        File.WriteAllText(Path.ChangeExtension(report, ".json"), System.Text.Json.JsonSerializer.Serialize(full));
        return errors.Count == 0 ? 0 : 1;
    }
}
