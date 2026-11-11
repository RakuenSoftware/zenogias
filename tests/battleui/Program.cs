using System;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.BattleUi;

/// <summary>
/// Battle presentation from the disc. cameracases --cases=FILE: replays the retail camera cases
/// (retail_camera_cases.py: 800bc404 / 800bbab8 in the MIPS sandbox) through <see cref="Xeno.Battle.BattleCamera"/>.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        string image = Option("--disc", "/home/virant/dev/wol/xeno/disc1.bin");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        switch (positional.FirstOrDefault())
        {
            case "cameracases":
            {
                using var disc = XenoDisc.OpenImage(image);
                return CameraCases.Run(Option("--cases", "../battleui-work/camera_cases.json"), disc.Executable());
            }
            case "interface":
            {
                using var disc = XenoDisc.OpenImage(image);
                string set = Option("--set", "");
                // --pilots=G:C,... the Gear -> pilot pairs whose Ether and Special Option labels to draw.
                var pilots = Option("--pilots", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':')).ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1]));
                return InterfaceDump.Run(disc, Option("--out", "../battleui-work/interface"), set == "" ? null : int.Parse(set), pilots);
            }
            default:
                Console.Error.WriteLine("usage: BattleUiTests cameracases [--cases=FILE] [--disc=IMAGE]");
                return 2;
        }
    }
}
