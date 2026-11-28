// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;

namespace Xeno.Tests.GearVm;

/// <summary>Gear action interpreter checks: `cases FILE` (retail cases, retail/retail_gear_cases.py), `arch ROOT`
/// (architecture rules over the interpreter sources), `scan` (coverage section of OPCODES_BATTLE.md).</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0) { Console.WriteLine("usage: cases FILE | arch [ROOT] | scan [--report FILE]"); return 2; }
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        return args[0] switch
        {
            "dryrun" => DryRun.Run(["/home/virant/dev/wol/xeno/disc1.bin", "/home/virant/dev/wol/xeno/disc2.bin"], args.Length > 1 ? int.Parse(args[1]) : 300),
            "rig" => DryRun.Rig("/home/virant/dev/wol/xeno/disc1.bin", int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? int.Parse(args[3]) : 120),
            "programs" => ProgramTables.Run(args.Length > 1 ? args[1] : "/home/virant/dev/wol/xeno/disc1.bin"),
            "abilities" => AbilityScan.Run(args.Length > 1 ? args[1] : "/home/virant/dev/wol/xeno/disc1.bin"),
            "disasm" => Disassembly.Run("/home/virant/dev/wol/xeno/disc1.bin", args[1], int.Parse(args[2]), args.Length > 3 ? int.Parse(args[3]) : -1),
            "cases" => GearCases.Run(args[1]),
            "decoder" => DecoderCases.Run(args.Length > 1 ? args[1] : null),
            "arena" => ArenaRun.Run(args[1], int.Parse(args[2]), int.Parse(args[3])),
            "updates" => UpdateCases.Run(args[1]),
            "records" => RecordCases.Run(args[1]),
            "builders" => BuilderCases.Run(args[1]),
            "heap" => HeapCases.Run(args[1]),
            "setupheap" => SetupHeapCases.Run(args[1], int.Parse(args[2]), int.Parse(args[3])),
            "packets" => PacketCases.Run(args[1..]),
            "lights" => LightCases.Run(args[1..]),
            "abilitykinds" => LightCases.Kinds(args.Length > 1 ? args[1] : "/home/virant/dev/wol/xeno/disc1.bin"),
            "arch" => Xeno.Tests.BattleVm.ArchitectureRules.Run(args.Length > 1 ? args[1] : root),
            "scan" => GearScan.Run(args.Length > 2 && args[1] == "--report" ? args[2] : "/home/virant/dev/wol/xeno-agents/OPCODES_BATTLE.md"),
            _ => 2,
        };
    }
}
