using System;
using System.Collections.Generic;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>run --field=N [--frames=K]: field start and K frames on a host with no engine; reports where it stops.</summary>
internal static class DryRun
{
    public static int Run(string image, int field, int frames)
    {
        using var disc = XenoDisc.OpenImage(image);
        var archive = new FieldArchive(disc.Field(field));
        var script = new FieldScript(archive.Script);
        // New Game's party characters (kernel directory 16 file 1, +0x1d34) and the field overlay's tables.
        var state = disc.DirectoryFile(16, 1); var overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile));
        var host = new UnboundFieldHost(0xff, 0xff, 0xff) { Overlay = address => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(overlay.AsSpan((int)((uint)address - FieldVram.OverlayBase))), DialogueBlock = archive.Dialogue };
        for (int slot = 0; slot < 3; slot++) host.Characters[slot] = state[0x1d34 + slot];
        var vm = new FieldInterpreter(script, new FieldVariableBank(new ScriptVariables(0, 0x400), new ScriptVariables(0x400, 0x400)), host);
        var missing = new System.Collections.Generic.SortedDictionary<string, int>();
        if (Environment.GetEnvironmentVariable("FIELDVM_SKIP") == "1")
            foreach (var info in FieldOpcodes.All)
                if (!vm.IsImplemented(info.Code) && info.Flow is OpcodeFlow.Next)
                {
                    var name = info.Name;
                    vm.Register(info.Code, machine => { missing[name] = missing.GetValueOrDefault(name) + 1; machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                }
        try
        {
            vm.Start();
            Console.WriteLine($"field {field}: startup done ({vm.Executed} instructions)");
            for (int frame = 0; frame < frames; frame++) { vm.Host.Camera.Frame(vm.Host); vm.Frame(); }   // 80073230 then 800a2030, as the field loop
            Console.WriteLine($"field {field}: {frames} frames, {vm.Executed} instructions");
            for (int actor = 0; actor < vm.Entities.Length; actor++)
            {
                var entity = vm.Entities[actor];
                Console.WriteLine($"  actor {actor}: slot {entity.CurrentSlot} pc {entity.Pc:x4} op {FieldOpcodes.Bytes(vm.Code, entity.Pc, 6)}");
            }
            if (missing.Count > 0) Console.WriteLine("skipped (analysis only): " + string.Join(" ", System.Linq.Enumerable.Select(missing, kv => $"{kv.Key}x{kv.Value}")));
            return 0;
        }
        catch (FieldScriptException error)
        {
            Console.WriteLine($"field {field}: stopped after {vm.Executed} instructions: {error.Message}");
            if (missing.Count > 0) Console.WriteLine("skipped (analysis only): " + string.Join(" ", System.Linq.Enumerable.Select(missing, kv => $"{kv.Key}x{kv.Value}")));
            return 1;
        }
    }
}
