// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Decoders.Tests;

public static partial class Program
{
    /// <summary>Field rigs: directory 4 files 0x6b8 + 2r and 0x6b9 + 2r, up to the special-animation family at 0x778.</summary>
    static int ScanRigs(XenoDisc disc)
    {
        int rigs = 0, rigFailures = 0, poses = 0, programs = 0, instructions = 0;
        var failures = new Dictionary<string, int>(); var opcodes = new SortedDictionary<int, int>();
        for (int resource = 0; resource < GearRigSource.Count; resource++)
        {
            if (disc.DirectoryFile(4, GearRigSource.AnimationFile + resource * 2).Length == 0) continue;
            rigs++;
            GearRigData rig;
            try { rig = GearRigSource.Load(disc, resource); rig.BasePose(); }
            catch (Exception error) { rigFailures++; Add(failures, "rig: " + Feature(error), $"rig-{resource}"); continue; }
            var basePose = rig.BasePose();
            for (int pose = 0; pose < rig.Poses.Length; pose++)
            {
                if (rig.Poses[pose].Length == 0) continue;
                poses++;
                try { rig.Keyframes(rig.Poses[pose], basePose, false); rig.Keyframes(rig.Poses[pose], basePose, true); rig.RootMotion(rig.Poses[pose], true); }
                catch (Exception error) { Add(failures, "pose: " + Feature(error), $"rig-{resource}/pose-{pose}"); }
            }
            for (int program = 0; program < rig.Programs.Length; program++)
            {
                if (rig.Programs[program].Length == 0) continue;
                programs++;
                try { foreach (var instruction in GearRigData.Disassemble(rig.Programs[program])) { instructions++; opcodes[instruction.Opcode] = opcodes.GetValueOrDefault(instruction.Opcode) + 1; } }
                catch (Exception error) { Add(failures, "program: " + Feature(error), $"rig-{resource}/animation-{program}"); }
            }
        }
        Console.WriteLine($"RIGS {rigs} field rigs ({rigFailures} failed), {poses} poses, {programs} programs, {instructions} instructions");
        Console.WriteLine("  mecha opcodes used: " + string.Join(" ", opcodes.Select(item => $"{item.Key:x2}:{item.Value}")));
        Report("rig failures", failures);
        return rigFailures + failures.Count;
    }

    static void DumpRig(XenoDisc disc, int resource, string output)
    {
        var rig = GearRigSource.Load(disc, resource);
        var basePose = rig.BasePose();
        object Pose(RigPoseSample sample) => new { r = Rows(sample.Rotations), p = Rows(sample.Translations) };
        static int[][] Rows(int[,] values) => Enumerable.Range(0, values.GetLength(0)).Select(row => new[] { values[row, 0], values[row, 1], values[row, 2] }).ToArray();
        var document = new
        {
            scale = rig.Scale, default_pose = rig.DefaultPose, relocate = rig.Relocated, blocks = rig.Geometry.Blocks.Count,
            nodes = rig.Bones.Select(bone => new[] { bone.Model, bone.Parent }).ToArray(),
            base_pose = Pose(basePose),
            poses = rig.Poses.Select(pose => pose.Length == 0 ? null : new { once = rig.Keyframes(pose, basePose, false).Select(Pose).ToArray(), loop = rig.Keyframes(pose, basePose, true).Select(Pose).ToArray() }).ToArray(),
            programs = rig.Programs.Select(program => program.Length == 0 ? null : GearRigData.Disassemble(program).Select(item => new { pc = item.Offset, op = item.Opcode, arg = item.Argument }).ToArray()).ToArray(),
        };
        File.WriteAllText(output, JsonSerializer.Serialize(document));
    }
}
