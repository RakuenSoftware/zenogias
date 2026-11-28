// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

internal static class FieldTriggerNavigationContracts
{
    public static void Run(string? image)
    {
        byte[] quad = Quad(0, 0, 100, 100, 0);
        var flat = Layer(10, 10, 10, 10);
        var camera = Layer(50, 50, 50, 50);
        var centered = RouteFieldTrigger.Candidates([flat, camera], quad, 0, 96, RouteFieldTrigger.HeightMode.Height);
        Check(centered.Count == 2 && centered.Values.All(g => g.X == 50 && g.Z == 50 && g.Height), "valid center changed or camera layer was included");
        var slope = Layer(-50, -50, 50, 50);
        var clipped = RouteFieldTrigger.Candidates([slope, camera], quad, 0, 20, RouteFieldTrigger.HeightMode.Height);
        Check(clipped.Count > 0 && clipped.Values.All(g => g.X > 50 && g.X < 70), "strict sloping height strip was missed");
        foreach (var pair in clipped)
        {
            var goal = pair.Value; int y = slope.Height(pair.Key, goal.X, goal.Z);
            Predicate(quad, 0, goal.X, y, goal.Z, 20, true);
            Predicate(quad, 0, goal.X, 0, goal.Z, 20, true);
            Predicate(quad, 0, goal.X, 20, goal.Z, 20, true);
        }
        Check(RouteFieldTrigger.Candidates([Layer(-10, -10, -10, -10), camera], quad, 0, 96, RouteFieldTrigger.HeightMode.Height).Count == 0, "floor above strict height band accepted");
        Check(RouteFieldTrigger.Candidates([flat, camera], Quad(200, 200, 300, 300, 0), 0, 96, RouteFieldTrigger.HeightMode.Height).Count == 0, "quad with no floor received a goal");
        var mixed = RouteFieldTrigger.Candidates([Layer(-10, -10, -10, -10), flat, camera], quad, 0, 96, RouteFieldTrigger.HeightMode.Mixed);
        Check(mixed.Count > 0 && mixed.All(g => g.Key >> 16 == 1 && g.Value.Height), "mixed uses preferred a planar floor over available height-qualified goals");
        var costs = new Dictionary<int, double> { [1] = 30 };
        Check(RouteFieldTrigger.ReachableFallback(centered, costs) == 1, "unreachable candidate was selected");
        costs.Clear(); Check(RouteFieldTrigger.ReachableFallback(centered, costs) == -1, "disconnected goals reported reachable");
        foreach (int op in new[] { 0xc9, 0xcb, 0x0a, 0xcc })
        {
            var script = Script(op);
            Check(RouteFieldTrigger.Mode(script, 0) == (op is 0xcb or 0xcc ? RouteFieldTrigger.HeightMode.Height : RouteFieldTrigger.HeightMode.Planar), "opcode height mode changed");
            Predicate(quad, 0, 50, -10, 50, 96, op is 0xcb or 0xcc);
        }
        Check(RouteFieldTrigger.Mode(Script(0), 0) == RouteFieldTrigger.HeightMode.Unknown, "unknown height mode hidden");
        Console.WriteLine("FIELD_TRIGGER_SYNTHETIC_PASS center_preserved camera_excluded sloped_height strict_boundaries disconnected no_floor unknown_mode");

        if (image == null) return;
        using var disc = XenoDisc.OpenImage(image);
        foreach (var (field, index, height) in new[] { (57, 0, 96), (57, 1, 96), (60, 0, 96), (59, 1, 96) })
        {
            var archive = FieldArchive.Load(disc, field); var mesh = new FieldWalkmesh(archive.Walkmesh);
            var mode = RouteFieldTrigger.Mode(new FieldScript(archive.Script), index);
            Check(mode == (field == 59 ? RouteFieldTrigger.HeightMode.Planar : RouteFieldTrigger.HeightMode.Height), $"native {field}q{index} height mode was not established");
            var goals = RouteFieldTrigger.Candidates(mesh.Layers, archive.Triggers, index, height, mode);
            foreach (var pair in goals)
            {
                var goal = pair.Value; int y = mesh.Layers[pair.Key >> 16].Height(pair.Key & 0xffff, goal.X, goal.Z);
                Predicate(archive.Triggers, index, goal.X, y, goal.Z, height, goal.Height);
                Check(RouteFieldTrigger.Contains(archive.Triggers, index, goal.X, y, goal.Z, height, goal.Height), $"native {field}q{index} invalid selected interior");
            }
            if (field == 60)
            {
                Check(!RouteFieldTrigger.Contains(archive.Triggers, index, 1189, -218, 81, height, true), "outside C53 tail consumed by an arrival radius");
                Check(RouteFieldTrigger.Contains(archive.Triggers, index, 1181, -264, 88, height, true), "native field60 corridor endpoint rejected");
                Predicate(archive.Triggers, index, 1189, -218, 81, height, true);
                Predicate(archive.Triggers, index, 1181, -264, 88, height, true);
            }
            if (field == 57 && index == 0)
            {
                var center = RouteFieldTrigger.Center(archive.Triggers, index);
                Check(mesh.Layers[0].Surface(center.X, center.Z, out _) < 0 && goals.Count > 0, "native57 center failure was not recovered");
            }
            if (field == 57 && index == 1 || field == 59)
            {
                var center = RouteFieldTrigger.Center(archive.Triggers, index);
                Check(goals.Values.Any(g => g.X == center.X && g.Z == center.Z), "valid native center not preserved");
            }
            Console.WriteLine($"FIELD_TRIGGER_NATIVE_PASS field={field} quad={index} mode={mode} grounded_interiors={goals.Count} goals={string.Join(';', goals.Select(g => $"{g.Key >> 16}:{g.Key & 0xffff}@{g.Value.X},{g.Value.Z}"))}");
        }
    }

    // Execute the same C9/CB handler the actual field uses, with the original retail quad data in the native fixtures.
    private static void Predicate(byte[] block, int quad, int x, int y, int z, int height, bool withHeight)
    {
        var host = new UnboundFieldHost { ControlledActor = 0, TriggerBlock = block };
        host.Positions[0] = new Fixed3(x << 16, y << 16, z << 16); host.Actor(0).Height = (ushort)height;
        var script = Script(withHeight ? 0xcb : 0xc9, quad);
        var vm = new FieldInterpreter(script, new FieldVariableBank(new ScriptVariables(), new ScriptVariables()), host);
        vm.Select(0); vm.Entity.Pc = 1; vm.Step();
        bool actual = vm.Entity.Pc == 5;
        Check(actual == RouteFieldTrigger.Contains(block, quad, x, y, z, height, withHeight), "driver predicate disagrees with original VM handler");
    }

    private static FieldScript Script(int opcode, int quad = 0)
    {
        var file = new byte[0x84 + 64 + 8]; BitConverter.GetBytes(1).CopyTo(file, 0x80);
        BitConverter.GetBytes((ushort)1).CopyTo(file, 0x84);
        file[0xc5] = (byte)opcode; file[0xc6] = (byte)quad; file[0xc7] = 7;
        return new FieldScript(file);
    }

    private static byte[] Quad(short x0, short z0, short x1, short z1, short y)
    {
        var block = new byte[24]; int at = 0;
        foreach (var p in new[] { (x0, z0), (x1, z0), (x1, z1), (x0, z1) })
            foreach (short v in new[] { p.Item1, y, p.Item2 }) { BitConverter.GetBytes(v).CopyTo(block, at); at += 2; }
        return block;
    }

    private static WalkmeshLayer Layer(short y00, short y01, short y11, short y10) => new()
    {
        Vertices = [0, y00, 0, 0, y01, 100, 100, y11, 100, 100, y10, 0],
        Triangles = [new(0, 1, 2, -1, -1, 1, 0, 0, 0), new(0, 2, 3, 0, -1, -1, 0, 0, 0)]
    };
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
