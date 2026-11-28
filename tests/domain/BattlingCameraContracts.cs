// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Replays owned-retail fight camera cases (800796b8) through BattlingCamera.</summary>
public static class BattlingCameraContracts
{
    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file));
        var root = fixture.RootElement;
        var cells = new uint[BattlingTerrain.CellCount]; int index = 0;
        foreach (var cell in root.GetProperty("terrain").EnumerateArray()) cells[index++] = cell.GetUInt32();
        var octant = new short[BattlingArctangent.OctantEntries]; index = 0;
        foreach (var entry in root.GetProperty("octant").EnumerateArray()) octant[index++] = entry.GetInt16();
        var terrain = new BattlingTerrain(cells); var arctangent = new BattlingArctangent(octant);
        var camera = new BattlingCamera(); int cases = 0, limited = 0, mirrored = 0;
        long bytes = 0;
        foreach (var sample in root.GetProperty("cases").EnumerateArray())
        {
            BattlingVector first = Vector(sample[0]), second = Vector(sample[1]);
            camera.Eye = Vector(sample[2]); camera.Divisor = sample[3].GetByte(); camera.Side = 0; camera.Mirrored = false;
            camera.Update(in first, in second, terrain, arctangent, sample[4].GetInt32());
            BattlingVector eye = Vector(sample[5]), reference = Vector(sample[6]);
            if (camera.Eye.X != eye.X || camera.Eye.Y != eye.Y || camera.Eye.Z != eye.Z) throw new Exception($"The camera eye differs from retail 800796b8 in case {cases}: {camera.Eye.X},{camera.Eye.Y},{camera.Eye.Z} != {eye.X},{eye.Y},{eye.Z}.");
            if (camera.Reference.X != reference.X || camera.Reference.Y != reference.Y || camera.Reference.Z != reference.Z) throw new Exception($"The camera reference differs from retail in case {cases}.");
            if (camera.Bearing != sample[7].GetInt32() || camera.DistanceXZ != sample[8].GetInt32()) throw new Exception($"The camera's bearing or distance differs from retail in case {cases}.");
            if (camera.Side != sample[9].GetInt32() || camera.Mirrored != (sample[10].GetInt32() != 0) || camera.Divisor != sample[11].GetByte()) throw new Exception($"The camera side or divisor differs from retail in case {cases}.");
            if (sample[12].GetInt32() != 0) limited++;
            if (camera.Mirrored) mirrored++;
            cases++;
        }
        // Allocation is measured on a second pass, after tiered compilation has settled.
        bytes = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int repeat = 0; repeat < 4096; repeat++)
            {
                var first = new BattlingVector(0x3e80 + repeat, 0, 0x3f80); var second = new BattlingVector(0x4080, -repeat, 0x3f80 + repeat);
                camera.Update(in first, in second, terrain, arctangent, 0);
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        if (bytes != 0) throw new Exception("The fight camera allocates: " + bytes);
        Console.WriteLine($"XENO_TYPED_BATTLING_CAMERA_PASS cases={cases} wall_limited={limited} mirrored={mirrored} runtime_bytes={bytes}");
    }

    static BattlingVector Vector(JsonElement value) => new(value[0].GetInt32(), value[1].GetInt32(), value[2].GetInt32());
}
