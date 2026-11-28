// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>The original trigger skip path must remain visible to every static field scanner.</summary>
internal static class TriggerReachCases
{
    public static int Run(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var script = new FieldScript(FieldArchive.Load(disc, 60).Script);
        var reached = Xeno.Tests.BattleVm.FieldReach.Reach(script, (message, _) => throw new InvalidOperationException(message));
        // C9 succeeds into the immediate jump at04f3, but its outside target04f6 updates the controlled actor's
        // lift. Missing that path also hides the424<-38 drowning/retry condition's actual input.
        if (!script.Code.Span.Slice(0x04ef, 4).SequenceEqual(new byte[] { 0xc9, 2, 0xf6, 4 })) throw new InvalidOperationException("The native field60 trigger fixture changed.");
        foreach (int pc in new[] { 0x04ef, 0x04f3, 0x04f6, 0x0504, 0x0513, 0x0994, 0x099d, 0x09a6 })
            if (!reached.ContainsKey(pc)) { Console.WriteLine($"TRIGGER_REACH_FAIL missing native60@{pc:x4}"); return 1; }
        foreach (var (code, flow) in new[] { (0xc9, OpcodeFlow.Branch), (0xcb, OpcodeFlow.Branch), (0x0a, OpcodeFlow.Call), (0xcc, OpcodeFlow.Call) })
        {
            var info = FieldOpcodes.All.Single(info => info.Code == code);
            if (info.Length != 4 || info.Flow != flow || info.TargetOffset != 2) throw new InvalidOperationException($"Trigger{code:x2} metadata does not describe its original target at+2 and fallthrough at+4.");
        }
        Console.WriteLine("TRIGGER_REACH_PASS native60_skip=04f6 lift_writes=0504,0513 height_skip=099d trigger_branches=2 trigger_calls=2");
        return 0;
    }
}
