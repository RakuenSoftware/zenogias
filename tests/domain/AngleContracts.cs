using System;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>Replays owned-retail ratan2 cases through field opcode CA's compiled flow effect.</summary>
public static class AngleContracts
{
    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file));
        var octant = fixture.RootElement.GetProperty("octant").GetRawText();
        // Field-local signed words, as installed for field 70's CA instruction (8009a824).
        string program = "{\"source\":{\"variable_signed\":{\"1024\":true,\"1026\":true,\"1028\":true}},\"world\":{\"vars\":{\"1024\":0,\"1026\":0,\"1028\":0},\"entities\":{},"
            + "\"checkpoint\":{\"pending\":false,\"position\":{\"x\":0,\"y\":0,\"z\":0},\"layer\":0,\"heading\":0,\"camera_sector\":0},\"angle_table\":" + octant + "}}";
        using var source = JsonDocument.Parse(program);
        var bindings = new XenoFieldBindings<int>(source.RootElement);
        Action<XenoWorld> angle;
        using (var effect = JsonDocument.Parse("""{"op":"angle","path":["vars","1024"],"y_path":["vars","1026"],"x_path":["vars","1028"],"table_path":["angle_table"],"bits":16,"signed":true}"""))
            angle = bindings.BindEffect(effect.RootElement);
        var world = new XenoWorld(); var locals = bindings.Field.Variables; int cases = 0;
        foreach (var sample in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            long y = sample[0].GetInt64(), x = sample[1].GetInt64(), expected = sample[2].GetInt64();
            if (y is < short.MinValue or > short.MaxValue || x is < short.MinValue or > short.MaxValue) continue; // Source words are 16-bit.
            locals.Write(0x402, y); locals.Write(0x404, x); angle(world);
            if (locals.Read(0x400, true) != expected) throw new Exception($"Opcode CA differs from retail ratan2 for y={y} x={x}: {locals.Read(0x400, true)} != {expected}.");
            cases++;
        }
        for (int warm = 0; warm < 64; warm++) { locals.Write(0x402, warm); locals.Write(0x404, 63 - warm); angle(world); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int y = -128; y < 128; y++) for (int x = -128; x < 128; x++) { locals.Write(0x402, y); locals.Write(0x404, x); angle(world); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (bytes != 0) throw new Exception("Opcode CA's compiled angle allocates.");
        Console.WriteLine($"XENO_TYPED_ANGLE_PASS retail_cases={cases} runtime_bytes={bytes} owned_octant=1 field_locals=1");
    }
}
