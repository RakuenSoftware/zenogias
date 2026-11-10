using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xeno.Tests.Domain;

/// <summary>Replays owned-retail fe 72 cases through the converter's compiled turn-toward-angle effects.</summary>
public static class AngleStepContracts
{
    // One source actor record, as the field converter emits it.
    const string World = "\"entities\":{\"0\":{\"initialized\":false,\"enabled\":true,\"update_tick\":-1,\"flags0\":176,\"flags4\":2048,\"position\":{\"x\":0,\"y\":0,\"z\":0},\"destination\":{\"x\":0,\"z\":0},\"dialogue_style\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0,\"flags\":0}}},\"checkpoint\":{\"pending\":false,\"position\":{\"x\":0,\"y\":0,\"z\":0},\"layer\":0,\"heading\":0,\"camera_sector\":0}";

    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file));
        var root = fixture.RootElement;
        // Field-local words as field 70 uses them: destination 0x400 aliases the current angle.
        string program = "{\"source\":{\"variable_signed\":{\"1024\":true,\"1026\":true,\"1028\":true}},\"world\":{\"vars\":{\"1024\":0,\"1026\":0,\"1028\":0}," + World + "}}";
        using var source = JsonDocument.Parse(program);
        var bindings = new XenoFieldBindings<int>(source.RootElement);
        var step = Bind(bindings, root.GetProperty("variable_effects"));
        var world = new XenoWorld(); var locals = bindings.Field.Variables; int cases = 0;
        foreach (var sample in root.GetProperty("cases").EnumerateArray())
        {
            long current = sample[0].GetInt64(), target = sample[1].GetInt64(), amount = sample[2].GetInt64(), expected = sample[3].GetInt64();
            locals.Write(0x400, current); locals.Write(0x402, target); locals.Write(0x404, amount); step(world);
            if (locals.Read(0x400, false) != expected) throw new Exception($"fe 72 differs from retail 80073930 for current={current} target={target} step={amount}: {locals.Read(0x400, false)} != {expected}.");
            if (locals.Read(0x402, true) != target || locals.Read(0x404, true) != amount) throw new Exception("fe 72 changed its target or step operand.");
            cases++;
        }
        // Signed immediates are baked into the effects; bind a bounded sample.
        int immediates = 0;
        foreach (var sample in root.GetProperty("cases").EnumerateArray())
        {
            if (immediates == 512) break;
            long current = sample[0].GetInt64(), target = sample[1].GetInt64(), amount = sample[2].GetInt64(), expected = sample[3].GetInt64();
            var effects = JsonNode.Parse(root.GetProperty("immediate_effects").GetRawText())!.AsArray();
            int operand = 0;
            foreach (var effect in effects)
            {
                // The lowering reads current, then target (twice) and step (twice), in source order.
                var value = effect!["value"];
                if (value == null || effect["op"]!.GetValue<string>() is "math" && effect["operator"]!.GetValue<string>() is not ("sub" or "mul")) continue;
                if (effect["op"]!.GetValue<string>() == "math" && effect["operator"]!.GetValue<string>() == "mul" && value.GetValue<long>() == 2) continue;
                effect["value"] = (operand++) switch { 0 => current, 1 => target, 2 => amount, 3 => amount, 4 => target, 5 => target, _ => throw new Exception("Unexpected immediate operand in the fe 72 lowering.") };
            }
            if (operand != 6) throw new Exception("The fe 72 immediate lowering changed its operand order.");
            using var document = JsonDocument.Parse(effects.ToJsonString());
            Bind(bindings, document.RootElement)(world);
            if (locals.Read(0x400, false) != expected) throw new Exception($"Immediate fe 72 differs from retail for current={current} target={target} step={amount}.");
            immediates++;
        }
        for (int warm = 0; warm < 64; warm++) { locals.Write(0x400, warm * 64); locals.Write(0x402, 4095 - warm); locals.Write(0x404, 32); step(world); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int current = 0; current < 4096; current += 7) for (int target = 0; target < 4096; target += 61) { locals.Write(0x400, current); locals.Write(0x402, target); locals.Write(0x404, 32); step(world); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (bytes != 0) throw new Exception("fe 72's compiled angle step allocates.");
        Console.WriteLine($"XENO_TYPED_ANGLE_STEP_PASS retail_cases={cases} immediate_cases={immediates} runtime_bytes={bytes} aliased_destination=1 field_locals=1");
    }

    static Action<XenoWorld> Bind(XenoFieldBindings<int> bindings, JsonElement effects)
    {
        var bound = new List<Action<XenoWorld>>();
        foreach (var effect in effects.EnumerateArray()) bound.Add(bindings.BindEffect(effect));
        var steps = bound.ToArray();
        return world => { foreach (var step in steps) step(world); };
    }
}
