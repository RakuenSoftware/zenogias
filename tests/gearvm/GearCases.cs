// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>`cases FILE`: each retail case (retail/retail_gear_cases.py: one instruction of 800ab0d4 in the MIPS sandbox)
/// run through the C# Gear interpreter's handler on the same controller and skeleton records; the records (pointer
/// fields excluded), the cursor, the exit, the resume cursors and the frame words must match.</summary>
internal static class GearCases
{
    private static readonly int[] ControllerPointers = [0x4, 0x8, 0xc, 0x10, 0x18, 0x4c, 0x50, 0x54, 0xa0, 0xb4];
    private static readonly int[] RecordPointers = [0x0, 0x70, 0x74, 0x78];


    internal static readonly Lazy<Xeno.Battling.BattlingArctangent> Arctangent = new(() =>
    {
        using var disc = Xeno.Disc.XenoDisc.OpenImage(Environment.GetEnvironmentVariable("XENO_DISC1") ?? "/home/virant/dev/wol/xeno/disc1.bin");
        return Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
    });

    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, refused = 0; var perOp = new SortedDictionary<int, (int Pass, int Fail, int Refused)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            int op = item.GetProperty("op").GetInt32(); total++;
            if (item.GetProperty("error").ValueKind != JsonValueKind.Null || item.GetProperty("exit").ValueKind == JsonValueKind.Null) { refused++; Count(perOp, op, 2); continue; }
            int count = item.GetProperty("count").GetInt32();
            var skeleton = new GearSkeleton(count);
            Convert.FromHexString(item.GetProperty("skel").GetString()!).CopyTo(skeleton.Records, 0);
            var program = Convert.FromHexString(item.GetProperty("prog").GetString()!);
            var controller = new GearController { Skeleton = skeleton, Name = "case", Program = program };
            Convert.FromHexString(item.GetProperty("ctrl").GetString()!).CopyTo(controller.Record, 0);
            var resumes = item.GetProperty("resumes");
            int Resume(string key) => resumes.TryGetProperty(key, out var v) ? v.GetInt32() : -1;
            controller.ConditionResume = Resume("4c"); controller.TimerResume = Resume("50"); controller.LandingResume = Resume("54"); controller.CallReturn = Resume("a0");
            var frameIn = item.GetProperty("frame");
            var frame = new GearRunFrame
            {
                Flags = unchecked((int)frameIn.GetProperty("138").GetUInt32()), Step = (int)frameIn.GetProperty("140").GetUInt32(), Running = true,
                Program = program, Start = item.GetProperty("at").GetInt32(), Cursor = item.GetProperty("at").GetInt32() + 2,
                Opcode = program[item.GetProperty("at").GetInt32()], Argument = program[item.GetProperty("at").GetInt32() + 1],
            };
            var host = new GearCaseHost(item);
            var vm = new Xeno.Battle.GearVm(host) { Arctangent = Arctangent.Value };
            var differences = new List<string>();
            try { host.Prepare(controller, vm); vm.Step(controller, frame); }
            catch (GearProgramException error) { differences.Add("refused: " + error.Message); }
            if (differences.Count == 0)
            {
                host.Compare(controller, vm, differences);
                foreach (int pointer in ControllerPointers) for (int b = 0; b < 4; b++) controller.Record[pointer + b] = 0;
                for (int record = 0; record < count; record++) foreach (int pointer in RecordPointers) for (int b = 0; b < 4; b++) skeleton.Records[record * GearSkeleton.RecordSize + pointer + b] = 0;
                var expected = Convert.FromHexString(item.GetProperty("ctrl_after").GetString()!);
                differences.AddRange(Enumerable.Range(0, GearController.RecordSize).Where(i => expected[i] != controller.Record[i]).Select(i => $"+{i:x2} {controller.Record[i]:x2}!={expected[i]:x2}"));
                var expectedSkeleton = Convert.FromHexString(item.GetProperty("skel_after").GetString()!);
                differences.AddRange(Enumerable.Range(0, expectedSkeleton.Length).Where(i => expectedSkeleton[i] != skeleton.Records[i]).Select(i => $"r{i / GearSkeleton.RecordSize}+{i % GearSkeleton.RecordSize:x2} {skeleton.Records[i]:x2}!={expectedSkeleton[i]:x2}"));
                string exit = item.GetProperty("exit").GetString()!;
                string mine = frame.Left ? "return" : frame.Cursor == frame.Start && !frame.Running ? "wait" : "next";
                if (exit != mine) differences.Add($"exit {mine}!={exit}");
                if (exit != "return" && item.GetProperty("cursor").GetInt32() != frame.Cursor) differences.Add($"cursor {frame.Cursor:x}!={item.GetProperty("cursor").GetInt32():x}");
                var after = item.GetProperty("frame_after");
                if ((exit == "next") && (after.GetProperty("150").GetUInt32() != 0) != frame.Running) differences.Add($"running {frame.Running}");
                if (after.GetProperty("140").GetUInt32() != (uint)frame.Step) differences.Add($"step {frame.Step}!={after.GetProperty("140").GetUInt32()}");
                if ((after.GetProperty("158").GetUInt32() != 0) != frame.ActionEnded) differences.Add($"action ended {frame.ActionEnded}");
                var resumed = item.GetProperty("resumed");
                foreach (var (key, value) in new[] { ("4c", controller.ConditionResume), ("50", controller.TimerResume), ("54", controller.LandingResume), ("a0", controller.CallReturn) })
                    if (resumed.GetProperty(key).GetInt32() != value) differences.Add($"resume +{key} {value}!={resumed.GetProperty(key).GetInt32()}");
            }
            bool ok = differences.Count == 0;
            if (!ok) { failed++; if (failed <= 25) Console.WriteLine($"FAIL op {op:x2} arg {frame.Argument:x2}: {string.Join(", ", differences.Take(10))}"); }
            Count(perOp, op, ok ? 0 : 1);
        }
        int passingOps = perOp.Count(p => p.Value.Fail == 0 && p.Value.Pass > 0);
        Console.WriteLine($"GEARVM_CASES cases={total} failed={failed} refused_by_sandbox={refused} opcodes={passingOps} " + string.Join(' ', perOp.Select(p => $"{p.Key:x2}:{p.Value.Pass}/{p.Value.Pass + p.Value.Fail}")));
        return failed == 0 ? 0 : 1;
    }

    private static void Count(SortedDictionary<int, (int Pass, int Fail, int Refused)> perOp, int op, int kind)
    {
        perOp.TryGetValue(op, out var c);
        perOp[op] = kind switch { 0 => (c.Pass + 1, c.Fail, c.Refused), 1 => (c.Pass, c.Fail + 1, c.Refused), _ => (c.Pass, c.Fail, c.Refused + 1) };
    }
}
