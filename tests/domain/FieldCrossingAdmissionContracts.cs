// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

internal static class FieldCrossingAdmissionContracts
{
    public static void Run(string? image)
    {
        var mesh = Mesh(); var surface = new FieldWalkSurface(mesh, static (_, _) => throw new Exception("Crossing queried a direction table."));
        Func<Fixed3, int> heading = step => step.X == step.Z ? 0xe00 : throw new Exception("Synthetic direction is not the declared diagonal.");
        var body = Body(0, 25, 0, 25); var uphill = new Fixed3(50 << 16, 0, 50 << 16);
        Check(-1, body, uphill, true, false, "grounded uphill steep entry");
        // A steep face below the feet is admitted: the crossing refuses only a steep target whose surface is above
        // the feet (8007bef4), so the body steps down onto a slope and slides (80082620).
        Check(0, Body(0, 25, -40, 25), uphill, true, false, "grounded downhill steep entry");
        Check(0, body, uphill, false, false, "airborne crossing primitive");
        body.Flags4 = 8; Check(0, body, uphill, true, false, "free-layer material mask"); body.Flags4 = 0;
        Check(0, body, uphill, true, true, "suspended material mask");
        var steep = Body(1, 75, mesh.Layers[0].Height(1, 75, 75), 75);
        Check(0, steep, new(15 << 16, 0, 15 << 16), true, false, "already-steep start bypass");
        mesh.Materials[1] = 0x80;
        Check(-1, body, uphill, true, false, "movement class");
        body.Flags0 = 0; Check(0, body, uphill, true, false, "other movement class"); body.Flags0 = 0x400;
        mesh.Materials[1] = 0x10;
        Check(-1, body, uphill, false, false, "airborne jump class");
        Check(0, body, uphill, true, false, "ground crossing excludes jump-class mask");
        Console.WriteLine("FIELD_CROSSING_SYNTHETIC_PASS cases=10 raw_and_probes class free suspended airborne already_steep body_immutable step_immutable");

        if (image == null) return;
        using var disc = XenoDisc.OpenImage(image); mesh = new FieldWalkmesh(FieldArchive.Load(disc, 93).Walkmesh);
        var arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
        heading = step => -(short)arctangent.Atan2(step.Z, step.X) & 0xfff;
        surface = new FieldWalkSurface(mesh, static (_, _) => throw new Exception("Crossing queried a direction table."));
        Check(-1, Body(57, -500, -193, 925), new(5 << 16, 0, -24 << 16), true, false, "original93 first landing shortcut");
        Check(-1, Body(59, -566, mesh.Layers[0].Height(59, -566, 901), 901), new(40 << 16, 0, -18 << 16), true, false, "original93 sub-ten centroid shortcut");
        Check(-1, Body(61, -538, -217, 891), new(43 << 16, 0, 10 << 16), true, false, "actual C92 waiting pose");
        Check(0, Body(59, -566, mesh.Layers[0].Height(59, -566, 901), 901), new(-30 << 16, 0, 13 << 16), true, false, "original93 next stair tread");
        Check(0, Body(67, -645, -281, 840), new(27 << 16, 0, -30 << 16), true, false, "original93 probe-only wall", probeExpected: -1);
        Check(-1, Body(67, -628, -277, 824), new(10 << 16, 0, -14 << 16), true, false, "actual C93 feet differ from centroid");
        Console.WriteLine("FIELD_CROSSING_NATIVE_PASS cases=6 field=93 probe_only_wall actual_feet legal_stair body_immutable=1");

        void Check(int expected, FieldWalkSurface.Body input, Fixed3 step, bool ground, bool suspended, string name, int? probeExpected = null)
        {
            var before = (input.Flags0, input.Flags4, input.Layer, input.Position, input.Velocity, input.WalkHeight, input.Elevation, input.Material);
            var triangles = (short[])input.Triangles.Clone(); var originalStep = step;
            int result = surface.CheckCrossing(input, step, ground, suspended);
            if (result != expected) throw new Exception($"{name}: crossing {result}, expected {expected}.");
            int probes = surface.CheckStep(input, step, heading(step), ground, suspended);
            if (probes != (probeExpected ?? expected)) throw new Exception($"{name}: probe admission {probes}, expected {probeExpected ?? expected}.");
            if (step != originalStep || before != (input.Flags0, input.Flags4, input.Layer, input.Position, input.Velocity, input.WalkHeight, input.Elevation, input.Material)
                || !triangles.AsSpan().SequenceEqual(input.Triangles)) throw new Exception(name + ": admission mutated its input.");
        }
    }

    private static FieldWalkSurface.Body Body(short triangle, int x, int y, int z)
    {
        var body = new FieldWalkSurface.Body { Flags0 = 0x400, Position = new(x << 16, y << 16, z << 16), Velocity = new(123, 456, 789), WalkHeight = -123, Elevation = 17, Material = 42 };
        body.Triangles[0] = triangle; return body;
    }

    private static FieldWalkmesh Mesh()
    {
        byte[] data = new byte[108];
        void I(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        void S(int at, short value) => BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(at), value);
        I(0, 2); I(4, 28); I(20, 100); I(24, 40); I(28, 68); I(32, 68); I(36, 68);
        short[][] triangles = [[0, 1, 2, -1, 1, -1], [2, 1, 3, 0, -1, -1]];
        for (int t = 0; t < 2; t++) { for (int word = 0; word < 6; word++) S(40 + t * 14 + word * 2, triangles[t][word]); data[40 + t * 14 + 12] = (byte)t; }
        short[][] vertices = [[0, 0, 0], [0, 0, 100], [100, 0, 0], [100, -40, 100]];
        for (int v = 0; v < 4; v++) for (int axis = 0; axis < 3; axis++) S(68 + v * 8 + axis * 2, vertices[v][axis]);
        I(104, 0x400000); return new(data);
    }
}
