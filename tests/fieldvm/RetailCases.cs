using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// Runs the states produced by retail_field_cases.py (the original handlers in the MIPS sandbox) through the runtime
/// interpreter's Step and compares PC, variable bank, every slot, stack, flags and the yield / slot-ended globals.
/// </summary>
internal static class RetailCases
{
    private const int ActorCount = 4, Start = 0x200;

    private sealed class Host : UnboundFieldHost
    {
        public Host(int[] party) : base(party) { }
    }

    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int passed = 0, failed = 0;
        var perOpcode = new SortedDictionary<string, (int Pass, int Fail)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var code = Convert.FromHexString(item.GetProperty("code").GetString()!);
            string name = code[0] == 0xfe ? $"fe{code[1]:x2}" : $"{code[0]:x2}";
            string? mismatch;
            try { mismatch = Compare(item, code); }
            catch (Exception error) { mismatch = "threw " + error.Message; }
            var tally = perOpcode.GetValueOrDefault(name);
            if (mismatch is null) { passed++; tally.Pass++; }
            else
            {
                failed++; tally.Fail++;
                if (tally.Fail <= 2) Console.WriteLine($"MISMATCH {name} {Convert.ToHexStringLower(code)}: {mismatch}");
            }
            perOpcode[name] = tally;
        }
        Console.WriteLine($"retail cases: {passed} match, {failed} differ over {perOpcode.Count} opcodes ({string.Join(" ", perOpcode.Select(kv => $"{kv.Key}:{kv.Value.Pass}/{kv.Value.Pass + kv.Value.Fail}"))})");
        return failed == 0 ? 0 : 1;
    }

    private static string? Compare(JsonElement item, byte[] instruction)
    {
        var bitmap = Convert.FromHexString(item.GetProperty("bitmap").GetString()!);
        var file = new byte[FieldScript.EntryTable + ActorCount * 64 + 0x400];
        bitmap.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(FieldScript.ActorCountOffset), ActorCount);
        var entries = item.GetProperty("entries");
        for (int actor = 0; actor < ActorCount; actor++)
            for (int slot = 0; slot < 32; slot++)
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(FieldScript.EntryTable + (actor * 32 + slot) * 2), (ushort)entries[actor][slot].GetInt32());
        instruction.CopyTo(file, FieldScript.EntryTable + ActorCount * 64 + Start);
        var script = new FieldScript(file);
        var campaign = new ScriptVariables(0, 0x400); var field = new ScriptVariables(0x400, 0x400);
        var bank = new FieldVariableBank(campaign, field);
        var vars = Convert.FromHexString(item.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2) bank.Write(offset, BinaryPrimitives.ReadUInt16LittleEndian(vars.AsSpan(offset)));
        var party = item.GetProperty("party").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var host = new Host(party) { Buttons = item.GetProperty("pad").GetInt32(), AccumulatedButtons = item.GetProperty("accumulated").GetInt32() };
        bool camera = item.TryGetProperty("camera", out var cameraHex);
        if (item.TryGetProperty("screen", out var screenHex)) CameraRegisters.LoadScreen(host.Screen, Convert.FromHexString(screenHex.GetString()!));
        if (camera) CameraRegisters.Load(host, Convert.FromHexString(cameraHex.GetString()!), item.GetProperty("release").GetInt32());
        if (item.TryGetProperty("positions", out var positions))
            for (int actor = 0; actor < ActorCount; actor++)
                host.Positions[actor] = new Fixed3(positions[actor][0].GetInt32(), positions[actor][1].GetInt32(), positions[actor][2].GetInt32());
        var vm = new FieldInterpreter(script, bank, host);
        var entities = item.GetProperty("entities");
        for (int actor = 0; actor < ActorCount; actor++) Load(vm.Entities[actor], entities[actor]);
        vm.Select(0);
        vm.SlotEnded = item.GetProperty("ended").GetInt32() != 0;
        vm.Yielded = false;
        vm.Budget = 8;
        vm.Step();
        if (instruction[0] == 0xc6 && vm.Budget != 8 + 0x20) return $"budget {vm.Budget}";
        var after = item.GetProperty("after");
        if (after.TryGetProperty("budget", out var budget) && budget.GetInt32() != vm.Budget) return $"budget retail {budget.GetInt32()}, runtime {vm.Budget}";
        if (camera)
        {
            string? difference = CameraRegisters.Diff(host, Convert.FromHexString(cameraHex.GetString()!), Convert.FromHexString(after.GetProperty("camera").GetString()!), after.GetProperty("release").GetInt32());
            if (difference is not null) return "camera " + difference;
            difference = CameraRegisters.DiffScreen(host.Screen, Convert.FromHexString(screenHex.GetString()!), Convert.FromHexString(after.GetProperty("screen").GetString()!));
            if (difference is not null) return "screen " + difference;
            if (after.GetProperty("projection").ValueKind == JsonValueKind.Number && (uint)after.GetProperty("projection").GetInt64() != (uint)host.Camera.Projection)
                return $"projection retail {after.GetProperty("projection").GetInt64():x}, runtime {host.Camera.Projection:x}";
        }
        var expectedVars = Convert.FromHexString(after.GetProperty("vars").GetString()!);
        for (int offset = 0; offset < 0x800; offset += 2)
        {
            int expected = BinaryPrimitives.ReadUInt16LittleEndian(expectedVars.AsSpan(offset)), actual = bank.Read(offset, true);
            if (expected != actual) return $"variable 0x{offset:x}: retail {expected:x4}, runtime {actual:x4}";
        }
        var afterEntities = after.GetProperty("entities");
        for (int actor = 0; actor < ActorCount; actor++)
        {
            string? difference = Diff(vm.Entities[actor], afterEntities[actor]);
            if (difference is not null) return $"actor {actor}: {difference}";
        }
        if (after.GetProperty("accumulated").GetInt32() != (host.AccumulatedButtons & 0xffff)) return $"accumulated buttons retail {after.GetProperty("accumulated").GetInt32():x}, runtime {host.AccumulatedButtons:x}";
        if ((after.GetProperty("yielded").GetInt32() != 0) != vm.Yielded) return $"yield: retail {after.GetProperty("yielded").GetInt32()}, runtime {vm.Yielded}";
        if ((after.GetProperty("ended").GetInt32() != 0) != vm.SlotEnded) return $"slot ended: retail {after.GetProperty("ended").GetInt32()}, runtime {vm.SlotEnded}";
        return null;
    }

    private static void Load(FieldScriptEntity entity, JsonElement e)
    {
        entity.Flags0 = e.GetProperty("flags0").GetUInt32();
        entity.Flags4 = e.GetProperty("flags4").GetUInt32();
        entity.Flags12C = e.GetProperty("flags12c").GetUInt32();
        entity.Pc = (ushort)e.GetProperty("pc").GetInt32();
        entity.CurrentSlot = (byte)e.GetProperty("current").GetInt32();
        entity.WaitedSlot = (byte)e.GetProperty("waited").GetInt32();
        for (int i = 0; i < 4; i++) entity.Stack[i] = (ushort)e.GetProperty("stack")[i].GetInt32();
        for (int i = 0; i < 8; i++)
        {
            var s = e.GetProperty("slots")[i]; var slot = entity.Slots[i];
            slot.Pc = (ushort)s.GetProperty("pc").GetInt32(); slot.Counter = (byte)s.GetProperty("counter").GetInt32();
            slot.Script = (byte)s.GetProperty("script").GetInt32(); slot.Flags = s.GetProperty("flags").GetUInt32();
        }
    }

    private static string? Diff(FieldScriptEntity entity, JsonElement e)
    {
        if (entity.Flags0 != e.GetProperty("flags0").GetUInt32()) return $"flags0 retail {e.GetProperty("flags0").GetUInt32():x}, runtime {entity.Flags0:x}";
        if (entity.Flags4 != e.GetProperty("flags4").GetUInt32()) return $"flags4 retail {e.GetProperty("flags4").GetUInt32():x}, runtime {entity.Flags4:x}";
        if (entity.Flags12C != e.GetProperty("flags12c").GetUInt32()) return $"+0x12c retail {e.GetProperty("flags12c").GetUInt32():x}, runtime {entity.Flags12C:x}";
        if (entity.Pc != e.GetProperty("pc").GetInt32()) return $"pc retail {e.GetProperty("pc").GetInt32():x}, runtime {entity.Pc:x}";
        if (entity.CurrentSlot != e.GetProperty("current").GetInt32()) return "current slot";
        if (entity.WaitedSlot != e.GetProperty("waited").GetInt32()) return $"waited slot retail {e.GetProperty("waited").GetInt32()}, runtime {entity.WaitedSlot}";
        for (int i = 0; i < 4; i++) if (entity.Stack[i] != e.GetProperty("stack")[i].GetInt32()) return $"stack[{i}]";
        for (int i = 0; i < 8; i++)
        {
            var s = e.GetProperty("slots")[i]; var slot = entity.Slots[i];
            if (slot.Pc != s.GetProperty("pc").GetInt32()) return $"slot {i} pc retail {s.GetProperty("pc").GetInt32():x}, runtime {slot.Pc:x}";
            if (slot.Counter != s.GetProperty("counter").GetInt32()) return $"slot {i} counter retail {s.GetProperty("counter").GetInt32()}, runtime {slot.Counter}";
            if (slot.Script != s.GetProperty("script").GetInt32()) return $"slot {i} script retail {s.GetProperty("script").GetInt32():x}, runtime {slot.Script:x}";
            if (slot.Flags != s.GetProperty("flags").GetUInt32()) return $"slot {i} flags retail {s.GetProperty("flags").GetUInt32():x8}, runtime {slot.Flags:x8}";
        }
        return null;
    }
}
