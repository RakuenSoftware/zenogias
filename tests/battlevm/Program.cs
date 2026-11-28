// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;

namespace Xeno.Tests.BattleVm;

internal static class Program
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string self = "") => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(self)!, "..", ".."));

    public static int Main(string[] args)
    {
        string disc1 = "/home/virant/dev/wol/xeno/disc1.bin", disc2 = "/home/virant/dev/wol/xeno/disc2.bin";
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        disc1 = Option("--disc1", disc1); disc2 = Option("--disc2", disc2);
        string mode = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "unit";
        switch (mode)
        {
            case "unit": return Math.Max(ArchitectureRules.Run(Root()), UnitTests.Run());
            case "architecture": return ArchitectureRules.Run(Option("--root", Root()));
            case "scan": return Scanner.Run(new[] { disc1, disc2 }, Option("--report", "/home/virant/dev/wol/xeno-agents/OPCODES_BATTLE.md"));
            case "aicases": return AiRetailCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battlevm-work/ai_cases.json"));
            case "airun": return AiDryRun.Run(new[] { disc1, disc2 }, int.Parse(Option("--seeds", "4")));
            case "eventrun": return EventDryRun.Run(new[] { disc1, disc2 }, int.Parse(Option("--frames", "20000")));
            case "eventbattles": return EventBattles.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--frames", "20000")));
            case "destinations": return FieldDestinations.Run(new[] { disc1, disc2 }, int.Parse(Option("--field", "489")));
            case "contexts": return ContextScanner.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--type", "5")));
            case "turnorder": return TurnOrderCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/turnorder-work/turn_order.json"));
            case "framepacing": return FramePacingCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battlepace1-work/frame_pacing.json"));
            case "eventdis": return EventDisassembly.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--event", "0")));
            case "eventcases": return EventRetailCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battlevm-work/event_cases.json"));
            default: Console.Error.WriteLine($"Unknown mode {mode}."); return 2;
        }
    }
}
