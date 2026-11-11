using System;
using System.Linq;

namespace Xeno.Tests.BattleFx;

internal static class Program
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string self = "") => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(self)!, "..", ".."));

    public static int Main(string[] args)
    {
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        string[] discs = [Option("--disc1", "/home/virant/dev/wol/xeno/disc1.bin"), Option("--disc2", "/home/virant/dev/wol/xeno/disc2.bin")];
        string mode = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "unit";
        return mode switch
        {
            "unit" => UnitTests.Run(Root()),
            "dis" => Dis.Run(discs[0], args[1], args[2], int.Parse(args[3])),
            "motion" => MotionCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battlefx-work/motion_cases.json"), discs[0]),
            "cases" => RetailCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/battlefx-work/effect_cases.json")),
            "ground" => GroundProbe.Run(discs[0], args[1], int.Parse(args[2]), int.Parse(args[3])),
            "find" => Dis.Find(discs[0], args[1]),
            "records" => Dis.Records(discs[0], args[1], args[2], int.Parse(args[3])),
            "uses" => BattleUses.Run(discs[0], args[1], args[2]),
            "sets" => EnemySets.Run(discs),
            "fieldsprites" => FieldSpriteScan.Run(discs),
            "animstart" => AnimationStartCases.Run(Option("--cases", "/home/virant/dev/wol/xeno-agents/spritevm-work/animstart.json")),
            "pictures" => AbilityPictures.Run(discs),
            "models" => AbilityPictures.Models(discs),
            // `file D N OUT`: writes engine directory D file N of disc 1 (e.g. the battle modules: 14 N) for disassembly.
            "file" => WriteFile(discs[0], int.Parse(args[1]), int.Parse(args[2]), args[3]),
            "scan" => Scanner.Run(discs, Option("--report", "/home/virant/dev/wol/xeno-agents/OPCODES_BATTLE.md")),
            _ => Fail(mode),
        };
    }

    private static int WriteFile(string image, int directory, int number, string path)
    {
        using var disc = Xeno.Disc.XenoDisc.OpenImage(image);
        var data = disc.DirectoryFile(directory, number); System.IO.File.WriteAllBytes(path, data);
        Console.WriteLine($"directory {directory} file {number}: {data.Length} bytes -> {path}");
        return 0;
    }

    private static int Fail(string mode) { Console.Error.WriteLine($"Unknown mode {mode}."); return 2; }
}
