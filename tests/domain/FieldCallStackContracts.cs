// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

internal static class FieldCallStackContracts
{
    private static int checks;
    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception("Field call stack: " + message);
    }

    private static FieldInterpreter Vm(byte[] code, params ushort[] mains)
    {
        var file = new byte[0x84 + mains.Length * 64 + code.Length];
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x80), mains.Length);
        for (int i = 0; i < mains.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(0x84 + i * 64 + 2), mains[i]);
        code.CopyTo(file, 0x84 + mains.Length * 64);
        return new(new FieldScript(file), new(new ScriptVariables(), new ScriptVariables()), new UnboundFieldHost());
    }

    public static void Run()
    {
        checks = 0;
        foreach (byte opcode in new byte[] { 5, 6 })
        {
            // A non-returning callee ends its slot; fresh MAIN runs keep the native entity-owned stack.
            var vm = Vm([opcode, 8, 0, 0, 0, 0, 0, 0, 0, 0x36, 0, 4, 0], 0, 9);
            for (int frame = 1; frame <= 9; frame++)
            {
                vm.Variables.Write(0x400, 0);
                vm.Frame();
                var actor = vm.Entities[0];
                Check(actor.Depth == Math.Min(frame, 4), "native four-deep lifetime changed");
                Check(actor.Current.Pc == (frame <= 4 ? 8 : 0) && actor.Current.Priority == (frame <= 4 ? 15 : 7), "overflow changed its running slot");
                Check(vm.Get(0x400) == 1 && vm.Entities[1].Current.IsFree, "overflow blocked another actor");
                Check(actor.Stack.All(pc => pc == (opcode == 5 ? 3 : 5) || pc == 0), "return addresses changed");
            }
            Check(vm.CallStackOverflows == 5 && vm.LastCallStackOverflow == (0, 0), "overflow diagnostic lost its owner");
        }
        Console.WriteLine($"FIELD_CALL_STACK_PASS checks={checks} opcodes=05,06 frames=18 other_actor_progress=18");
    }

    public static void Native(string directory, string image)
    {
        checks = 0;
        using var primitives = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "native-primitives.json")));
        int cases = 0;
        foreach (var row in primitives.RootElement.GetProperty("cases").EnumerateArray())
        {
            var code = new byte[0x205]; int opcode = row.GetProperty("opcode").GetInt32();
            new byte[] { (byte)opcode, 0x34, 0x12, 0xaa, 0xbb }.CopyTo(code, 0x200);
            var vm = Vm(code, 0); vm.Select(0);
            var actor = vm.Entity; actor.Pc = 0x200; actor.CurrentSlot = 2;
            actor.Flags12C = row.GetProperty("flagsBefore").GetUInt32();
            new ushort[] { 0x1100, 0x2200, 0x3300, 0x4400 }.CopyTo(actor.Stack, 0);
            actor.Current.Flags = 0x081c0001; actor.Current.Script = 9;
            vm.SlotEnded = false; vm.Yielded = false; vm.Step();
            Check(actor.Flags12C == row.GetProperty("flagsAfter").GetUInt32() && actor.Pc == row.GetProperty("pc").GetInt32(), "original call words differ");
            Check(actor.Stack.Select(static x => (int)x).SequenceEqual(row.GetProperty("stack").EnumerateArray().Select(static x => x.GetInt32())), "original stack differs");
            Check(actor.Current.Flags == row.GetProperty("slotFlags").GetUInt32() && actor.Current.Script == row.GetProperty("slotScript").GetInt32(), "original slot differs");
            Check(vm.Yielded == (row.GetProperty("yield").GetInt32() != 0) && vm.SlotEnded == (row.GetProperty("ended").GetInt32() != 0), "original yield/end differs");
            cases++;
        }
        Check(cases == 20, "native primitive coverage is incomplete");

        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "original100-scheduler.json")));
        using var disc = XenoDisc.OpenImage(image);
        var script = FieldArchive.Load(disc, 100).Script;
        Check(Convert.ToHexStringLower(SHA256.HashData(script)) == expected.RootElement.GetProperty("scriptSha256").GetString(), "original field100 script differs");
        var flags = new ushort[19]; flags[17] = flags[18] = 0xf00;
        var actual = new FieldInterpreter(new FieldScript(script), new(new ScriptVariables(), new ScriptVariables()), new UnboundFieldHost(), flags);
        foreach (int actor in new[] { 17, 18 })
        {
            actual.CreateEntity(actor); actual.Select(actor); actual.JumpTo(actual.Script.Entry(actor, 0)); actual.Run(FieldInterpreter.Unlimited);
        }
        int frames = 0;
        foreach (var row in expected.RootElement.GetProperty("frames").EnumerateArray())
        {
            long before = actual.Executed;
            actual.Frame(); var actor = actual.Entities[17]; var observer = actual.Entities[18];
            Check(actor.Depth == row.GetProperty("depth").GetInt32() && actor.Pc == row.GetProperty("pc").GetInt32(), "original100 actor17 PC/depth differs");
            Check(actor.Current.Pc == row.GetProperty("slotPc").GetInt32() && actor.Current.Priority == row.GetProperty("slotPriority").GetInt32(), "original100 running slot differs");
            Check(actual.Get(0x402) == row.GetProperty("local0402").GetInt32(), "original100 field local changed");
            Check(observer.Current.IsFree && observer.Current.Pc == actual.Script.Entry(18, 1), "original100 observer stopped progressing");
            Check(actual.Executed - before == row.GetProperty("frameInstructions").GetInt32(), "original100 dispatch count differs");
            frames++;
        }
        Check(frames >= 60 && actual.CallStackOverflows == frames - 4, "original100 lifetime coverage differs");
        Console.WriteLine($"FIELD_CALL_STACK_NATIVE_PASS checks={checks} primitives={cases} original100_frames={frames} parked_pc=022a depth=4 other_actor_progress={frames}");
    }
}
