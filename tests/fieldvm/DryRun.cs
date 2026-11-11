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
        var script = new FieldScript(new FieldArchive(disc.Field(field)).Script);
        var vm = new FieldInterpreter(script, new FieldVariableBank(new ScriptVariables(0, 0x400), new ScriptVariables(0x400, 0x400)), new UnboundFieldHost(0, 0xff, 0xff));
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
            for (int frame = 0; frame < frames; frame++) vm.Frame();
            Console.WriteLine($"field {field}: {frames} frames, {vm.Executed} instructions");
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
