// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>Random branch 35: native 800ac85c..800ac87c / field copy 801e4dc4..801e4de8 has two successors.</summary>
internal static class DecoderCases
{
    public static int Run(string? retail)
    {
        int checks = 0, failed = 0;
        void Check(bool condition, string note) { checks++; if (!condition) { failed++; Console.WriteLine("FAIL " + note); } }
        Check(GearProgramOpcodes.Info(0x35).Flow == GearFlow.Branch, "35 has conditional branch flow");
        // The random jump crosses a halt: following fall-through alone cannot discover the end instruction at 8.
        byte[] forward = [0x35, 0, 8, 0, 0, 0, 0xff, 0xff, 0x16, 0];
        var branch = GearProgramDecoder.Decode(forward, 0);
        Check(branch.Target == 8, "35 target is relative to the instruction start");
        Check(GearProgramDecoder.Reachable(forward).Keys.SequenceEqual(new[] { 0, 4, 8 }), "both random outcomes remain reachable across a halt");
        byte[] backward = [0x16, 0, 0xff, 0xff, 0x35, 0xff, 0xfc, 0xff, 0, 0];
        Check(GearProgramDecoder.Decode(backward, 4).Target == 0, "35 sign-extends its relative offset");
        Check(GearProgramDecoder.Reachable(backward, 4).Keys.SequenceEqual(new[] { 0, 4, 8 }), "backward random target and fall-through are followed once");
        if (retail != null)
        {
            using var cases = JsonDocument.Parse(File.ReadAllText(retail));
            int taken = 0, continued = 0;
            foreach (var item in cases.RootElement.EnumerateArray())
            {
                var program = Convert.FromHexString(item.GetProperty("prog").GetString()!);
                int at = item.GetProperty("at").GetInt32();
                if (program[at] != 0x35) continue;
                var decoded = GearProgramDecoder.Decode(program, at);
                bool jump = item.GetProperty("random").GetInt32() >= 0x4000;
                if (jump) taken++; else continued++;
                Check(item.GetProperty("cursor").GetInt32() == (jump ? decoded.Target : at + decoded.Length), "decoder successor matches the original instruction's cursor");
            }
            Check(taken > 0 && continued > 0, "original cases exercise both random outcomes");
        }
        Console.WriteLine($"GEAR_DECODER checks={checks} failed={failed}");
        return failed == 0 ? 0 : 1;
    }
}
