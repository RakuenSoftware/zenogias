// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

internal static class Program
{
    /// <summary>The repository root (this file lives in tests/fieldvm).</summary>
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
            case "archives": return ArchiveChecks.Run(new[] { disc1, disc2 });
            case "trigger-reach": return TriggerReachCases.Run(disc1);
            case "walkmesh": return WalkmeshDump.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--field", "0")), Option("--out", "walkmesh.json"));
            case "dump": return Dump.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--field", "0")), Convert.ToInt32(Option("--pc", "0"), 16), int.Parse(Option("--count", "40")));
            case "cases":
                using (var disc = Xeno.Disc.XenoDisc.OpenImage(disc1)) RetailCases.Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable());
                return RetailCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/fieldvm-work/retail_cases.json"), disc1);
            case "particles": return ParticleCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/fieldframe5-work/particles.json"), disc1);
            case "camera-frame": return CameraRegisters.RunFrames(Option("--cases", "/home/virant/dev/wol/xeno-agents/fieldcamera-work/camera_frame.json"));
            case "screen": return ScreenTestCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battling4-work/cases/screen.json"));
            case "entry": return EntryCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battling4-work/entry.json"));
            case "facing": return FacingCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/spritevm-work/facing.json"));
            case "projection": return ProjectionCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/dialogue2-work/projection.json"), disc1);
            case "windows": return WindowCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/dialogue2-work/windows.json"));
            case "encounters": return EncounterCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/actors2-work/encounters.json"), disc1);
            case "window-draw": return WindowDrawCases.Run(disc1, Option("--scenarios", "/home/virant/dev/wol/xeno-agents/dialogue3-work/scenarios.json"), Option("--cases", "/home/virant/dev/wol/xeno-agents/dialogue3-work/window_draw.json"));
            case "text": return TextCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/dialogue2-work/text.json"));
            case "actors": return ActorCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/worldmapdisc-work/fvm/actors.json"), disc1);
            case "mover": return MoverCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/mover1-work/mover.json"), disc1);
            case "record-frame": return RecordFrameCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/opcodes3-work/record.json"));
            case "exits": return ExitCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/opcodes2-work/exits.json"));
            case "party": return PartyCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/actors5-work/party.json"), disc1);
            case "vram": return VramRun.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--field", "378")), int.Parse(Option("--frames", "120")));
            case "lighting": return LightingCheck.Run(disc1);
            case "sprite-parity": return SpriteParity.Run(Option("--disc", "1") == "2" ? disc2 : disc1, Option("--field", "70"));
            case "run": return DryRun.Run(Option("--disc", "1") == "2" ? disc2 : disc1, int.Parse(Option("--field", "4")), int.Parse(Option("--frames", "300")), Convert.ToInt32(Option("--pad", "0"), 16), int.Parse(Option("--entry", "0")));
            case "menu-sites": return MenuSites.Run(disc1, Convert.ToInt32(Option("--opcode", "159"), 16));
            case "variable-sites": return VariableSites.Run(new[] { disc1, disc2 }, Convert.ToInt32(Option("--variable", "16"), 16));
            case "worldmap-entries": return WorldMapEntries.Run(Option("--disc", "1") == "2" ? disc2 : disc1, Option("--out", "/home/virant/dev/wol/xeno-agents/worldmap4-work/entries.json"));
            case "scan": return OpcodeScanner.Run(new[] { disc1, disc2 }, Option("--report", "/home/virant/dev/wol/xeno-agents/OPCODES_FIELD.md"), FieldInterpreter.ImplementedSet());
            default: Console.Error.WriteLine($"Unknown mode {mode}."); return 2;
        }
    }
}
