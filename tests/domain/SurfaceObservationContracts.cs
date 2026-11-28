// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

internal static class SurfaceObservationContracts
{
    public static void Run()
    {
        byte[] file = new byte[0x84 + 64 + 1]; BitConverter.GetBytes(1).CopyTo(file, 0x80);
        var host = new UnboundFieldHost { ScratchY = 73 };
        host.Positions[0] = default;
        var vm = new FieldInterpreter(new FieldScript(file), new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
        vm.ObjectModel = _ => new FieldModelBlock
        {
            Flags = 0, Vertices = [0, 0, 0, 100, 0, 0, 0, 0, 100], Normals = [], SeparateNormals = false,
            Morphs = [], Primitives = [default(FieldPrimitive) with { Corners = 3, I0 = 0, I1 = 2, I2 = 1 }]
        };
        bool observed = vm.ModelSurface(0, 10, 10, out int height, out var normal, recordScratch: false);
        if (!observed || height != 0 || host.ScratchY != 73) throw new Exception($"Surface observation changed native scratch or geometry: hit={observed} height={height} scratch={host.ScratchY}.");
        if (vm.ModelSurface(0, 200, 200, out _, out _, recordScratch: false) || host.ScratchY != 73)
            throw new Exception("An outside observation changed native scratch.");
        bool collided = vm.ModelSurface(0, 10, 10, out int nativeHeight, out var nativeNormal);
        if (!collided || nativeHeight != height || nativeNormal != normal || host.ScratchY != 0)
            throw new Exception("The native collision no longer publishes its scratch result.");
        host.ScratchY = 73;
        if (vm.ModelSurface(0, 200, 200, out _, out _) || host.ScratchY != 0)
            throw new Exception("Native polygon evaluation must publish scratch even outside its footprint.");
        Console.WriteLine("SURFACE_OBSERVATION_PASS hit=1 miss=1 read_only=1 native_scratch_preserved=1");
    }
}
